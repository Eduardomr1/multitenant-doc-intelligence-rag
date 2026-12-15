using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using Microsoft.Extensions.Logging;

namespace DocIntel.Infrastructure.Rag;

/// <summary>
/// Configuration options for grounded RAG answer synthesis providers.
/// </summary>
public sealed class SynthesisOptions
{
    public const string SectionName = "Synthesis";

    public string Provider { get; set; } = "Local";
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "gpt-4o-mini";
    public double Temperature { get; set; } = 0.2;
    public int MaxTokens { get; set; } = 512;
}

/// <summary>
/// OpenAI-compatible HTTP chat completions synthesizer supporting both buffered and SSE streaming
/// responses, with automatic fallback to <see cref="ExtractiveAnswerSynthesizer"/> when the external
/// endpoint is unconfigured or encounters transient failures.
/// </summary>
public sealed class HttpAnswerSynthesizer : IAnswerSynthesizer
{
    private const string SystemPrompt =
        "You are a grounded enterprise document intelligence assistant. " +
        "Answer the user query concisely using ONLY the provided numbered citations. " +
        "Reference supporting sources inline using [1], [2], etc. Do not invent facts.";

    private static readonly Action<ILogger, string, Exception?> LogFallbackWarning =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(1001, nameof(HttpAnswerSynthesizer)),
            "External answer synthesis failed ({Reason}); falling back to local extractive synthesizer.");

    private readonly HttpClient _httpClient;
    private readonly SynthesisOptions _options;
    private readonly ExtractiveAnswerSynthesizer _fallback;
    private readonly ILogger<HttpAnswerSynthesizer>? _logger;

    public HttpAnswerSynthesizer(
        HttpClient httpClient,
        SynthesisOptions options,
        ExtractiveAnswerSynthesizer? fallback = null,
        ILogger<HttpAnswerSynthesizer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);

        _httpClient = httpClient;
        _options = options;
        _fallback = fallback ?? new ExtractiveAnswerSynthesizer();
        _logger = logger;
    }

    private bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.Endpoint) &&
        !string.IsNullOrWhiteSpace(_options.ApiKey) &&
        Uri.TryCreate(_options.Endpoint, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public string ProviderName =>
        IsConfigured
            ? $"http-{_options.Provider.ToLowerInvariant()}-{_options.Model}"
            : _fallback.ProviderName;

    public async Task<string> SynthesizeAsync(
        string query,
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(citations);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsConfigured || citations.Count == 0)
        {
            return await _fallback.SynthesizeAsync(query, citations, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            using var request = CreateChatRequest(query ?? string.Empty, citations, stream: false);
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            string? content = await ExtractCompletionContentAsync(response, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(content))
            {
                return content.Trim();
            }

            LogFallback("empty response content", null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogFallback("HTTP synthesis error", ex);
        }

        return await _fallback.SynthesizeAsync(query ?? string.Empty, citations, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<string> StreamAnswerAsync(
        string query,
        IReadOnlyList<CitationDto> citations,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(citations);
        cancellationToken.ThrowIfCancellationRequested();

        string safeQuery = query ?? string.Empty;

        if (!IsConfigured || citations.Count == 0)
        {
            await foreach (string chunk in _fallback.StreamAnswerAsync(safeQuery, citations, cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }
            yield break;
        }

        HttpResponseMessage? response = null;
        try
        {
            using var request = CreateChatRequest(safeQuery, citations, stream: true);
            response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            response?.Dispose();
            response = null;
            LogFallback("HTTP stream connection error", ex);
        }

        if (response is null)
        {
            await foreach (string chunk in _fallback.StreamAnswerAsync(safeQuery, citations, cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }
            yield break;
        }

        bool emittedAny = false;
        using (response)
        {
            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            if (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                string? content = null;
                try
                {
                    content = await ExtractCompletionContentAsync(response, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    LogFallback("JSON response parse error", ex);
                }

                if (!string.IsNullOrWhiteSpace(content))
                {
                    foreach (string chunk in ExtractiveAnswerSynthesizer.SplitIntoWordChunks(content.Trim(), 3))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        emittedAny = true;
                        yield return chunk;
                    }
                }
            }
            else
            {
                Stream? stream = null;
                try
                {
                    stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    LogFallback("SSE stream open error", ex);
                }

                if (stream is not null)
                {
                    await using (stream)
                    using (var reader = new StreamReader(stream))
                    {
                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            string? line;
                            try
                            {
                                line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                            {
                                LogFallback("SSE stream read error", ex);
                                break;
                            }

                            if (line is null)
                            {
                                break;
                            }

                            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            string payload = line[5..].Trim();
                            if (payload.Length == 0)
                            {
                                continue;
                            }

                            if (string.Equals(payload, "[DONE]", StringComparison.OrdinalIgnoreCase))
                            {
                                break;
                            }

                            string? delta = TryExtractSseDelta(payload);
                            if (!string.IsNullOrEmpty(delta))
                            {
                                emittedAny = true;
                                yield return delta;
                            }
                        }
                    }
                }
            }
        }

        if (!emittedAny)
        {
            await foreach (string chunk in _fallback.StreamAnswerAsync(safeQuery, citations, cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }
        }
    }

    private HttpRequestMessage CreateChatRequest(string query, IReadOnlyList<CitationDto> citations, bool stream)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        if (stream)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        }

        request.Content = JsonContent.Create(new
        {
            model = _options.Model,
            temperature = _options.Temperature,
            max_tokens = _options.MaxTokens,
            stream,
            messages = new object[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = BuildUserPrompt(query, citations) }
            }
        });

        return request;
    }

    private static string BuildUserPrompt(string query, IReadOnlyList<CitationDto> citations)
    {
        var sb = new StringBuilder();
        sb.Append("Query: ");
        sb.AppendLine(query);
        sb.AppendLine();
        sb.AppendLine("Retrieved Citations:");

        for (int i = 0; i < citations.Count; i++)
        {
            var c = citations[i];
            sb.Append('[').Append(i + 1).Append("] ")
              .Append(c.Title)
              .Append(" (p.").Append(c.PageNumber).Append("): ")
              .AppendLine(c.Snippet);
        }

        return sb.ToString();
    }

    private static async Task<string?> ExtractCompletionContentAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (doc.RootElement.TryGetProperty("choices", out var choices) &&
            choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("message", out var message) &&
                message.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String)
            {
                return content.GetString();
            }
        }

        return null;
    }

    private static string? TryExtractSseDelta(string jsonPayload)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonPayload);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("delta", out var delta) &&
                    delta.TryGetProperty("content", out var content) &&
                    content.ValueKind == JsonValueKind.String)
                {
                    return content.GetString();
                }

                if (first.TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var messageContent) &&
                    messageContent.ValueKind == JsonValueKind.String)
                {
                    return messageContent.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed SSE frames and continue draining valid chunks.
        }

        return null;
    }

    private void LogFallback(string reason, Exception? exception)
    {
        if (_logger is not null)
        {
            LogFallbackWarning(_logger, reason, exception);
        }
    }
}

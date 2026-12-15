using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DocIntel.Application.Abstractions;

namespace DocIntel.Infrastructure.Embeddings;

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embeddings";
    public string Provider { get; set; } = "Local"; // "Local" | "OpenAI" | "Gemini"
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "text-embedding-3-small";
    public int Dimensions { get; set; } = 256;
    public int MaxRetries { get; set; } = 3;
    public int TimeoutSeconds { get; set; } = 15;
    public bool FallbackToLocalOnError { get; set; } = true;
}

/// <summary>
/// Resilient HTTP embedding adapter with exponential backoff retries, per-attempt timeout,
/// and optional graceful fallback to DeterministicEmbeddingProvider on upstream outages.
/// </summary>
public sealed class HttpEmbeddingProvider : IEmbeddingProvider
{
    private readonly HttpClient _httpClient;
    private readonly EmbeddingOptions _options;
    private readonly DeterministicEmbeddingProvider _fallback = new();

    public HttpEmbeddingProvider(HttpClient httpClient, EmbeddingOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public int Dimensions => _options.Dimensions;
    public string ProviderName => $"http-{_options.Provider.ToLowerInvariant()}-{_options.Model}";

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Endpoint) || string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            if (_options.FallbackToLocalOnError)
            {
                return await _fallback.EmbedAsync(text, cancellationToken);
            }
            throw new InvalidOperationException("External embedding provider requires Embeddings:Endpoint and Embeddings:ApiKey.");
        }

        int maxAttempts = Math.Max(1, _options.MaxRetries);
        Exception? lastError = null;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));

                using var request = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
                request.Content = JsonContent.Create(new
                {
                    model = _options.Model,
                    input = text
                });

                using var response = await _httpClient.SendAsync(request, timeoutCts.Token);
                if (IsTransient(response.StatusCode) && attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * Math.Pow(2, attempt - 1)), cancellationToken);
                    continue;
                }

                response.EnsureSuccessStatusCode();

                using var doc = await JsonDocument.ParseAsync(
                    await response.Content.ReadAsStreamAsync(timeoutCts.Token),
                    cancellationToken: timeoutCts.Token);

                if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.GetArrayLength() > 0)
                {
                    var emb = dataArr[0].GetProperty("embedding");
                    var result = new float[emb.GetArrayLength()];
                    int idx = 0;
                    foreach (var v in emb.EnumerateArray())
                    {
                        result[idx++] = v.GetSingle();
                    }
                    return result;
                }

                throw new InvalidOperationException("Unexpected embedding response payload from external provider.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                lastError = ex;
                if (attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * Math.Pow(2, attempt - 1)), cancellationToken);
                }
            }
        }

        if (_options.FallbackToLocalOnError)
        {
            return await _fallback.EmbedAsync(text, cancellationToken);
        }

        throw lastError ?? new InvalidOperationException("External embedding provider failed after retries.");
    }

    private static bool IsTransient(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.TooManyRequests ||
        statusCode == HttpStatusCode.RequestTimeout ||
        (int)statusCode >= 500;
}

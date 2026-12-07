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
}

/// <summary>
/// HTTP embedding adapter for OpenAI-compatible or Gemini embedding APIs.
/// </summary>
public sealed class HttpEmbeddingProvider : IEmbeddingProvider
{
    private readonly HttpClient _httpClient;
    private readonly EmbeddingOptions _options;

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
            throw new InvalidOperationException("External embedding provider requires Embeddings:Endpoint and Embeddings:ApiKey.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Content = JsonContent.Create(new
        {
            model = _options.Model,
            input = text
        });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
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
}

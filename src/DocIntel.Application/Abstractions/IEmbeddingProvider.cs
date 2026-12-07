namespace DocIntel.Application.Abstractions;

/// <summary>
/// Interchangeable embedding provider supporting deterministic local hashing/TF-IDF
/// as well as external HTTP providers (Gemini / OpenAI).
/// </summary>
public interface IEmbeddingProvider
{
    int Dimensions { get; }
    string ProviderName { get; }
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default);
}

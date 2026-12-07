using DocIntel.Application.Abstractions;
using DocIntel.Application.Rag;

namespace DocIntel.Infrastructure.Embeddings;

/// <summary>
/// Deterministic high-dimensional feature-hashing embedding provider (256-dim L2-normalized).
/// Enables 100% reproducible vector similarity in local development and CI without external API keys.
/// </summary>
public sealed class DeterministicEmbeddingProvider : IEmbeddingProvider
{
    public int Dimensions => 256;
    public string ProviderName => "local-deterministic-hash-v1";

    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        var vector = new float[Dimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult(vector);
        }

        var tokens = TextTokenizer.Tokenize(text);
        foreach (var token in tokens)
        {
            // Word-level feature hashing (weight 1.0)
            AccumulateFeature(vector, token, 1.0f);

            // Character trigram hashing (weight 0.35) for morphological resilience
            if (token.Length >= 4)
            {
                for (int i = 0; i <= token.Length - 3; i++)
                {
                    AccumulateFeature(vector, token.AsSpan(i, 3), 0.35f);
                }
            }
        }

        NormalizeL2(vector);
        return Task.FromResult(vector);
    }

    private void AccumulateFeature(float[] vector, ReadOnlySpan<char> feature, float weight)
    {
        ulong hash = Fnv1a64(feature);
        int bucket = (int)(hash % (ulong)Dimensions);
        float sign = ((hash >> 63) == 0) ? 1.0f : -1.0f;
        vector[bucket] += sign * weight;
    }

    private static ulong Fnv1a64(ReadOnlySpan<char> span)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offsetBasis;
        foreach (char c in span)
        {
            hash ^= c;
            hash *= prime;
        }
        return hash;
    }

    private static void NormalizeL2(float[] vector)
    {
        double sumSq = 0.0;
        for (int i = 0; i < vector.Length; i++)
        {
            sumSq += vector[i] * vector[i];
        }
        if (sumSq <= 1e-12)
        {
            return;
        }
        float invNorm = (float)(1.0 / Math.Sqrt(sumSq));
        for (int i = 0; i < vector.Length; i++)
        {
            vector[i] *= invNorm;
        }
    }
}

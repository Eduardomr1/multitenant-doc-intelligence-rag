using DocIntel.Application.Rag;
using DocIntel.Infrastructure.Embeddings;

namespace DocIntel.UnitTests;

public sealed class HybridSearchEngineTests
{
    private readonly DeterministicEmbeddingProvider _embedder = new();

    [Fact]
    public void CosineSimilarity_ReturnsOneForIdenticalVectors_AndZeroForOrthogonal()
    {
        float[] a = [1f, 0f, 0f];
        float[] b = [1f, 0f, 0f];
        float[] c = [0f, 1f, 0f];

        Assert.Equal(1.0, HybridSearchEngine.CosineSimilarity(a, b), precision: 5);
        Assert.Equal(0.0, HybridSearchEngine.CosineSimilarity(a, c), precision: 5);
    }

    [Fact]
    public async Task RankHybrid_RanksRelevantChunkFirst_UsingRrf()
    {
        var doc1Id = Guid.NewGuid();
        var doc2Id = Guid.NewGuid();

        var c1Text = "Kubernetes pod security policies enforce non-root containers and read-only filesystems.";
        var c2Text = "Quarterly coffee bean procurement budget and espresso machine maintenance.";

        var corpus = new List<IndexedChunk>
        {
            new(doc2Id, "Office Ops", 0, 1, c2Text, await _embedder.EmbedAsync(c2Text)),
            new(doc1Id, "K8s Security", 0, 2, c1Text, await _embedder.EmbedAsync(c1Text))
        };

        const string query = "Kubernetes container security";
        var qVec = await _embedder.EmbedAsync(query);

        var results = HybridSearchEngine.RankHybrid(query, qVec, corpus, topK: 2);

        Assert.Equal(2, results.Count);
        Assert.Equal(doc1Id, results[0].DocumentId);
        Assert.Equal(2, results[0].PageNumber);
        Assert.True(results[0].Score > results[1].Score);
        Assert.True(results[0].Bm25Score > 0);
    }

    [Fact]
    public async Task DeterministicEmbeddingProvider_IsDeterministicAndNormalized()
    {
        var v1 = await _embedder.EmbedAsync("Multi-tenant isolation with EF Core global filters");
        var v2 = await _embedder.EmbedAsync("Multi-tenant isolation with EF Core global filters");

        Assert.Equal(256, v1.Length);
        Assert.Equal(v1, v2);

        double norm = Math.Sqrt(v1.Sum(x => x * x));
        Assert.Equal(1.0, norm, precision: 4);
    }
}

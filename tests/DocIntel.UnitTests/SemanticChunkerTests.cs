using DocIntel.Application.Rag;

namespace DocIntel.UnitTests;

public sealed class SemanticChunkerTests
{
    private readonly SemanticChunker _chunker = new();

    [Fact]
    public void Chunk_PreservesOverlapAndOffsets_AcrossMultipleChunks()
    {
        var words = Enumerable.Range(1, 220).Select(i => $"word{i}").ToArray();
        var content = string.Join(" ", words);

        var chunks = _chunker.Chunk(content, "text/plain", maxTokensPerChunk: 100, overlapTokens: 20);

        Assert.True(chunks.Count >= 3);
        Assert.Equal(0, chunks[0].ChunkIndex);
        Assert.True(chunks[1].StartOffset < chunks[0].EndOffset);
        Assert.All(chunks, c =>
        {
            Assert.True(c.TokenCount > 0);
            Assert.True(c.EndOffset > c.StartOffset);
            Assert.False(string.IsNullOrWhiteSpace(c.Content));
        });
    }

    [Fact]
    public void Chunk_TracksExplicitPageMarkers()
    {
        var content = "[Page 1] Intro policy details.\n[Page 3] Encryption standards require AES-256.";

        var chunks = _chunker.Chunk(content, "text/markdown", maxTokensPerChunk: 8, overlapTokens: 2);

        Assert.Contains(chunks, c => c.PageNumber == 1);
        Assert.Contains(chunks, c => c.PageNumber == 3);
    }

    [Fact]
    public void Chunk_NormalizesStructuredJson()
    {
        var json = """
            {
              "service": "billing-api",
              "sla": { "availability": "99.99%", "region": "us-east" }
            }
            """;

        var chunks = _chunker.Chunk(json, "application/json", maxTokensPerChunk: 50, overlapTokens: 10);

        Assert.Single(chunks);
        Assert.Contains("sla.availability: 99.99%", chunks[0].Content);
    }
}

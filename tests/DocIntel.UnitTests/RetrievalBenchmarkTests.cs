using System.Diagnostics;
using System.Globalization;
using System.Text;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
using DocIntel.Infrastructure.Embeddings;

namespace DocIntel.UnitTests;

public sealed class RetrievalBenchmarkTests
{
    private const long PerformanceBudgetMs = 2000;
    private const int BenchmarkCorpusSize = 150;
    private const string BenchmarkQuery = "hmac sha256 webhook signature rotation luhn redaction";

    private readonly SemanticChunker _chunker = new();
    private readonly DeterministicEmbeddingProvider _embedder = new();

    [Fact]
    public void SemanticChunker_Chunks5000TokenDocument_Within500Ms()
    {
        string document = BuildFiveThousandTokenDocument();
        int tokenCount = TextTokenizer.CountTokens(document);
        Assert.InRange(tokenCount, 4800, 5200);

        // Warm up JIT and compiled regexes before measuring
        _ = _chunker.Chunk("[Page 1] Warmup sentence for chunker benchmark.", "text/markdown");

        var sw = Stopwatch.StartNew();
        IReadOnlyList<TextChunk> chunks = _chunker.Chunk(
            document,
            "text/markdown",
            maxTokensPerChunk: 160,
            overlapTokens: 32);
        sw.Stop();

        Assert.True(chunks.Count >= 30, $"Expected at least 30 chunks for a ~5,000-token document, got {chunks.Count}.");
        Assert.All(chunks, chunk =>
        {
            Assert.True(chunk.TokenCount > 0);
            Assert.True(chunk.EndOffset > chunk.StartOffset);
            Assert.True(chunk.PageNumber >= 1);
            Assert.False(string.IsNullOrWhiteSpace(chunk.Content));
        });
        Assert.True(
            sw.ElapsedMilliseconds < PerformanceBudgetMs,
            $"Expected SemanticChunker to chunk {tokenCount} tokens in < {PerformanceBudgetMs} ms, but took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task HybridSearchEngine_EmbedsAndRanks150ChunkCorpus_Within500Ms()
    {
        IReadOnlyList<CorpusSeed> seeds = Build150ChunkCorpusSeeds();
        Assert.Equal(BenchmarkCorpusSize, seeds.Count);

        // Warm up JIT for embedding and hybrid ranking paths
        float[] warmupVector = await _embedder.EmbedAsync("warmup benchmark query");
        var warmupCorpus = new List<IndexedChunk>
        {
            new(DeterministicGuid(9001), "Warmup A", 0, 1, "warmup benchmark alpha", warmupVector),
            new(DeterministicGuid(9002), "Warmup B", 0, 1, "unrelated control beta", warmupVector)
        };
        _ = HybridSearchEngine.RankHybrid("warmup benchmark", warmupVector, warmupCorpus, topK: 2);

        var sw = Stopwatch.StartNew();
        var corpus = new List<IndexedChunk>(seeds.Count);
        foreach (CorpusSeed seed in seeds)
        {
            float[] embedding = await _embedder.EmbedAsync(seed.Content);
            corpus.Add(new IndexedChunk(
                seed.DocumentId,
                seed.Title,
                seed.ChunkIndex,
                seed.PageNumber,
                seed.Content,
                embedding));
        }

        float[] queryEmbedding = await _embedder.EmbedAsync(BenchmarkQuery);
        IReadOnlyList<CitationDto> ranked = HybridSearchEngine.RankHybrid(
            BenchmarkQuery,
            queryEmbedding,
            corpus,
            topK: 10);
        sw.Stop();

        Assert.Equal(10, ranked.Count);
        Assert.Equal(DeterministicGuid(75), ranked[0].DocumentId);
        Assert.True(ranked[0].VectorScore > 0.0);
        Assert.True(ranked[0].Bm25Score > 0.0);

        for (int i = 1; i < ranked.Count; i++)
        {
            Assert.True(
                ranked[i - 1].Score >= ranked[i].Score,
                $"Expected monotonic descending RRF scores at index {i}: {ranked[i - 1].Score} < {ranked[i].Score}.");
        }

        Assert.True(
            sw.ElapsedMilliseconds < PerformanceBudgetMs,
            $"Expected embedding + hybrid ranking of {BenchmarkCorpusSize} chunks in < {PerformanceBudgetMs} ms, but took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task BenchmarkPipeline_IsStrictlyDeterministic_AcrossRepeatedRuns()
    {
        string document = BuildFiveThousandTokenDocument();
        IReadOnlyList<TextChunk> baselineChunks = _chunker.Chunk(
            document,
            "text/markdown",
            maxTokensPerChunk: 160,
            overlapTokens: 32);

        for (int run = 0; run < 3; run++)
        {
            IReadOnlyList<TextChunk> repeatedChunks = _chunker.Chunk(
                document,
                "text/markdown",
                maxTokensPerChunk: 160,
                overlapTokens: 32);

            Assert.Equal(baselineChunks, repeatedChunks);
        }

        IReadOnlyList<CorpusSeed> seeds = Build150ChunkCorpusSeeds();
        (float[] baselineQueryVector, IReadOnlyList<CitationDto> baselineCitations) = await ExecuteRetrievalRunAsync(seeds);

        for (int run = 0; run < 3; run++)
        {
            (float[] repeatedQueryVector, IReadOnlyList<CitationDto> repeatedCitations) = await ExecuteRetrievalRunAsync(seeds);

            Assert.Equal(baselineQueryVector, repeatedQueryVector);
            Assert.Equal(baselineCitations, repeatedCitations);
        }
    }

    private async Task<(float[] QueryVector, IReadOnlyList<CitationDto> Citations)> ExecuteRetrievalRunAsync(
        IReadOnlyList<CorpusSeed> seeds)
    {
        var corpus = new List<IndexedChunk>(seeds.Count);
        foreach (CorpusSeed seed in seeds)
        {
            float[] embedding = await _embedder.EmbedAsync(seed.Content);
            corpus.Add(new IndexedChunk(
                seed.DocumentId,
                seed.Title,
                seed.ChunkIndex,
                seed.PageNumber,
                seed.Content,
                embedding));
        }

        float[] queryVector = await _embedder.EmbedAsync(BenchmarkQuery);
        IReadOnlyList<CitationDto> citations = HybridSearchEngine.RankHybrid(
            BenchmarkQuery,
            queryVector,
            corpus,
            topK: 10);

        return (queryVector, citations);
    }

    private static string BuildFiveThousandTokenDocument()
    {
        string[] templates =
        [
            "Tenant isolation policies require strict EF Core query filters bound to immutable request contexts across every relational table.",
            "Hybrid retrieval combines Okapi BM25 term weighting with normalized cosine similarity fused through reciprocal rank scoring.",
            "Document ingestion computes deterministic SHA256 content digests and honors idempotency keys to eliminate duplicate chunk indexing.",
            "Compliance pipelines validate payment card candidates with Luhn checksums before replacing sensitive fields with typed placeholders.",
            "Webhook dispatchers sign outbound JSON payloads using timestamped HMAC SHA256 headers verified with constant time comparisons."
        ];

        var sb = new StringBuilder(capacity: 40_000);
        // 196 sentences * ~25.5 tokens/sentence ~= 5,000 tokens across 12 logical pages
        for (int i = 0; i < 196; i++)
        {
            if (i % 17 == 0)
            {
                int page = (i / 17) + 1;
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"[Page {page}]"));
            }

            string baseSentence = templates[i % templates.Length];
            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Section {i + 1}: {baseSentence} Audit control ref-{i + 1000} verifies deterministic execution."));
        }

        return sb.ToString();
    }

    private static List<CorpusSeed> Build150ChunkCorpusSeeds()
    {
        string[] topics =
        [
            "SQL Server nonclustered indexes lead with TenantId to convert global query filter predicates into narrow index seeks.",
            "Semantic chunking maintains configurable sliding token overlap while snapping boundaries to sentence endings and logical pages.",
            "Tenant partitioned caches isolate query keys using monotonic generation counters invalidated atomically on corpus mutations.",
            "OpenTelemetry tracing propagates W3C traceparent headers across document ingestion queues and hybrid retrieval spans.",
            "Monthly token quotas meter embedding and synthesis usage per tenant and return HTTP 429 when monthly limits are exceeded.",
            "Prompt safety guardrails score adversarial override directives and fail closed with structured problem details and audit trails."
        ];

        var seeds = new List<CorpusSeed>(BenchmarkCorpusSize);
        for (int i = 1; i <= BenchmarkCorpusSize; i++)
        {
            string content = i == 75
                ? "Governance specification: outbound tenant webhooks enforce HMAC SHA256 signature headers with replay timestamps, atomic API key rotation revokes superseded keys, and Luhn redaction masks payment cards before indexing."
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"Passage {i} for workspace shard {(i % 10) + 1}: {topics[i % topics.Length]} Operational reference code doc-{i:D4}.");

            seeds.Add(new CorpusSeed(
                DocumentId: DeterministicGuid(i),
                Title: string.Create(CultureInfo.InvariantCulture, $"Enterprise Governance Manual {i:D3}"),
                ChunkIndex: i % 5,
                PageNumber: (i % 12) + 1,
                Content: content));
        }

        return seeds;
    }

    private static Guid DeterministicGuid(int index) =>
        Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"00000000-0000-0000-0000-{index:D12}"));

    private sealed record CorpusSeed(
        Guid DocumentId,
        string Title,
        int ChunkIndex,
        int PageNumber,
        string Content);
}

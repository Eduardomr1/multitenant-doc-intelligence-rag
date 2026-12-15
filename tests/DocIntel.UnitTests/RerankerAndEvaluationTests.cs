using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
using DocIntel.Infrastructure.Embeddings;

namespace DocIntel.UnitTests;

public sealed class RerankerAndEvaluationTests
{
    private readonly HeuristicReranker _reranker = new();
    private readonly DeterministicEmbeddingProvider _embedder = new();

    [Fact]
    public void HeuristicReranker_ExactPhraseAndTitleRelevance_LiftsBestCandidate()
    {
        var genericDocId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var bestDocId = Guid.Parse("22222222-2222-2222-2222-222222222222");

        var candidates = new List<CitationDto>
        {
            new(
                DocumentId: genericDocId,
                Title: "Quarterly Infrastructure Notes",
                PageNumber: 1,
                ChunkIndex: 0,
                Snippet: "Teams discussed security posture updates across services and general level metrics.",
                Score: 0.032500,
                VectorScore: 0.7412,
                Bm25Score: 3.1250),
            new(
                DocumentId: bestDocId,
                Title: "PostgreSQL Row Level Security Guide",
                PageNumber: 2,
                ChunkIndex: 1,
                Snippet: "Enable row level security policies on every multi-tenant table to isolate tenant rows.",
                Score: 0.029800,
                VectorScore: 0.6845,
                Bm25Score: 2.7410)
        };

        const string query = "row level security";
        var reranked = _reranker.Rerank(query, candidates, topK: 2);

        Assert.Equal(2, reranked.Count);
        Assert.Equal(bestDocId, reranked[0].DocumentId);
        Assert.True(reranked[0].Score > reranked[1].Score);

        // Preserves original VectorScore and Bm25Score verbatim
        Assert.Equal(0.6845, reranked[0].VectorScore);
        Assert.Equal(2.7410, reranked[0].Bm25Score);
        Assert.Equal(0.7412, reranked[1].VectorScore);
        Assert.Equal(3.1250, reranked[1].Bm25Score);

        // Combined score is rounded to at most 6 decimal places
        Assert.Equal(Math.Round(reranked[0].Score, 6), reranked[0].Score);
    }

    [Fact]
    public void HeuristicReranker_ConsecutiveBigramOverlapAndExactPhrase_BeatsScatteredTerms()
    {
        var scatteredDocId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var phraseDocId = Guid.Parse("44444444-4444-4444-4444-444444444444");

        var candidates = new List<CitationDto>
        {
            new(
                DocumentId: scatteredDocId,
                Title: "Architecture Overview",
                PageNumber: 1,
                ChunkIndex: 0,
                Snippet: "Fusion applies rank adjustments after reciprocal scoring across separate indexes.",
                Score: 0.031000,
                VectorScore: 0.6500,
                Bm25Score: 2.5000),
            new(
                DocumentId: phraseDocId,
                Title: "Architecture Overview",
                PageNumber: 1,
                ChunkIndex: 1,
                Snippet: "Reciprocal rank fusion merges lexical BM25 and dense vector rankings cleanly.",
                Score: 0.031000,
                VectorScore: 0.6500,
                Bm25Score: 2.5000)
        };

        var reranked = _reranker.Rerank("reciprocal rank fusion", candidates, topK: 2);

        Assert.Equal(phraseDocId, reranked[0].DocumentId);
        Assert.True(reranked[0].Score > reranked[1].Score);
    }

    [Fact]
    public void HeuristicReranker_RespectsTopK_IsDeterministic_AndHandlesEdgeCases()
    {
        IReranker reranker = _reranker;

        Assert.Empty(reranker.Rerank("kubernetes", Array.Empty<CitationDto>(), topK: 5));

        var candidates = new List<CitationDto>
        {
            new(Guid.NewGuid(), "Doc A", 1, 0, "Kubernetes pod security enforcement.", 0.030, 0.7, 2.0),
            new(Guid.NewGuid(), "Doc B", 1, 0, "Kubernetes security architecture handbook.", 0.031, 0.8, 2.5),
            new(Guid.NewGuid(), "Doc C", 1, 0, "General office policy documentation.", 0.029, 0.1, 0.0)
        };

        Assert.Empty(reranker.Rerank("kubernetes", candidates, topK: 0));

        var firstRun = reranker.Rerank("kubernetes security", candidates, topK: 2);
        var secondRun = reranker.Rerank("kubernetes security", candidates, topK: 2);

        Assert.Equal(2, firstRun.Count);
        Assert.Equal(firstRun, secondRun);
        Assert.True(firstRun[0].Score >= firstRun[1].Score);

        // Blank query falls back cleanly to base score ordering
        var blankQueryRun = reranker.Rerank("   ", candidates, topK: 2);
        Assert.Equal(2, blankQueryRun.Count);
        Assert.Equal("Doc B", blankQueryRun[0].Title);
        Assert.Equal("Doc A", blankQueryRun[1].Title);
    }

    [Fact]
    public void HighlightExtractor_ExtractsExactCaseInsensitiveSpans_SortedAndNonOverlapping()
    {
        const string text = "Kubernetes enforces pod SECURITY and kubernetes RBAC policies.";
        const string query = "Kubernetes security";

        var spans = HighlightExtractor.ExtractSpans(query, text);

        Assert.Equal(3, spans.Count);

        Assert.Equal(new HighlightSpan(0, 10, "kubernetes"), spans[0]);
        Assert.Equal("Kubernetes", text.Substring(spans[0].Start, spans[0].Length));

        Assert.Equal(new HighlightSpan(24, 8, "security"), spans[1]);
        Assert.Equal("SECURITY", text.Substring(spans[1].Start, spans[1].Length));

        Assert.Equal(new HighlightSpan(37, 10, "kubernetes"), spans[2]);
        Assert.Equal("kubernetes", text.Substring(spans[2].Start, spans[2].Length));

        for (int i = 1; i < spans.Count; i++)
        {
            Assert.True(spans[i].Start > spans[i - 1].Start);
            Assert.True(spans[i - 1].Start + spans[i - 1].Length <= spans[i].Start);
        }
    }

    [Fact]
    public void HighlightExtractor_DoesNotMatchPartialSubstrings_AndHandlesEmptyInputs()
    {
        const string text = "The row-level policy prevents throwaway growth in every Row.";
        var spans = HighlightExtractor.ExtractSpans("row", text);

        Assert.Equal(2, spans.Count);
        Assert.Equal("row", text.Substring(spans[0].Start, spans[0].Length));
        Assert.Equal(4, spans[0].Start);
        Assert.Equal("Row", text.Substring(spans[1].Start, spans[1].Length));
        Assert.Equal(56, spans[1].Start);

        Assert.Empty(HighlightExtractor.ExtractSpans(string.Empty, text));
        Assert.Empty(HighlightExtractor.ExtractSpans("row", "   "));
        Assert.Empty(HighlightExtractor.ExtractSpans("nonexistent", text));
    }

    [Fact]
    public void RagEvaluationMetrics_RecallAtK_ComputesExactValuesAndDeduplicatesRelevantHits()
    {
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var d3 = Guid.NewGuid();
        var d4 = Guid.NewGuid();

        var relevant = new HashSet<Guid> { d1, d2 };

        // Full recall within top 3
        Assert.Equal(1.0, RagEvaluationMetrics.RecallAtK([d3, d1, d2, d4], relevant, k: 3), precision: 6);

        // Cutoff excludes d2 at rank 4
        Assert.Equal(0.5, RagEvaluationMetrics.RecallAtK([d3, d1, d4, d2], relevant, k: 3), precision: 6);

        // Duplicate chunk hits for d1 must not inflate Recall@3 above 0.5
        Assert.Equal(0.5, RagEvaluationMetrics.RecallAtK([d1, d1, d3], relevant, k: 3), precision: 6);

        // Miss returns 0
        Assert.Equal(0.0, RagEvaluationMetrics.RecallAtK([d3, d4], relevant, k: 2), precision: 6);
    }

    [Fact]
    public void RagEvaluationMetrics_MeanReciprocalRank_ComputesExactAverage()
    {
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var d3 = Guid.NewGuid();
        var d4 = Guid.NewGuid();

        var cases = new List<QueryEvaluationCase>
        {
            new("q1", [d1, d2, d3], new HashSet<Guid> { d1 }),          // RR = 1.0
            new("q2", [d2, d1, d3], new HashSet<Guid> { d1 }),          // RR = 0.5
            new("q3", [d2, d3, d4, d1], new HashSet<Guid> { d1 }),      // RR = 0.25
            new("q4", [d2, d3, d4], new HashSet<Guid> { d1 })           // RR = 0.0
        };

        double mrr = RagEvaluationMetrics.MeanReciprocalRank(cases);
        Assert.Equal(0.4375, mrr, precision: 6);
    }

    [Fact]
    public void RagEvaluationMetrics_NdcgAtK_AndCitationPrecision_MatchStandardFormulas()
    {
        var r1 = Guid.NewGuid();
        var r2 = Guid.NewGuid();
        var x1 = Guid.NewGuid();
        var x2 = Guid.NewGuid();

        var relevantSingle = new HashSet<Guid> { r1 };
        var relevantPair = new HashSet<Guid> { r1, r2 };

        // Single relevant at rank 1 => NDCG = 1.0
        Assert.Equal(1.0, RagEvaluationMetrics.NdcgAtK([r1, x1, x2], relevantSingle, k: 3), precision: 6);

        // Single relevant at rank 2 => NDCG = (1 / log2(3)) / (1 / log2(2)) = 1 / log2(3)
        double expectedRank2 = 1.0 / Math.Log2(3);
        Assert.Equal(expectedRank2, RagEvaluationMetrics.NdcgAtK([x1, r1, x2], relevantSingle, k: 3), precision: 6);

        // Two relevant at ranks 1 and 3 with k = 3
        double expectedDcg = (1.0 / Math.Log2(2)) + (1.0 / Math.Log2(4));
        double expectedIdcg = (1.0 / Math.Log2(2)) + (1.0 / Math.Log2(3));
        Assert.Equal(expectedDcg / expectedIdcg, RagEvaluationMetrics.NdcgAtK([r1, x1, r2], relevantPair, k: 3), precision: 6);

        // Duplicate relevant document chunks stay bounded at <= 1.0
        Assert.Equal(1.0, RagEvaluationMetrics.NdcgAtK([r1, r1, x1], relevantSingle, k: 3), precision: 6);

        // CitationPrecision checks fraction of cited results pointing to relevant docs
        Assert.Equal(0.5, RagEvaluationMetrics.CitationPrecision([r1, x1, r2, x2], relevantPair), precision: 6);
        Assert.Equal(1.0, RagEvaluationMetrics.CitationPrecision([r1, r2, x1, x2], relevantPair, k: 2), precision: 6);
        Assert.Equal(0.0, RagEvaluationMetrics.CitationPrecision(Array.Empty<Guid>(), relevantPair), precision: 6);
    }

    [Fact]
    public void RagEvaluationMetrics_Evaluate_AggregatesReportAccurately()
    {
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var d3 = Guid.NewGuid();

        var cases = new List<QueryEvaluationCase>
        {
            new("first query", [d1, d2], new HashSet<Guid> { d1 }),
            new("second query", [d3, d2], new HashSet<Guid> { d2 })
        };

        var report = RagEvaluationMetrics.Evaluate(cases, k: 2);

        Assert.Equal(2, report.TotalQueries);
        Assert.Equal(2, report.K);
        Assert.Equal(2, report.QueryResults.Count);
        Assert.Equal(1.0, report.MeanRecallAtK, precision: 6);
        Assert.Equal(0.75, report.MeanReciprocalRank, precision: 6);
        Assert.Equal(Math.Round((1.0 + (1.0 / Math.Log2(3))) / 2.0, 6), report.MeanNdcgAtK, precision: 6);
        Assert.Equal(0.5, report.MeanCitationPrecision, precision: 6);
    }

    [Fact]
    public async Task GoldenDataset_25Queries_HybridSearchWithHeuristicReranker_ExceedsQualityThresholds()
    {
        var corpusSpec = BuildGoldenCorpus();
        var corpus = new List<IndexedChunk>(corpusSpec.Count);

        foreach (var doc in corpusSpec)
        {
            var embedding = await _embedder.EmbedAsync($"{doc.Title}. {doc.Content}");
            corpus.Add(new IndexedChunk(
                doc.DocumentId,
                doc.Title,
                ChunkIndex: 0,
                PageNumber: 1,
                Content: doc.Content,
                Embedding: embedding));
        }

        var goldenQueries = Build25GoldenQueries();
        Assert.Equal(25, goldenQueries.Count);

        var evaluationCases = new List<QueryEvaluationCase>(goldenQueries.Count);

        foreach (var golden in goldenQueries)
        {
            var queryEmbedding = await _embedder.EmbedAsync(golden.Query);
            var stageOneCandidates = HybridSearchEngine.RankHybrid(golden.Query, queryEmbedding, corpus, topK: 10);
            var rerankedTop5 = _reranker.Rerank(golden.Query, stageOneCandidates, topK: 5);

            var retrievedDocIds = rerankedTop5.Select(c => c.DocumentId).ToList();
            evaluationCases.Add(new QueryEvaluationCase(
                golden.Query,
                retrievedDocIds,
                golden.RelevantDocumentIds));
        }

        var report = RagEvaluationMetrics.Evaluate(evaluationCases, k: 5);

        Assert.Equal(25, report.TotalQueries);
        Assert.Equal(5, report.K);
        Assert.True(
            report.MeanRecallAtK >= 0.85,
            $"Expected Recall@5 >= 0.85 on 25-query golden dataset, but got {report.MeanRecallAtK:F4}.");
        Assert.True(
            report.MeanReciprocalRank >= 0.75,
            $"Expected MRR >= 0.75 on 25-query golden dataset, but got {report.MeanReciprocalRank:F4}.");
        Assert.True(
            report.MeanNdcgAtK >= 0.75,
            $"Expected NDCG@5 >= 0.75 on 25-query golden dataset, but got {report.MeanNdcgAtK:F4}.");
        Assert.True(report.MeanCitationPrecision > 0.0);
    }

    private static Guid DocId(int index) => Guid.Parse($"00000000-0000-0000-0000-{index:D12}");

    private sealed record GoldenDocument(Guid DocumentId, string Title, string Content);

    private sealed record GoldenQuery(string Query, IReadOnlySet<Guid> RelevantDocumentIds);

    private static List<GoldenDocument> BuildGoldenCorpus() =>
    [
        new(DocId(1), "PostgreSQL Row Level Security Policies",
            "PostgreSQL row level security isolates multi-tenant tables by evaluating tenant_id policies against current_setting app.tenant_id on every SELECT, INSERT, UPDATE, and DELETE statement."),
        new(DocId(2), "SQL Server Temporal Tables Audit History",
            "System-versioned SQL Server temporal tables automatically archive previous row versions using PERIOD FOR SYSTEM_TIME columns so compliance teams can query point-in-time historical records."),
        new(DocId(3), "Kubernetes Pod Security Standards",
            "Restricted Kubernetes pod security profiles mandate non-root container UIDs, read-only root filesystems, privilege escalation disabled, and dropping all unnecessary Linux capabilities."),
        new(DocId(4), "Kubernetes Horizontal Pod Autoscaler",
            "Horizontal Pod Autoscaler scales Kubernetes deployment replicas automatically based on CPU utilization, memory targets, or custom Prometheus metrics with configurable scale-down stabilization windows."),
        new(DocId(5), "EF Core Global Query Filters for Multi-Tenancy",
            "Entity Framework Core enforces application-level tenant isolation via HasQueryFilter expressions bound to ITenantContext so forgotten WHERE clauses cannot leak cross-tenant rows."),
        new(DocId(6), "OAuth2 PKCE and JWT Refresh Token Rotation",
            "Public SPA clients authenticate using OAuth2 Authorization Code Flow with PKCE code challenges, short-lived JWT access tokens, and single-use rotating refresh tokens with reuse detection."),
        new(DocId(7), "API Key HMAC Hashing and Prefix Rotation",
            "DocIntel stores only HMAC-SHA256 digests of tenant API keys with a non-secret prefix index and validates credentials using fixed-time cryptographic comparison to eliminate timing attacks."),
        new(DocId(8), "Redis Distributed Sliding Window Rate Limiting",
            "Distributed API rate limiting executes atomic Redis Lua sliding window counters per tenant and returns HTTP 429 Too Many Requests with Retry-After headers when burst thresholds are exceeded."),
        new(DocId(9), "Transactional Outbox Pattern and Idempotent Ingestion",
            "Document ingestion writes outbox records atomically with SHA-256 content hashes and idempotency keys so duplicate client retries replay safely without creating duplicate chunks."),
        new(DocId(10), "Hybrid Search Reciprocal Rank Fusion",
            "Hybrid retrieval combines BM25 lexical rankings and dense cosine vector similarity rankings via Reciprocal Rank Fusion using constant k equals 60 to balance keyword precision and semantic recall."),
        new(DocId(11), "Semantic Document Chunking with Sliding Overlap",
            "The semantic chunker splits normalized Markdown and JSON into bounded token windows with sliding overlap, snapping chunk endings to sentence boundaries while tracking logical page markers."),
        new(DocId(12), "OpenTelemetry Distributed Tracing and OTLP Export",
            "Services propagate W3C traceparent headers and export OpenTelemetry spans over OTLP to measure end-to-end ingestion queue latency, SQL query duration, and hybrid retrieval timings."),
        new(DocId(13), "Prometheus SLO Burn Rate Alerting",
            "Multi-window Prometheus alerting rules track error budget burn rates and p99 latency SLO violations, paging on-call engineers when fast-burn thresholds threaten monthly availability."),
        new(DocId(14), "Zero-Downtime Database Schema Migrations",
            "Production schema upgrades follow the expand-and-contract lifecycle with backward-compatible nullable columns, idempotent DDL guards, and online index creation to prevent lock contention."),
        new(DocId(15), "Tenant Monthly Token Quota and Metering",
            "Every RAG query meters consumed embedding and generation tokens against the tenant monthly token quota, resetting automatically at cycle boundaries and rejecting over-budget calls with HTTP 429."),
        new(DocId(16), "SOC 2 Type II Audit Controls and Encryption",
            "SOC 2 Type II readiness requires append-only immutable audit logs, quarterly RBAC access reviews, TLS 1.3 in transit, and AES-256 encryption at rest with managed KMS key rotation."),
        new(DocId(17), "GDPR Right to Erasure Purge Workflow",
            "When a data subject exercises GDPR right to erasure, the deletion pipeline removes document blobs, relational chunks, cached embeddings, and verifies complete index purge within 30 days."),
        new(DocId(18), "Circuit Breaker and Exponential Backoff Resilience",
            "Outbound HTTP embedding providers wrap requests with Polly circuit breakers, exponential backoff plus jitter retries, and automatic failover to local deterministic embeddings during outages."),
        new(DocId(19), "React 19 Citation Highlighting and Accessibility",
            "The workspace citation viewer renders non-overlapping highlight spans with semantic mark elements, ARIA labels, keyboard focus navigation, and high-contrast badges for source page numbers."),
        new(DocId(20), "Docker Multi-Stage Image Hardening",
            "Container builds use multi-stage Dockerfiles compiling into chiseled distroless runtime images running as an unprivileged non-root user with signed SBOM provenance attestations."),
        new(DocId(21), "GitHub Actions CI Quality Gates",
            "Pull request pipelines enforce TreatWarningsAsErrors, strict TypeScript typechecking, xUnit test suites, and double-run idempotent SQL Server migration validation before merge."),
        new(DocId(22), "SEV-1 Incident Response Runbook and Postmortems",
            "Critical SEV-1 incidents trigger immediate commander assignment, 15-minute stakeholder status updates, rollback mitigation playbooks, and a blameless postmortem RCA within 48 hours."),
        new(DocId(23), "HNSW Vector Index Quantization and Recall Tuning",
            "Scalar int8 quantization cuts HNSW vector memory footprint by four times while tuning ef_search and M graph connectivity parameters preserves high recall at low query latency."),
        new(DocId(24), "Prompt Injection Defense and Grounded Citations",
            "Retrieved chunks are isolated inside strict XML evidence delimiters so embedded adversarial instructions cannot override system prompts, and answers refuse when supporting citations are absent."),
        new(DocId(25), "Disaster Recovery RPO and RTO Failover Drills",
            "Cross-region continuous transaction log backups guarantee a 5-minute RPO and 30-minute RTO, validated quarterly through automated point-in-time recovery and secondary region failover drills."),
        // Realistic non-engineering distractors to test noise rejection
        new(DocId(26), "Office Espresso Machine Maintenance Schedule",
            "Facilities staff descale the third-floor espresso grinder every Friday afternoon and order medium-roast coffee beans monthly."),
        new(DocId(27), "Corporate Travel Meal Reimbursement Policy",
            "Employees traveling for customer workshops submit itemized meal receipts within fourteen business days through the expense portal."),
        new(DocId(28), "Quarterly Offsite Catering and Venue Logistics",
            "Event coordinators finalize conference room seating charts, vegetarian lunch platters, and shuttle schedules two weeks prior to the offsite."),
        new(DocId(29), "Employee Laptop Hardware Refresh Program",
            "Full-time staff become eligible for a standard laptop hardware refresh cycle every thirty-six months with IT asset pickup."),
        new(DocId(30), "Ergonomic Standing Desk Setup Guidelines",
            "Adjust monitor stands to eye level, position keyboard trays at ninety degrees elbow angle, and alternate sitting and standing intervals.")
    ];

    private static List<GoldenQuery> Build25GoldenQueries() =>
    [
        new("PostgreSQL row level security tenant isolation", new HashSet<Guid> { DocId(1) }),
        new("SQL Server temporal tables historical audit records", new HashSet<Guid> { DocId(2) }),
        new("Kubernetes pod security non-root read-only filesystem", new HashSet<Guid> { DocId(3) }),
        new("Horizontal Pod Autoscaler CPU utilization scale-down window", new HashSet<Guid> { DocId(4) }),
        new("EF Core HasQueryFilter multi-tenant isolation", new HashSet<Guid> { DocId(5) }),
        new("OAuth2 PKCE rotating refresh tokens JWT", new HashSet<Guid> { DocId(6) }),
        new("API key HMAC-SHA256 hashing timing attacks", new HashSet<Guid> { DocId(7) }),
        new("Redis Lua sliding window rate limiting HTTP 429", new HashSet<Guid> { DocId(8) }),
        new("transactional outbox SHA-256 idempotency deduplication", new HashSet<Guid> { DocId(9) }),
        new("Reciprocal Rank Fusion BM25 vector similarity k 60", new HashSet<Guid> { DocId(10) }),
        new("semantic chunker sliding overlap sentence boundaries", new HashSet<Guid> { DocId(11) }),
        new("OpenTelemetry traceparent OTLP distributed tracing latency", new HashSet<Guid> { DocId(12) }),
        new("Prometheus error budget burn rate alerting SLO", new HashSet<Guid> { DocId(13) }),
        new("zero-downtime expand-and-contract database schema migrations", new HashSet<Guid> { DocId(14) }),
        new("tenant monthly token quota metering HTTP 429", new HashSet<Guid> { DocId(15) }),
        new("SOC 2 Type II immutable audit logs AES-256 KMS", new HashSet<Guid> { DocId(16) }),
        new("GDPR right to erasure vector index purge", new HashSet<Guid> { DocId(17) }),
        new("Polly circuit breaker exponential backoff jitter failover", new HashSet<Guid> { DocId(18) }),
        new("React 19 highlight spans citation viewer accessibility", new HashSet<Guid> { DocId(19) }),
        new("Docker multi-stage distroless image SBOM hardening", new HashSet<Guid> { DocId(20) }),
        new("GitHub Actions TreatWarningsAsErrors CI quality gates", new HashSet<Guid> { DocId(21) }),
        new("SEV-1 incident response blameless postmortem RCA runbook", new HashSet<Guid> { DocId(22) }),
        new("HNSW scalar int8 quantization ef_search vector memory", new HashSet<Guid> { DocId(23) }),
        new("prompt injection XML delimiters grounded citations refusal", new HashSet<Guid> { DocId(24) }),
        new("disaster recovery RPO RTO cross-region failover drills", new HashSet<Guid> { DocId(25) })
    ];
}

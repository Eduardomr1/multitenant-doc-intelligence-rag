using System.Net;
using System.Text;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
using DocIntel.Infrastructure.Caching;
using DocIntel.Infrastructure.Rag;

namespace DocIntel.UnitTests;

public sealed class TenantCacheAndSynthesizerTests
{
    [Fact]
    public async Task InMemoryTenantCache_IsolatesIdenticalKeysAcrossTenants()
    {
        var cache = new InMemoryTenantCache();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        const string category = "rag-query";
        const string key = "kubernetes-pod-security";

        int tenantAFactoryCalls = 0;
        int tenantBFactoryCalls = 0;

        string valueA1 = await cache.GetOrCreateAsync(
            tenantA,
            category,
            key,
            _ =>
            {
                Interlocked.Increment(ref tenantAFactoryCalls);
                return Task.FromResult("Tenant-A-Secret-Answer");
            });

        string valueB1 = await cache.GetOrCreateAsync(
            tenantB,
            category,
            key,
            _ =>
            {
                Interlocked.Increment(ref tenantBFactoryCalls);
                return Task.FromResult("Tenant-B-Isolated-Answer");
            });

        string valueA2 = await cache.GetOrCreateAsync(
            tenantA,
            category,
            key,
            _ =>
            {
                Interlocked.Increment(ref tenantAFactoryCalls);
                return Task.FromResult("SHOULD-NOT-RUN");
            });

        string valueB2 = await cache.GetOrCreateAsync(
            tenantB,
            category,
            key,
            _ =>
            {
                Interlocked.Increment(ref tenantBFactoryCalls);
                return Task.FromResult("SHOULD-NOT-RUN");
            });

        Assert.Equal("Tenant-A-Secret-Answer", valueA1);
        Assert.Equal("Tenant-A-Secret-Answer", valueA2);
        Assert.Equal("Tenant-B-Isolated-Answer", valueB1);
        Assert.Equal("Tenant-B-Isolated-Answer", valueB2);
        Assert.Equal(1, tenantAFactoryCalls);
        Assert.Equal(1, tenantBFactoryCalls);

        string expectedKeyA = InMemoryTenantCache.BuildCacheKey(tenantA, 0, category, key);
        string expectedKeyB = InMemoryTenantCache.BuildCacheKey(tenantB, 0, category, key);
        Assert.Equal($"t:{tenantA:N}:g:0:{category}:{key}", expectedKeyA);
        Assert.Equal($"t:{tenantB:N}:g:0:{category}:{key}", expectedKeyB);
        Assert.NotEqual(expectedKeyA, expectedKeyB);
    }

    [Fact]
    public async Task InMemoryTenantCache_TracksHitsMissesAndEntriesAtomically()
    {
        var cache = new InMemoryTenantCache();
        var tenantId = Guid.NewGuid();

        Assert.Equal(new TenantCacheStats(0, 0, 0), cache.GetStats());

        _ = await cache.GetOrCreateAsync(tenantId, "usage", "summary", _ => Task.FromResult(100));
        _ = await cache.GetOrCreateAsync(tenantId, "usage", "quota", _ => Task.FromResult(200));

        var afterMisses = cache.GetStats();
        Assert.Equal(0, afterMisses.Hits);
        Assert.Equal(2, afterMisses.Misses);
        Assert.Equal(2, afterMisses.ApproximateEntries);

        const int parallelReads = 24;
        var tasks = Enumerable.Range(0, parallelReads)
            .Select(_ => cache.GetOrCreateAsync(tenantId, "usage", "summary", _ => Task.FromResult(-1)))
            .ToArray();

        int[] results = await Task.WhenAll(tasks);
        Assert.All(results, r => Assert.Equal(100, r));

        var afterHits = cache.GetStats();
        Assert.Equal(parallelReads, afterHits.Hits);
        Assert.Equal(2, afterHits.Misses);
        Assert.Equal(2, afterHits.ApproximateEntries);
    }

    [Fact]
    public async Task InMemoryTenantCache_InvalidateTenant_OnlyAffectsTargetTenantAndPrunesStaleKeys()
    {
        var cache = new InMemoryTenantCache();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        int tenantAVersion = 0;
        int tenantBVersion = 0;

        string a1 = await cache.GetOrCreateAsync(tenantA, "query", "k1", _ => Task.FromResult($"A-v{++tenantAVersion}"));
        string a2 = await cache.GetOrCreateAsync(tenantA, "query", "k2", _ => Task.FromResult($"A-k2-v{tenantAVersion}"));
        string b1 = await cache.GetOrCreateAsync(tenantB, "query", "k1", _ => Task.FromResult($"B-v{++tenantBVersion}"));

        Assert.Equal("A-v1", a1);
        Assert.Equal("A-k2-v1", a2);
        Assert.Equal("B-v1", b1);
        Assert.Equal(3, cache.GetStats().ApproximateEntries);

        // O(1) generation increment + stale key pruning exclusively for tenantA
        cache.InvalidateTenant(tenantA);

        Assert.Equal(1, cache.GetTenantGeneration(tenantA));
        Assert.Equal(0, cache.GetTenantGeneration(tenantB));
        Assert.Equal(1, cache.GetStats().ApproximateEntries);

        // Tenant B remains a cache HIT with zero recomputation
        string b1After = await cache.GetOrCreateAsync(tenantB, "query", "k1", _ => Task.FromResult($"B-v{++tenantBVersion}"));
        Assert.Equal("B-v1", b1After);
        Assert.Equal(1, tenantBVersion);

        // Tenant A misses and recomputes under generation 1
        string a1After = await cache.GetOrCreateAsync(tenantA, "query", "k1", _ => Task.FromResult($"A-v{++tenantAVersion}"));
        Assert.Equal("A-v2", a1After);
        Assert.Equal(2, tenantAVersion);

        var stats = cache.GetStats();
        Assert.Equal(1, stats.Hits);
        Assert.Equal(4, stats.Misses);
        Assert.Equal(2, stats.ApproximateEntries);
    }

    [Fact]
    public async Task InMemoryTenantCache_ExpiresEntriesAfterTtl()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var cache = new InMemoryTenantCache(defaultTtl: TimeSpan.FromMinutes(5), timeProvider: fakeTime);
        var tenantId = Guid.NewGuid();
        int invocations = 0;

        string initial = await cache.GetOrCreateAsync(
            tenantId,
            "embeddings",
            "doc-42",
            _ => Task.FromResult($"run-{++invocations}"),
            ttl: TimeSpan.FromSeconds(30));

        // Still valid at +29s -> HIT
        fakeTime.Advance(TimeSpan.FromSeconds(29));
        string stillCached = await cache.GetOrCreateAsync(
            tenantId,
            "embeddings",
            "doc-42",
            _ => Task.FromResult($"run-{++invocations}"),
            ttl: TimeSpan.FromSeconds(30));

        Assert.Equal("run-1", initial);
        Assert.Equal("run-1", stillCached);
        Assert.Equal(1, invocations);
        Assert.Equal(1, cache.GetStats().Hits);

        // Advance past 30s TTL -> expired -> MISS and recompute
        fakeTime.Advance(TimeSpan.FromSeconds(2));
        string refreshed = await cache.GetOrCreateAsync(
            tenantId,
            "embeddings",
            "doc-42",
            _ => Task.FromResult($"run-{++invocations}"),
            ttl: TimeSpan.FromSeconds(30));

        Assert.Equal("run-2", refreshed);
        Assert.Equal(2, invocations);
        Assert.Equal(1, cache.GetStats().Hits);
        Assert.Equal(2, cache.GetStats().Misses);
    }

    [Fact]
    public async Task InMemoryTenantCache_DoesNotRepopulateStaleGenerationAfterConcurrentInvalidation()
    {
        var cache = new InMemoryTenantCache();
        var tenantId = Guid.NewGuid();
        var factoryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var inFlightTask = cache.GetOrCreateAsync(
            tenantId,
            "query",
            "race-key",
            async _ =>
            {
                factoryStarted.SetResult();
                await releaseFactory.Task;
                return "stale-value";
            });

        await factoryStarted.Task;
        cache.InvalidateTenant(tenantId);
        releaseFactory.SetResult();

        string inFlightResult = await inFlightTask;
        Assert.Equal("stale-value", inFlightResult);
        Assert.Equal(0, cache.GetStats().ApproximateEntries);

        string freshResult = await cache.GetOrCreateAsync(
            tenantId,
            "query",
            "race-key",
            _ => Task.FromResult("fresh-value"));

        Assert.Equal("fresh-value", freshResult);
    }

    [Fact]
    public async Task ExtractiveAnswerSynthesizer_StreamsIncrementalChunksMatchingSynthesizedAnswer()
    {
        var synthesizer = new ExtractiveAnswerSynthesizer(wordsPerChunk: 3);
        var citations = CreateSampleCitations();
        const string query = "How is tenant isolation enforced?";

        Assert.Equal("local-extractive-v1", synthesizer.ProviderName);

        string expected = HybridSearchEngine.SynthesizeAnswer(query, citations);
        string synthesized = await synthesizer.SynthesizeAsync(query, citations);
        Assert.Equal(expected, synthesized);

        var streamedChunks = new List<string>();
        await foreach (string chunk in synthesizer.StreamAnswerAsync(query, citations))
        {
            Assert.False(string.IsNullOrEmpty(chunk));
            streamedChunks.Add(chunk);
        }

        Assert.True(streamedChunks.Count > 3);
        Assert.Equal(synthesized, string.Concat(streamedChunks));
    }

    [Fact]
    public async Task ExtractiveAnswerSynthesizer_StreamAnswerAsync_SupportsPreAndMidStreamCancellation()
    {
        var synthesizer = new ExtractiveAnswerSynthesizer(wordsPerChunk: 2);
        var citations = CreateSampleCitations();
        const string query = "Explain row level isolation and hybrid search";

        // 1. Already cancelled token throws immediately
        using (var preCancelled = new CancellationTokenSource())
        {
            preCancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (string _ in synthesizer.StreamAnswerAsync(query, citations, preCancelled.Token))
                {
                }
            });
        }

        // 2. Mid-stream cancellation stops after first chunk
        using var midCts = new CancellationTokenSource();
        var received = new List<string>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (string chunk in synthesizer.StreamAnswerAsync(query, citations, midCts.Token))
            {
                received.Add(chunk);
                if (received.Count == 1)
                {
                    midCts.Cancel();
                }
            }
        });

        Assert.Single(received);
    }

    [Fact]
    public async Task HttpAnswerSynthesizer_FallsBackSafely_WhenUnconfiguredOrEndpointFails()
    {
        var citations = CreateSampleCitations();
        const string query = "What enforces tenant isolation?";
        string expectedFallback = HybridSearchEngine.SynthesizeAnswer(query, citations);

        // Unconfigured provider (defaults to Local, null Endpoint/ApiKey)
        using var unconfiguredClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("HTTP should not be called when unconfigured.")));
        var unconfiguredSynthesizer = new HttpAnswerSynthesizer(unconfiguredClient, new SynthesisOptions());

        Assert.Equal("local-extractive-v1", unconfiguredSynthesizer.ProviderName);
        Assert.Equal(expectedFallback, await unconfiguredSynthesizer.SynthesizeAsync(query, citations));

        var unconfiguredStream = new List<string>();
        await foreach (string chunk in unconfiguredSynthesizer.StreamAnswerAsync(query, citations))
        {
            unconfiguredStream.Add(chunk);
        }
        Assert.Equal(expectedFallback, string.Concat(unconfiguredStream));

        // Configured provider whose remote endpoint fails with HTTP 503
        using var failingClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        var failingOptions = new SynthesisOptions
        {
            Provider = "OpenAI",
            Endpoint = "https://api.example.test/v1/chat/completions",
            ApiKey = "sk-test-123",
            Model = "gpt-4o-mini"
        };
        var failingSynthesizer = new HttpAnswerSynthesizer(failingClient, failingOptions);

        Assert.Equal("http-openai-gpt-4o-mini", failingSynthesizer.ProviderName);
        Assert.Equal(expectedFallback, await failingSynthesizer.SynthesizeAsync(query, citations));

        var fallbackStream = new List<string>();
        await foreach (string chunk in failingSynthesizer.StreamAnswerAsync(query, citations))
        {
            fallbackStream.Add(chunk);
        }
        Assert.Equal(expectedFallback, string.Concat(fallbackStream));
    }

    [Fact]
    public async Task HttpAnswerSynthesizer_ParsesOpenAiJsonAndStreamsSseFrames()
    {
        var citations = CreateSampleCitations();
        const string query = "Summarize tenant isolation";
        string? observedAuthHeader = null;

        using var httpClient = new HttpClient(new StubHttpMessageHandler(async (request, ct) =>
        {
            observedAuthHeader = request.Headers.Authorization?.ToString();
            string body = await request.Content!.ReadAsStringAsync(ct);

            if (body.Contains("\"stream\":true", StringComparison.Ordinal))
            {
                const string ssePayload =
                    "data: {\"choices\":[{\"delta\":{\"content\":\"Tenant \"}}]}\n\n" +
                    "data: {\"choices\":[{\"delta\":{\"content\":\"isolation [1]\"}}]}\n\n" +
                    "data: [DONE]\n\n";

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream")
                };
            }

            const string jsonPayload =
                "{\"choices\":[{\"message\":{\"content\":\"Grounded summary [1]\"}}]}";

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };
        }));

        var options = new SynthesisOptions
        {
            Provider = "OpenAI",
            Endpoint = "https://api.example.test/v1/chat/completions",
            ApiKey = "sk-secret",
            Model = "gpt-4o-mini"
        };

        var synthesizer = new HttpAnswerSynthesizer(httpClient, options);

        string answer = await synthesizer.SynthesizeAsync(query, citations);
        Assert.Equal("Grounded summary [1]", answer);
        Assert.Equal("Bearer sk-secret", observedAuthHeader);

        var chunks = new List<string>();
        await foreach (string token in synthesizer.StreamAnswerAsync(query, citations))
        {
            chunks.Add(token);
        }

        Assert.Equal(["Tenant ", "isolation [1]"], chunks);
    }

    private static IReadOnlyList<CitationDto> CreateSampleCitations() =>
    [
        new CitationDto(
            Guid.NewGuid(),
            "Architecture Guide",
            PageNumber: 3,
            ChunkIndex: 0,
            Snippet: "EF Core Global Query Filters enforce strict tenant isolation across every database query.",
            Score: 0.0325,
            VectorScore: 0.91,
            Bm25Score: 4.12),
        new CitationDto(
            Guid.NewGuid(),
            "Security Runbook",
            PageNumber: 7,
            ChunkIndex: 2,
            Snippet: "SQL Server row-level partitioning and per-tenant cache namespaces prevent cross-tenant leakage.",
            Score: 0.0298,
            VectorScore: 0.84,
            Bm25Score: 3.45)
    ];

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FakeTimeProvider(DateTimeOffset startTime)
        {
            _utcNow = startTime;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }
}

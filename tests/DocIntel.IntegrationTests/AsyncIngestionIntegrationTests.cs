using System.Net;
using System.Net.Http.Json;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace DocIntel.IntegrationTests;

public sealed class AsyncIngestionIntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public AsyncIngestionIntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task IdempotencyKeyReplay_ReturnsSameDocumentWithoutDoubleChargingTokens()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var usageBefore = await client.GetFromJsonAsync<TenantUsageDto>("/api/v1/tenants/usage");
        Assert.NotNull(usageBefore);

        string idempKey = $"idem-{Guid.NewGuid():N}";
        var payload = new IngestDocumentRequest(
            "Idempotent Architecture Guide",
            "Idempotent ingestion guarantees safe retries across distributed API gateways.",
            "text/plain");

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents")
        {
            Content = JsonContent.Create(payload)
        };
        req1.Headers.Add("Idempotency-Key", idempKey);

        var resp1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        var doc1 = await resp1.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(doc1);

        var usageAfterFirst = await client.GetFromJsonAsync<TenantUsageDto>("/api/v1/tenants/usage");
        Assert.NotNull(usageAfterFirst);
        Assert.True(usageAfterFirst.MonthlyTokensUsed > usageBefore.MonthlyTokensUsed);

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents")
        {
            Content = JsonContent.Create(payload)
        };
        req2.Headers.Add("Idempotency-Key", idempKey);

        var resp2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        Assert.True(resp2.Headers.TryGetValues("X-Idempotent-Replay", out var replayValues));
        Assert.Contains("true", replayValues);

        var doc2 = await resp2.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(doc2);
        Assert.Equal(doc1.Id, doc2.Id);

        var usageAfterReplay = await client.GetFromJsonAsync<TenantUsageDto>("/api/v1/tenants/usage");
        Assert.NotNull(usageAfterReplay);
        Assert.Equal(usageAfterFirst.MonthlyTokensUsed, usageAfterReplay.MonthlyTokensUsed);
    }

    [Fact]
    public async Task DuplicateContentHash_Returns409InSameTenant_ButAllowedInOtherTenant()
    {
        var alphaClient = _factory.CreateClient();
        alphaClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var betaClient = _factory.CreateClient();
        betaClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        var sharedPayload = new IngestDocumentRequest(
            "Shared Compliance Clause",
            $"Unique dedup content block {Guid.NewGuid():N} covering SOC2 Type II controls.",
            "text/markdown");

        var first = await alphaClient.PostAsJsonAsync("/api/v1/documents", sharedPayload);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var duplicate = await alphaClient.PostAsJsonAsync("/api/v1/documents", sharedPayload);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var problem = await duplicate.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(409, problem.Status);
        Assert.Equal("Duplicate document content", problem.Title);

        // Tenant Beta can ingest identical content independently
        var betaIngest = await betaClient.PostAsJsonAsync("/api/v1/documents", sharedPayload);
        Assert.Equal(HttpStatusCode.Created, betaIngest.StatusCode);
    }

    [Fact]
    public async Task AsyncIngestion_Returns202_TransitionsToIndexed_AndEnforcesStatusIsolation()
    {
        var alphaClient = _factory.CreateClient();
        alphaClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var betaClient = _factory.CreateClient();
        betaClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        string uniqueMarker = $"nebula{Guid.NewGuid():N}";
        var resp = await alphaClient.PostAsJsonAsync("/api/v1/documents?async=true", new IngestDocumentRequest(
            "Async Channel Spec",
            $"[Page 1] The {uniqueMarker} pipeline processes embeddings via System.Threading.Channels.",
            "text/markdown"));

        Assert.Equal(HttpStatusCode.Accepted, resp.StatusCode);
        var accepted = await resp.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(accepted);

        // Poll GET /api/v1/documents/{id}/status until Indexed
        DocumentStatusDto? finalStatus = null;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var statusResp = await alphaClient.GetAsync($"/api/v1/documents/{accepted.Id}/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            finalStatus = await statusResp.Content.ReadFromJsonAsync<DocumentStatusDto>();
            if (finalStatus?.Status == DocumentStatuses.Indexed)
            {
                break;
            }
            await Task.Delay(50);
        }

        Assert.NotNull(finalStatus);
        Assert.Equal(DocumentStatuses.Indexed, finalStatus.Status);
        Assert.True(finalStatus.ChunkCount >= 1);
        Assert.NotNull(finalStatus.ProcessedAt);

        // Verify Tenant B cannot inspect Tenant A's document status
        var crossTenantStatus = await betaClient.GetAsync($"/api/v1/documents/{accepted.Id}/status");
        Assert.Equal(HttpStatusCode.NotFound, crossTenantStatus.StatusCode);

        // Verify indexed chunks are retrievable via hybrid search
        var queryResp = await alphaClient.PostAsJsonAsync("/api/v1/query", new QueryRequest(uniqueMarker, 3));
        Assert.Equal(HttpStatusCode.OK, queryResp.StatusCode);
        var queryResult = await queryResp.Content.ReadFromJsonAsync<QueryResponse>();
        Assert.NotNull(queryResult);
        Assert.Contains(queryResult.Citations, c => c.DocumentId == accepted.Id);
    }
}

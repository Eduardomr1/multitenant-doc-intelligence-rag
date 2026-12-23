using System.Net;
using System.Net.Http.Json;
using DocIntel.Application.Contracts;

namespace DocIntel.IntegrationTests;

public sealed class BatchAndInspectorIntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public BatchAndInspectorIntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task BatchIngest_HandlesMixedNewDuplicateAndInvalidItems()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        string uniqueA = $"batchA-{Guid.NewGuid():N}";
        string uniqueB = $"batchB-{Guid.NewGuid():N}";

        var resp = await client.PostAsJsonAsync("/api/v1/documents/batch", new BatchIngestRequest(
        [
            new IngestDocumentRequest("Batch Doc 1", $"Content {uniqueA} for batch indexing.", "text/plain"),
            new IngestDocumentRequest("Batch Doc 1 Duplicate", $"Content {uniqueA} for batch indexing.", "text/plain"),
            new IngestDocumentRequest("Batch Doc 2", $"Content {uniqueB} with markdown.", "text/markdown"),
            new IngestDocumentRequest("", "Missing title should fail item cleanly", "text/plain")
        ]));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var batch = await resp.Content.ReadFromJsonAsync<BatchIngestResponse>();
        Assert.NotNull(batch);
        Assert.Equal(4, batch.TotalRequested);
        Assert.Equal(2, batch.SucceededCount);
        Assert.Equal(2, batch.FailedCount);
        Assert.Equal("Indexed", batch.Results[0].Outcome);
        Assert.Equal("Duplicate", batch.Results[1].Outcome);
        Assert.Equal("Indexed", batch.Results[2].Outcome);
        Assert.Equal("Failed", batch.Results[3].Outcome);
    }

    [Fact]
    public async Task GetDocumentChunks_ReturnsOrderedPagesAndOffsets_AndIsolatesTenants()
    {
        var alpha = _factory.CreateClient();
        alpha.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var beta = _factory.CreateClient();
        beta.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        string marker = $"chunkinspect-{Guid.NewGuid():N}";
        var ingestResp = await alpha.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Chunked Spec",
            $"[Page 1] Intro section {marker}.\n[Page 2] Second page details for inspection.",
            "text/markdown"));
        Assert.Equal(HttpStatusCode.Created, ingestResp.StatusCode);
        var created = await ingestResp.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(created);

        var chunks = await alpha.GetFromJsonAsync<List<DocumentChunkDetailDto>>($"/api/v1/documents/{created.Id}/chunks");
        Assert.NotNull(chunks);
        Assert.NotEmpty(chunks);
        Assert.Equal(0, chunks[0].ChunkIndex);
        Assert.True(chunks[0].EndOffset > chunks[0].StartOffset);

        // Tenant B must receive 404 when inspecting Tenant A's chunks
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/api/v1/documents/{created.Id}/chunks")).StatusCode);
    }

    [Fact]
    public async Task TestWebhookPing_ReturnsSignedHmacHeader_AndIsolatesCrossTenantAccess()
    {
        var alpha = _factory.CreateClient();
        alpha.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var beta = _factory.CreateClient();
        beta.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        var createResp = await alpha.PostAsJsonAsync("/api/v1/webhooks", new CreateWebhookRequest(
            "https://ping.example.invalid/hook",
            ["document.indexed"]));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<CreatedWebhookDto>();
        Assert.NotNull(created);

        // Tenant B cannot ping Tenant A's webhook
        Assert.Equal(HttpStatusCode.NotFound, (await beta.PostAsync($"/api/v1/webhooks/{created.Webhook.Id}/test", null)).StatusCode);

        // Tenant A receives signed HMAC test result payload cleanly (even if remote host is unreachable)
        var pingResp = await alpha.PostAsync($"/api/v1/webhooks/{created.Webhook.Id}/test", null);
        Assert.Equal(HttpStatusCode.OK, pingResp.StatusCode);
        var ping = await pingResp.Content.ReadFromJsonAsync<WebhookTestResultDto>();
        Assert.NotNull(ping);
        Assert.Equal("webhook.test", ping.EventType);
        Assert.StartsWith("t=", ping.SignatureHeader);
        Assert.Contains(",v1=", ping.SignatureHeader);

        await alpha.DeleteAsync($"/api/v1/webhooks/{created.Webhook.Id}");
    }
}

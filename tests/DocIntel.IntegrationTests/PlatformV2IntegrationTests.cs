using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DocIntel.Application.Contracts;

namespace DocIntel.IntegrationTests;

public sealed class PlatformV2IntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public PlatformV2IntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MultipartUpload_ParsesCsvWithTags_AndSupportsFacetAndTagSearch()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "corr-upload-001");

        string marker = $"pulsar{Guid.NewGuid():N}";
        string csv = $"Service,Owner,Note\n\"billing-v2\",\"Payments\",\"{marker} handles PCI tokenization\"\n";

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(fileContent, "file", "services.csv");
        form.Add(new StringContent("Service Inventory"), "title");
        form.Add(new StringContent("finops,pci"), "tags");
        form.Add(new StringContent("catalog"), "category");

        var uploadResp = await client.PostAsync("/api/v1/documents/upload", form);
        Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
        Assert.Equal("corr-upload-001", uploadResp.Headers.GetValues("X-Correlation-Id").First());

        var uploaded = await uploadResp.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(uploaded);
        Assert.Equal("text/csv", uploaded.ContentType);
        Assert.Contains("pci", uploaded.Tags ?? Array.Empty<string>());

        var taggedDocs = await client.GetFromJsonAsync<List<DocumentSummaryDto>>("/api/v1/documents?tag=pci&search=Inventory");
        Assert.NotNull(taggedDocs);
        Assert.Contains(taggedDocs, d => d.Id == uploaded.Id);

        // Stream SSE RAG query filtered by tag
        var streamResp = await client.PostAsJsonAsync("/api/v1/query/stream", new QueryRequest(
            $"{marker} PCI tokenization",
            TopK: 3,
            Tags: ["pci"]));
        Assert.Equal(HttpStatusCode.OK, streamResp.StatusCode);
        Assert.Equal("text/event-stream", streamResp.Content.Headers.ContentType?.MediaType);

        string sseBody = await streamResp.Content.ReadAsStringAsync();
        Assert.Contains("event: citations", sseBody);
        Assert.Contains("event: delta", sseBody);
        Assert.Contains("event: done", sseBody);
        Assert.Contains(uploaded.Id.ToString(), sseBody);
    }

    [Fact]
    public async Task ChatSessions_PersistMultiTurnHistory_AndIsolateCrossTenantAccess()
    {
        var alpha = _factory.CreateClient();
        alpha.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var beta = _factory.CreateClient();
        beta.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        var createResp = await alpha.PostAsJsonAsync("/api/v1/sessions", new CreateSessionRequest("Architecture Review"));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var session = await createResp.Content.ReadFromJsonAsync<ChatSessionSummaryDto>();
        Assert.NotNull(session);

        var msgResp = await alpha.PostAsJsonAsync(
            $"/api/v1/sessions/{session.Id}/messages",
            new SendSessionMessageRequest("Summarize security standards", 3));
        Assert.Equal(HttpStatusCode.OK, msgResp.StatusCode);
        var reply = await msgResp.Content.ReadFromJsonAsync<ChatMessageDto>();
        Assert.NotNull(reply);
        Assert.Equal("assistant", reply.Role);

        var detail = await alpha.GetFromJsonAsync<ChatSessionDetailDto>($"/api/v1/sessions/{session.Id}");
        Assert.NotNull(detail);
        Assert.Equal(2, detail.Messages.Count);

        // Tenant B cannot access or delete Tenant A's session
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/api/v1/sessions/{session.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.DeleteAsync($"/api/v1/sessions/{session.Id}")).StatusCode);
    }

    [Fact]
    public async Task AnalyticsAndTenantAdmin_WorkEndToEndWithProvisionedApiKey()
    {
        var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var analytics = await admin.GetFromJsonAsync<TenantAnalyticsDto>("/api/v1/tenants/analytics");
        Assert.NotNull(analytics);
        Assert.Equal("tenant-alpha", analytics.TenantSlug);

        string newSlug = $"tenant-e2e-{Guid.NewGuid():N}"[..24];
        var createTenantResp = await admin.PostAsJsonAsync("/api/v1/admin/tenants", new CreateTenantAdminRequest(
            newSlug,
            "E2E Provisioned Tenant",
            15_000));
        Assert.Equal(HttpStatusCode.Created, createTenantResp.StatusCode);
        var provisioned = await createTenantResp.Content.ReadFromJsonAsync<TenantAdminDto>();
        Assert.NotNull(provisioned);
        Assert.False(string.IsNullOrWhiteSpace(provisioned.InitialApiKey));

        // Authenticate immediately using the newly provisioned API key
        var newTenantClient = _factory.CreateClient();
        newTenantClient.DefaultRequestHeaders.Add("X-Api-Key", provisioned.InitialApiKey);
        var whoami = await newTenantClient.GetFromJsonAsync<WhoAmIDto>("/api/v1/auth/whoami");
        Assert.NotNull(whoami);
        Assert.Equal(newSlug, whoami.TenantSlug);

        // Adjust quota and export CSV
        var patchResp = await admin.PatchAsJsonAsync(
            $"/api/v1/admin/tenants/{newSlug}/quota",
            new UpdateTenantQuotaRequest(30_000, ResetCurrentUsage: true));
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);

        var csvResp = await admin.GetAsync("/api/v1/admin/tenants/export.csv");
        Assert.Equal(HttpStatusCode.OK, csvResp.StatusCode);
        string csv = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains("TenantSlug,TenantName,MonthlyTokenQuota", csv);
        Assert.Contains(newSlug, csv);
    }
}

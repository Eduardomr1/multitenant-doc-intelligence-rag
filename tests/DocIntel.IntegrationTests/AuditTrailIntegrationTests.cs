using System.Net;
using System.Net.Http.Json;
using DocIntel.Application.Contracts;

namespace DocIntel.IntegrationTests;

public sealed class AuditTrailIntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public AuditTrailIntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task IngestQueryAndDelete_RecordImmutableAuditEvents_AndEnforceTenantIsolation()
    {
        var alphaClient = _factory.CreateClient();
        alphaClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var betaClient = _factory.CreateClient();
        betaClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        var ingestResp = await alphaClient.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Audit Isolation Policy",
            "Immutable audit logs guarantee full compliance across multi-tenant boundaries.",
            "text/plain"));
        Assert.Equal(HttpStatusCode.Created, ingestResp.StatusCode);
        var created = await ingestResp.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(created);

        var queryResp = await alphaClient.PostAsJsonAsync("/api/v1/query", new QueryRequest("immutable audit logs", 3));
        Assert.Equal(HttpStatusCode.OK, queryResp.StatusCode);

        var deleteResp = await alphaClient.DeleteAsync($"/api/v1/documents/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        // Tenant Alpha sees all 3 lifecycle events
        var auditAlpha = await alphaClient.GetFromJsonAsync<PagedAuditResponse>("/api/v1/audit?page=1&pageSize=20");
        Assert.NotNull(auditAlpha);
        Assert.Contains(auditAlpha.Items, e => e.Action == "document.ingested" && e.ResourceId == created.Id.ToString() && e.Actor == "api-key:di_alpha_ful");
        Assert.Contains(auditAlpha.Items, e => e.Action == "query.executed" && e.Actor == "api-key:di_alpha_ful");
        Assert.Contains(auditAlpha.Items, e => e.Action == "document.deleted" && e.ResourceId == created.Id.ToString());

        // Action filtering and pagination
        var filtered = await alphaClient.GetFromJsonAsync<PagedAuditResponse>("/api/v1/audit?action=document.ingested&page=1&pageSize=1");
        Assert.NotNull(filtered);
        Assert.Single(filtered.Items);
        Assert.All(filtered.Items, e => Assert.Equal("document.ingested", e.Action));

        // Strict multi-tenant isolation: Tenant Beta must never read Tenant Alpha's audit trail
        var auditBeta = await betaClient.GetFromJsonAsync<PagedAuditResponse>("/api/v1/audit?page=1&pageSize=50");
        Assert.NotNull(auditBeta);
        Assert.DoesNotContain(auditBeta.Items, e => e.ResourceId == created.Id.ToString());
        Assert.DoesNotContain(auditBeta.Items, e => e.Actor == "api-key:di_alpha_ful");
    }

    [Fact]
    public async Task QuotaExceededAndScopeDenied_RecordSecurityAuditEvents()
    {
        // Trigger 429 quota rejection for tenant-tight
        var tightClient = _factory.CreateClient();
        tightClient.DefaultRequestHeaders.Add("X-Tenant-Id", "tenant-tight");

        var oversize = string.Join(" ", Enumerable.Range(1, 25).Select(i => $"word{i}"));
        var throttledResp = await tightClient.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Oversized Audit Trigger",
            oversize,
            "text/plain"));
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledResp.StatusCode);

        var tightAudit = await tightClient.GetFromJsonAsync<PagedAuditResponse>("/api/v1/audit?action=quota.exceeded");
        Assert.NotNull(tightAudit);
        Assert.Contains(tightAudit.Items, e => e.Action == "quota.exceeded" && e.Outcome == "Throttled");

        // Trigger 403 RBAC scope denial with read-only key
        var readOnlyClient = _factory.CreateClient();
        readOnlyClient.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaReadOnlyApiKey);

        var deniedWrite = await readOnlyClient.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Denied Write",
            "Should be denied and audited.",
            "text/plain"));
        Assert.Equal(HttpStatusCode.Forbidden, deniedWrite.StatusCode);

        // Read-only key cannot access GET /api/v1/audit (requires admin:usage)
        var deniedAuditRead = await readOnlyClient.GetAsync("/api/v1/audit");
        Assert.Equal(HttpStatusCode.Forbidden, deniedAuditRead.StatusCode);

        // Full key on tenant-alpha can inspect the recorded auth.scope_denied events
        var alphaAdmin = _factory.CreateClient();
        alphaAdmin.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);
        var scopeDeniedAudit = await alphaAdmin.GetFromJsonAsync<PagedAuditResponse>("/api/v1/audit?action=auth.scope_denied");
        Assert.NotNull(scopeDeniedAudit);
        Assert.Contains(scopeDeniedAudit.Items, e => e.Actor == "api-key:di_alpha_rea" && e.Outcome == "Denied");
    }
}

using System.Net;
using System.Net.Http.Json;
using DocIntel.Application.Contracts;

namespace DocIntel.IntegrationTests;

public sealed class TemplatesAndFeedbackIntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public TemplatesAndFeedbackIntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PromptTemplates_CreateExecuteAndIsolateCrossTenantAccess()
    {
        var alpha = _factory.CreateClient();
        alpha.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var beta = _factory.CreateClient();
        beta.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        string marker = $"tpl{Guid.NewGuid():N}";
        var ingest = await alpha.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Template Target Policy",
            $"Service {marker} maintains a 99.99% uptime SLA with active-active failover.",
            "text/plain",
            Tags: ["sla"]));
        Assert.Equal(HttpStatusCode.Created, ingest.StatusCode);

        string tplName = $"sla-check-{Guid.NewGuid():N}"[..24];
        var createResp = await alpha.PostAsJsonAsync("/api/v1/templates", new CreatePromptTemplateRequest(
            tplName,
            "What is the uptime SLA for {{service}}?",
            "Checks SLA guarantees",
            DefaultTopK: 3,
            DefaultTags: ["sla"]));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<PromptTemplateDto>();
        Assert.NotNull(created);
        Assert.Equal(["service"], created.Variables);

        // Missing variable returns 400
        var missingVarResp = await alpha.PostAsJsonAsync(
            $"/api/v1/templates/{created.Id}/execute",
            new ExecutePromptTemplateRequest(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.BadRequest, missingVarResp.StatusCode);

        // Valid execution returns RAG response with QueryLogId & citation
        var execResp = await alpha.PostAsJsonAsync(
            $"/api/v1/templates/{created.Id}/execute",
            new ExecutePromptTemplateRequest(new Dictionary<string, string> { ["service"] = marker }));
        Assert.Equal(HttpStatusCode.OK, execResp.StatusCode);
        var queryResult = await execResp.Content.ReadFromJsonAsync<QueryResponse>();
        Assert.NotNull(queryResult);
        Assert.NotNull(queryResult.QueryLogId);
        Assert.NotEmpty(queryResult.Citations);

        // Tenant B cannot execute or delete Tenant A's template
        Assert.Equal(HttpStatusCode.NotFound, (await beta.PostAsJsonAsync(
            $"/api/v1/templates/{created.Id}/execute",
            new ExecutePromptTemplateRequest(new Dictionary<string, string> { ["service"] = marker }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.DeleteAsync($"/api/v1/templates/{created.Id}")).StatusCode);

        // Tenant A deletes cleanly
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.DeleteAsync($"/api/v1/templates/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task QueryFeedback_RecordsRatingsCalculatesSatisfaction_AndIsolatesTenants()
    {
        var alpha = _factory.CreateClient();
        alpha.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var beta = _factory.CreateClient();
        beta.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.BetaFullApiKey);

        var q1Resp = await alpha.PostAsJsonAsync("/api/v1/query", new QueryRequest("zero trust security policy", 3));
        Assert.Equal(HttpStatusCode.OK, q1Resp.StatusCode);
        var q1 = await q1Resp.Content.ReadFromJsonAsync<QueryResponse>();
        Assert.NotNull(q1?.QueryLogId);

        // Tenant B cannot submit feedback on Tenant A's QueryLogId
        var crossTenantFeedback = await beta.PostAsJsonAsync("/api/v1/feedback", new SubmitQueryFeedbackRequest(
            q1.QueryLogId.Value,
            1,
            "Cross-tenant spoof attempt"));
        Assert.Equal(HttpStatusCode.NotFound, crossTenantFeedback.StatusCode);

        // Tenant A submits positive and negative feedback
        var fb1 = await alpha.PostAsJsonAsync("/api/v1/feedback", new SubmitQueryFeedbackRequest(
            q1.QueryLogId.Value,
            1,
            "Accurate citations"));
        Assert.Equal(HttpStatusCode.Created, fb1.StatusCode);

        var fb2 = await alpha.PostAsJsonAsync("/api/v1/feedback", new SubmitQueryFeedbackRequest(
            q1.QueryLogId.Value,
            -1,
            "Could be more concise"));
        Assert.Equal(HttpStatusCode.Created, fb2.StatusCode);

        var summary = await alpha.GetFromJsonAsync<TenantFeedbackSummaryDto>("/api/v1/feedback/summary");
        Assert.NotNull(summary);
        Assert.Equal("tenant-alpha", summary.TenantSlug);
        Assert.True(summary.PositiveCount >= 1);
        Assert.True(summary.NegativeCount >= 1);
        Assert.True(summary.SatisfactionRatePercent is > 0 and < 100);
    }
}

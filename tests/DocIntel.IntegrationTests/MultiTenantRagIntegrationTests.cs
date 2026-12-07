using System.Net;
using System.Net.Http.Json;
using DocIntel.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace DocIntel.IntegrationTests;

public sealed class MultiTenantRagIntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public MultiTenantRagIntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MissingTenantHeader_Returns400ProblemDetails()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
    }

    [Fact]
    public async Task UnknownTenantHeader_Returns404ProblemDetails()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant-Id", "non-existent-tenant");

        var response = await client.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task StrictMultiTenantIsolation_TenantBCannotSeeOrDeleteTenantADocuments()
    {
        var clientA = _factory.CreateClient();
        clientA.DefaultRequestHeaders.Add("X-Tenant-Id", "tenant-alpha");

        var clientB = _factory.CreateClient();
        clientB.DefaultRequestHeaders.Add("X-Tenant-Id", "tenant-beta");

        var ingestResp = await clientA.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Alpha Secret Architecture",
            "[Page 1] Project Falcon uses proprietary quantum key distribution over fiber.",
            "text/markdown"));

        Assert.Equal(HttpStatusCode.Created, ingestResp.StatusCode);
        var createdDoc = await ingestResp.Content.ReadFromJsonAsync<DocumentSummaryDto>();
        Assert.NotNull(createdDoc);

        // Tenant B must not list Tenant A's document
        var docsB = await clientB.GetFromJsonAsync<List<DocumentSummaryDto>>("/api/v1/documents");
        Assert.NotNull(docsB);
        Assert.DoesNotContain(docsB, d => d.Id == createdDoc.Id);

        // Tenant B query must return 0 citations from Tenant A
        var queryRespB = await clientB.PostAsJsonAsync("/api/v1/query", new QueryRequest("Project Falcon quantum key", 5));
        Assert.Equal(HttpStatusCode.OK, queryRespB.StatusCode);
        var queryResultB = await queryRespB.Content.ReadFromJsonAsync<QueryResponse>();
        Assert.NotNull(queryResultB);
        Assert.DoesNotContain(queryResultB.Citations, c => c.DocumentId == createdDoc.Id);

        // Tenant B must not be able to delete Tenant A's document
        var deleteRespB = await clientB.DeleteAsync($"/api/v1/documents/{createdDoc.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deleteRespB.StatusCode);

        // Tenant A can query and receive verifiable citations
        var queryRespA = await clientA.PostAsJsonAsync("/api/v1/query", new QueryRequest("quantum key distribution", 3));
        Assert.Equal(HttpStatusCode.OK, queryRespA.StatusCode);
        var queryResultA = await queryRespA.Content.ReadFromJsonAsync<QueryResponse>();
        Assert.NotNull(queryResultA);
        Assert.NotEmpty(queryResultA.Citations);
        Assert.Equal(createdDoc.Id, queryResultA.Citations[0].DocumentId);
        Assert.Equal(1, queryResultA.Citations[0].PageNumber);
    }

    [Fact]
    public async Task QuotaExceeded_Returns429TooManyRequestsWithProblemDetails()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant-Id", "tenant-tight");

        var largeText = string.Join(" ", Enumerable.Range(1, 30).Select(i => $"token{i}"));
        var response = await client.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Over Quota Doc",
            largeText,
            "text/plain"));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(429, problem.Status);
        Assert.Equal("Monthly token quota exceeded", problem.Title);
    }

    [Fact]
    public async Task HealthAndMetricsEndpoints_Return200Ok()
    {
        var client = _factory.CreateClient();

        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var metrics = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
    }
}

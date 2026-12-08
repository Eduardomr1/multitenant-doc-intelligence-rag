using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Security;
using Microsoft.AspNetCore.Mvc;

namespace DocIntel.IntegrationTests;

public sealed class ApiKeyAuthIntegrationTests : IClassFixture<DocIntelWebApplicationFactory>
{
    private readonly DocIntelWebApplicationFactory _factory;

    public ApiKeyAuthIntegrationTests(DocIntelWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ValidApiKey_ResolvesTenantWithoutHeader_AndReturnsWhoAmI()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);

        var response = await client.GetAsync("/api/v1/auth/whoami");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var whoami = await response.Content.ReadFromJsonAsync<WhoAmIDto>();
        Assert.NotNull(whoami);
        Assert.Equal("tenant-alpha", whoami.TenantSlug);
        Assert.Equal("api-key", whoami.AuthMode);
        Assert.Equal("di_alpha_ful", whoami.ApiKeyPrefix);
        Assert.Contains(TenantScopes.DocumentsWrite, whoami.Scopes);
    }

    [Fact]
    public async Task BearerTokenApiKey_IsAcceptedForAuthentication()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", DocIntelWebApplicationFactory.BetaFullApiKey);

        var response = await client.GetAsync("/api/v1/auth/whoami");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var whoami = await response.Content.ReadFromJsonAsync<WhoAmIDto>();
        Assert.NotNull(whoami);
        Assert.Equal("tenant-beta", whoami.TenantSlug);
    }

    [Theory]
    [InlineData("di_completely_invalid_key")]
    [InlineData(DocIntelWebApplicationFactory.AlphaRevokedApiKey)]
    [InlineData(DocIntelWebApplicationFactory.AlphaExpiredApiKey)]
    public async Task InvalidRevokedOrExpiredApiKeys_Return401ProblemDetails(string apiKey)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);

        var response = await client.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(401, problem.Status);
    }

    [Fact]
    public async Task ReadOnlyApiKey_CanListDocuments_ButReceives403OnWriteAndUsage()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaReadOnlyApiKey);

        var listResp = await client.GetAsync("/api/v1/documents");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        var ingestResp = await client.PostAsJsonAsync("/api/v1/documents", new IngestDocumentRequest(
            "Unauthorized Write",
            "Should be rejected due to missing documents:write scope.",
            "text/plain"));
        Assert.Equal(HttpStatusCode.Forbidden, ingestResp.StatusCode);
        var ingestProblem = await ingestResp.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(ingestProblem);
        Assert.Equal(403, ingestProblem.Status);

        var usageResp = await client.GetAsync("/api/v1/tenants/usage");
        Assert.Equal(HttpStatusCode.Forbidden, usageResp.StatusCode);
    }

    [Fact]
    public async Task MismatchedApiKeyAndTenantHeader_Returns403Forbidden()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", DocIntelWebApplicationFactory.AlphaFullApiKey);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", "tenant-beta");

        var response = await client.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("Tenant header mismatch", problem.Title);
    }

    [Fact]
    public async Task StrictMode_RejectsRequestsWithoutApiKey_With401Unauthorized()
    {
        await using var strictFactory = new StrictApiKeyWebApplicationFactory();
        await strictFactory.InitializeAsync();

        var client = strictFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant-Id", "tenant-alpha");

        var response = await client.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("API key required", problem.Title);
    }
}

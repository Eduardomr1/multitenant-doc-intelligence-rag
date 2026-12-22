using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;

namespace DocIntel.UnitTests;

public sealed class QueryExpansionAndVerificationTests
{
    private readonly DomainQueryExpander _expander = new();

    [Theory]
    [InlineData("k8s pod security", new[] { "kubernetes" })]
    [InlineData("mtls certificates", new[] { "mutual", "tls" })]
    [InlineData("rbac policy", new[] { "role", "based", "access", "control" })]
    [InlineData("pii redaction", new[] { "personally", "identifiable", "information" })]
    [InlineData("sla uptime", new[] { "service", "level", "agreement" })]
    [InlineData("rrf fusion tuning", new[] { "reciprocal", "rank" })]
    [InlineData("jwt rotation", new[] { "json", "web", "token" })]
    [InlineData("sso login", new[] { "single", "sign", "on" })]
    [InlineData("cicd pipeline", new[] { "continuous", "integration", "deployment" })]
    [InlineData("tls handshake", new[] { "transport", "layer", "security" })]
    [InlineData("iam permissions", new[] { "identity", "access", "management" })]
    [InlineData("ha cluster", new[] { "high", "availability" })]
    [InlineData("dr failover", new[] { "disaster", "recovery" })]
    [InlineData("soc2 readiness", new[] { "security", "compliance", "audit" })]
    [InlineData("gdpr erasure", new[] { "data", "privacy", "compliance" })]
    [InlineData("CI/CD workflow", new[] { "cicd", "continuous", "integration", "deployment" })]
    [InlineData("SOC 2 controls", new[] { "soc2", "security", "compliance", "audit" })]
    public void DomainQueryExpander_ExpandsTechnicalAndEnterpriseAcronyms(
        string query,
        string[] expectedAddedTerms)
    {
        IQueryExpander expander = _expander;

        var result = expander.Expand(query);

        Assert.Equal(query, result.OriginalQuery);
        Assert.Equal(expectedAddedTerms, result.AddedTerms);
        Assert.StartsWith(query, result.ExpandedText, StringComparison.Ordinal);

        foreach (string term in expectedAddedTerms)
        {
            Assert.Contains(term, result.ExpandedText, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("kubernetes cluster upgrade", "k8s")]
    [InlineData("role-based access control matrix", "rbac")]
    [InlineData("reciprocal rank fusion constant", "rrf")]
    [InlineData("single sign-on configuration", "sso")]
    [InlineData("high availability architecture", "ha")]
    [InlineData("disaster recovery drill", "dr")]
    [InlineData("mutual tls verification", "mtls")]
    public void DomainQueryExpander_ExpandsReverseShortForms(string query, string expectedShortForm)
    {
        var result = _expander.Expand(query);

        Assert.Equal(query, result.OriginalQuery);
        Assert.Contains(expectedShortForm, result.AddedTerms);
        Assert.Contains(expectedShortForm, result.ExpandedText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DomainQueryExpander_NeverDuplicatesExistingOrOverlappingTerms()
    {
        // Query already contains both acronym and expansion -> untouched
        var alreadyExpanded = _expander.Expand("k8s kubernetes pod security");
        Assert.Equal("k8s kubernetes pod security", alreadyExpanded.ExpandedText);
        Assert.Empty(alreadyExpanded.AddedTerms);

        // Partial overlap with original query ("access" and "control" already present)
        var partialOverlap = _expander.Expand("rbac access control review");
        Assert.Equal(["role", "based"], partialOverlap.AddedTerms);
        Assert.DoesNotContain("access", partialOverlap.AddedTerms);
        Assert.DoesNotContain("control", partialOverlap.AddedTerms);

        // Multiple acronyms with overlapping expansions ("compliance" shared by soc2 & gdpr; "audit" already present)
        var multiAcronym = _expander.Expand("soc2 and gdpr audit");
        Assert.Equal(["security", "compliance", "data", "privacy"], multiAcronym.AddedTerms);
        Assert.Equal(
            multiAcronym.AddedTerms.Count,
            multiAcronym.AddedTerms.Distinct(StringComparer.Ordinal).Count());

        // mtls + tls in the same query must never duplicate "tls"
        var mtlsAndTls = _expander.Expand("mtls with tls 1.3");
        Assert.Equal(["mutual", "transport", "layer", "security"], mtlsAndTls.AddedTerms);
        Assert.DoesNotContain("tls", mtlsAndTls.AddedTerms);
    }

    [Theory]
    [InlineData("How do I upload a quarterly financial report?")]
    [InlineData("employee onboarding checklist")]
    [InlineData("semantic chunking sliding window overlap")]
    [InlineData("")]
    [InlineData("   ")]
    public void DomainQueryExpander_PassesThroughOrdinaryAndBlankQueriesUntouched(string query)
    {
        var first = _expander.Expand(query);
        var second = _expander.Expand(query);

        Assert.Equal(query, first.OriginalQuery);
        Assert.Equal(query, first.ExpandedText);
        Assert.Empty(first.AddedTerms);
        Assert.Equal(first.ExpandedText, second.ExpandedText);
        Assert.Equal(first.AddedTerms, second.AddedTerms);
    }

    [Fact]
    public void CitationVerifier_ExtractiveSynthesizedAnswer_ScoresPerfectGrounding()
    {
        var citations = CreateSampleCitations();
        const string query = "How are tenant isolation and pod security enforced?";

        string answer = HybridSearchEngine.SynthesizeAnswer(query, citations);
        var report = CitationVerifier.Verify(answer, citations);

        Assert.True(report.GroundingScore >= 0.8, $"Expected GroundingScore >= 0.8, got {report.GroundingScore:F4}.");
        Assert.Equal(1.0, report.GroundingScore);
        Assert.Equal(2, report.TotalSentences);
        Assert.Equal(2, report.VerifiedSentences);
        Assert.Empty(report.UnverifiedSentences);
    }

    [Fact]
    public void CitationVerifier_ParaphrasedCitationBackedAnswer_ScoresHighGrounding()
    {
        var citations = CreateSampleCitations();
        const string answer =
            "EF Core global query filters enforce strict tenant isolation for database queries [1]. " +
            "Restricted Kubernetes pod security profiles require non-root containers and read-only root filesystems (Kubernetes Pod Security Standards, p.4) [2].";

        var report = CitationVerifier.Verify(answer, citations);

        Assert.True(report.GroundingScore >= 0.8, $"Expected GroundingScore >= 0.8, got {report.GroundingScore:F4}.");
        Assert.Equal(1.0, report.GroundingScore);
        Assert.Equal(2, report.TotalSentences);
        Assert.Equal(2, report.VerifiedSentences);
        Assert.Empty(report.UnverifiedSentences);
    }

    [Fact]
    public void CitationVerifier_UngroundedAndHallucinatedSentences_ScoreLowGrounding()
    {
        var citations = CreateSampleCitations();
        const string hallucinatedAnswer =
            "Kubernetes clusters automatically mine cryptocurrency on idle solar satellites every weekend [1]. " +
            "The finance department reimburses private submarine excursions and lunar hotel stays [2].";

        var report = CitationVerifier.Verify(hallucinatedAnswer, citations);

        Assert.True(report.GroundingScore <= 0.4, $"Expected GroundingScore <= 0.4, got {report.GroundingScore:F4}.");
        Assert.Equal(0.0, report.GroundingScore);
        Assert.Equal(2, report.TotalSentences);
        Assert.Equal(0, report.VerifiedSentences);
        Assert.Equal(2, report.UnverifiedSentences.Count);
    }

    [Fact]
    public void CitationVerifier_MixedGroundedAndHallucinatedAnswer_RoundsScoreToFourDecimals()
    {
        var citations = CreateSampleCitations();
        const string mixedAnswer =
            "EF Core Global Query Filters enforce strict tenant isolation across every database query [1]. " +
            "Annual company retreats take place aboard nuclear icebreakers in Antarctica. " +
            "All customer invoices are printed on titanium plates and delivered by glider.";

        var report = CitationVerifier.Verify(mixedAnswer, citations);

        Assert.Equal(3, report.TotalSentences);
        Assert.Equal(1, report.VerifiedSentences);
        Assert.Equal(0.3333, report.GroundingScore);
        Assert.True(report.GroundingScore <= 0.4);
        Assert.Equal(2, report.UnverifiedSentences.Count);
        Assert.Contains(report.UnverifiedSentences, s => s.Contains("icebreakers", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(report.UnverifiedSentences, s => s.Contains("titanium plates", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CitationVerifier_EmptyCorpusFallbackMessage_ScoresOne_WhileHallucinationScoresZero()
    {
        var emptyCitations = Array.Empty<CitationDto>();

        // Canonical extractive fallback with '?' inside the quoted query
        string canonicalFallback = HybridSearchEngine.SynthesizeAnswer("How does quantum sync work?", emptyCitations);
        var fallbackReport = CitationVerifier.Verify(canonicalFallback, emptyCitations);

        Assert.Equal(1.0, fallbackReport.GroundingScore);
        Assert.Equal(0, fallbackReport.TotalSentences);
        Assert.Equal(0, fallbackReport.VerifiedSentences);
        Assert.Empty(fallbackReport.UnverifiedSentences);

        // Alternate natural-language no-evidence refusal
        var naturalRefusalReport = CitationVerifier.Verify(
            "No supporting evidence was found in the indexed documents.",
            emptyCitations);
        Assert.Equal(1.0, naturalRefusalReport.GroundingScore);
        Assert.Empty(naturalRefusalReport.UnverifiedSentences);

        // Unsupported factual claim with zero citations must NOT score 1.0
        var ungroundedWithoutCitations = CitationVerifier.Verify(
            "The platform stores backups on quantum servers located on Mars.",
            emptyCitations);
        Assert.Equal(0.0, ungroundedWithoutCitations.GroundingScore);
        Assert.Equal(1, ungroundedWithoutCitations.TotalSentences);
        Assert.Equal(0, ungroundedWithoutCitations.VerifiedSentences);
        Assert.Single(ungroundedWithoutCitations.UnverifiedSentences);
    }

    private static IReadOnlyList<CitationDto> CreateSampleCitations() =>
    [
        new CitationDto(
            DocumentId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Title: "Multi-Tenant Architecture Guide",
            PageNumber: 3,
            ChunkIndex: 0,
            Snippet: "EF Core Global Query Filters enforce strict tenant isolation across every database query.",
            Score: 0.0328,
            VectorScore: 0.9120,
            Bm25Score: 4.2500),
        new CitationDto(
            DocumentId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Title: "Kubernetes Pod Security Standards",
            PageNumber: 4,
            ChunkIndex: 1,
            Snippet: "Restricted Kubernetes pod security profiles mandate non-root container UIDs and read-only root filesystems.",
            Score: 0.0312,
            VectorScore: 0.8740,
            Bm25Score: 3.8100)
    ];
}

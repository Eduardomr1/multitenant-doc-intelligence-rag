using DocIntel.Application.Parsers;
using DocIntel.Application.Rag;

namespace DocIntel.UnitTests;

public sealed class DocumentParsersTests
{
    private readonly CompositeDocumentParser _compositeParser = new();

    [Fact]
    public void MarkdownParser_ExtractsHeadingsPreservesBreadcrumbsAndPageMarkers()
    {
        var markdown = """
            [Page 1]
            # Security Policy
            All **services** must enforce `tenant_api_key` validation.

            ## Encryption
            Data at rest uses AES-256.

            ```bash
            # Not a markdown heading inside code fence
            echo "ok"
            ```

            ### Key Rotation
            Rotate keys every 90 days.
            """ + "\n\f\n" + """
            [Page 2]
            ## Access Control
            Use [RBAC](https://internal.example/rbac) for tenant isolation.
            """;

        var parsed = _compositeParser.Parse(markdown, "text/markdown");

        Assert.Equal("text/markdown", parsed.DetectedContentType);
        Assert.Equal(
            ["Security Policy", "Encryption", "Key Rotation", "Access Control"],
            parsed.DetectedSections);

        Assert.Contains("Section: Security Policy", parsed.NormalizedText);
        Assert.Contains("Section: Security Policy > Encryption", parsed.NormalizedText);
        Assert.Contains("Section: Security Policy > Encryption > Key Rotation", parsed.NormalizedText);
        Assert.Contains("Section: Security Policy > Access Control", parsed.NormalizedText);
        Assert.DoesNotContain("Key Rotation > Access Control", parsed.NormalizedText);
        Assert.Contains("tenant_api_key", parsed.NormalizedText);
        Assert.Contains("Use RBAC for tenant isolation.", parsed.NormalizedText);
        Assert.Contains("[Page 1]", parsed.NormalizedText);
        Assert.Contains("[Page 2]", parsed.NormalizedText);
        Assert.Contains("\f", parsed.NormalizedText);

        var chunker = new SemanticChunker();
        var chunks = chunker.Chunk(parsed.NormalizedText, parsed.DetectedContentType, maxTokensPerChunk: 20, overlapTokens: 4);
        Assert.Contains(chunks, c => c.PageNumber == 1);
        Assert.Contains(chunks, c => c.PageNumber == 2);
    }

    [Fact]
    public void CsvParser_HandlesRfc4180QuotedFieldsEscapedQuotesAndEmbeddedNewlines()
    {
        var csv = "Employee,Department,Notes\r\n"
            + "\"Maytorena, Eduardo\",Engineering,\"Uses \"\"AES-256\"\" encryption, verified\"\r\n"
            + "\"Lopez, Ana\",Security,\"Zero-trust\r\nTier 1\"\r\n";

        var parsed = _compositeParser.Parse(csv, "text/csv");

        Assert.Equal("text/csv", parsed.DetectedContentType);
        Assert.Equal(["Employee", "Department", "Notes"], parsed.DetectedSections);

        var lines = parsed.NormalizedText.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal(
            "Employee: Maytorena, Eduardo | Department: Engineering | Notes: Uses \"AES-256\" encryption, verified",
            lines[0]);
        Assert.Equal(
            "Employee: Lopez, Ana | Department: Security | Notes: Zero-trust Tier 1",
            lines[1]);
    }

    [Fact]
    public void CsvParser_ParsesTsvWithTabDelimiterAndAliasContentType()
    {
        var tsv = "Service\tRegion\tLatencyMs\n"
            + "rag-api\tus-east\t42\n"
            + "embedder\teu-west\t18\n";

        var parsedFromTsvAlias = _compositeParser.Parse(tsv, "text/tsv");
        var parsedFromCanonical = _compositeParser.Parse(tsv, "text/tab-separated-values; charset=utf-8");

        Assert.Equal("text/tab-separated-values", parsedFromTsvAlias.DetectedContentType);
        Assert.Equal(["Service", "Region", "LatencyMs"], parsedFromTsvAlias.DetectedSections);
        Assert.Contains("Service: rag-api | Region: us-east | LatencyMs: 42", parsedFromTsvAlias.NormalizedText);
        Assert.Contains("Service: embedder | Region: eu-west | LatencyMs: 18", parsedFromTsvAlias.NormalizedText);
        Assert.Equal(parsedFromTsvAlias.NormalizedText, parsedFromCanonical.NormalizedText);
    }

    [Fact]
    public void CsvParser_HandlesHeaderlessNumericRowsWithoutDroppingFirstRow()
    {
        var headerlessCsv = "101,99.5,2026-01-01\n102,88.0,2026-01-02";

        var parsed = _compositeParser.Parse(headerlessCsv, "text/csv");

        Assert.Equal("text/csv", parsed.DetectedContentType);
        Assert.Empty(parsed.DetectedSections);
        var lines = parsed.NormalizedText.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("Column 1: 101 | Column 2: 99.5 | Column 3: 2026-01-01", lines[0]);
        Assert.Equal("Column 1: 102 | Column 2: 88.0 | Column 3: 2026-01-02", lines[1]);
    }

    [Fact]
    public void JsonParser_FlattensStructureAndExtractsTopLevelSections()
    {
        var json = """
            {
              "service": "billing-api",
              "sla": {
                "availability": "99.99%",
                "regions": ["us-east", "eu-west"]
              },
              "security": {
                "encryption": "AES-256"
              }
            }
            """;

        var parsed = _compositeParser.Parse(json, "application/json");

        Assert.Equal("application/json", parsed.DetectedContentType);
        Assert.Equal(["service", "sla", "security"], parsed.DetectedSections);
        Assert.Contains("service: billing-api", parsed.NormalizedText);
        Assert.Contains("sla.availability: 99.99%", parsed.NormalizedText);
        Assert.Contains("sla.regions[0]: us-east", parsed.NormalizedText);
        Assert.Contains("security.encryption: AES-256", parsed.NormalizedText);
    }

    [Fact]
    public void JsonParser_HandlesMalformedJsonGracefully()
    {
        var malformed = "{ invalid json payload";

        var parsed = _compositeParser.Parse(malformed, "application/json");

        Assert.Equal("application/json", parsed.DetectedContentType);
        Assert.Empty(parsed.DetectedSections);
        Assert.Equal(malformed, parsed.NormalizedText);
    }

    [Fact]
    public void PlainTextParser_FallbackPreservesPageMarkersAndNormalizesLineEndings()
    {
        var raw = "[Page 1]\r\nFirst paragraph.\r\n\r\n\r\n\f\r\nSecond page text.   ";

        var parsed = _compositeParser.Parse(raw, "application/octet-stream");

        Assert.Equal("text/plain", parsed.DetectedContentType);
        Assert.Empty(parsed.DetectedSections);
        Assert.DoesNotContain("\r", parsed.NormalizedText);
        Assert.Contains("[Page 1]", parsed.NormalizedText);
        Assert.Contains("\f", parsed.NormalizedText);
        Assert.Contains("Second page text.", parsed.NormalizedText);
    }

    [Theory]
    [InlineData("README.md", null, "text/markdown")]
    [InlineData("docs/architecture.MARKDOWN", "application/octet-stream", "text/markdown")]
    [InlineData("exports/customers.csv", "text/plain", "text/csv")]
    [InlineData("metrics.tsv", null, "text/tab-separated-values")]
    [InlineData("manifest.json", "text/plain", "application/json")]
    [InlineData("notes.txt", null, "text/plain")]
    [InlineData("archive.bin", null, "text/plain")]
    [InlineData(null, "text/tsv", "text/tab-separated-values")]
    [InlineData(null, "application/json; charset=utf-8", "application/json")]
    [InlineData("no_extension", "text/markdown", "text/markdown")]
    [InlineData(null, "application/octet-stream", "text/plain")]
    [InlineData(null, null, "text/plain")]
    public void CompositeParser_ResolvesContentTypeFromExtensionAndFallback(
        string? fileName,
        string? fallbackContentType,
        string expectedContentType)
    {
        var resolved = _compositeParser.ResolveContentType(fileName, fallbackContentType);

        Assert.Equal(expectedContentType, resolved);
    }

    [Theory]
    [InlineData("text/markdown", true)]
    [InlineData("text/csv", true)]
    [InlineData("text/tab-separated-values", true)]
    [InlineData("text/tsv", true)]
    [InlineData("application/json", true)]
    [InlineData("text/plain", true)]
    [InlineData("image/png", false)]
    [InlineData("", false)]
    public void CompositeParser_CanParseMatchesSupportedContentTypes(string contentType, bool expected)
    {
        Assert.Equal(expected, _compositeParser.CanParse(contentType));
    }
}

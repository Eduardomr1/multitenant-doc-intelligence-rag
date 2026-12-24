using DocIntel.Application.Rag;

namespace DocIntel.UnitTests;

public sealed class TemplateRendererTests
{
    [Fact]
    public void ExtractVariables_PreservesOrderAndDeduplicatesCaseInsensitively()
    {
        var vars = TemplateRenderer.ExtractVariables(
            "Compare {{ service }} SLA against {{Region}} policy for {{ SERVICE }}.");

        Assert.Equal(["service", "Region"], vars);
    }

    [Fact]
    public void Render_SubstitutesVariablesCleanly()
    {
        string rendered = TemplateRenderer.Render(
            "Summarize {{topic}} controls for {{ environment }} clusters.",
            new Dictionary<string, string>
            {
                ["topic"] = "mTLS",
                ["ENVIRONMENT"] = "production"
            });

        Assert.Equal("Summarize mTLS controls for production clusters.", rendered);
    }

    [Fact]
    public void Render_ThrowsArgumentException_WhenRequiredVariablesAreMissing()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            TemplateRenderer.Render(
                "Explain {{topic}} failover in {{region}}.",
                new Dictionary<string, string> { ["topic"] = "database" }));

        Assert.Contains("region", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}

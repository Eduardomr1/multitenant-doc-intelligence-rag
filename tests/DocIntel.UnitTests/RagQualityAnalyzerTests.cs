using DocIntel.Application.Rag;

namespace DocIntel.UnitTests;

public sealed class RagQualityAnalyzerTests
{
    [Fact]
    public void Analyze_EmptyData_ReturnsZeroedSummaryAndEmptyCollections()
    {
        var result = RagQualityAnalyzer.Analyze(
            "tenant-alpha",
            Array.Empty<QueryQualitySample>(),
            Array.Empty<FeedbackSample>(),
            new Dictionary<Guid, string>(),
            new Dictionary<Guid, string>());

        Assert.Equal("tenant-alpha", result.TenantSlug);
        Assert.Equal(0, result.TotalQueries);
        Assert.Equal(0, result.TotalFeedback);
        Assert.Equal(0.0, result.SatisfactionRatePercent);
        Assert.Equal(0.0, result.AverageGroundingScore);
        Assert.Equal(0.0, result.AverageTopRrfScore);
        Assert.Empty(result.TemplateMetrics);
        Assert.Empty(result.DocumentMetrics);
        Assert.Empty(result.KnowledgeGaps);
    }

    [Fact]
    public void Analyze_ComputesTemplateAndDocumentHelpfulnessAndDetectsKnowledgeGaps()
    {
        var now = new DateTimeOffset(2026, 12, 25, 18, 0, 0, TimeSpan.Zero);
        var tplSla = Guid.NewGuid();
        var docPolicy = Guid.NewGuid();
        var docRunbook = Guid.NewGuid();

        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();
        var q3 = Guid.NewGuid();
        var q4 = Guid.NewGuid();

        var queries = new List<QueryQualitySample>
        {
            // Helpful template query citing docPolicy
            new(q1, "What is the uptime SLA?", 2, tplSla, 1.0, 0.032, [docPolicy], now.AddHours(-4)),
            // Unhelpful template query citing docPolicy + docRunbook
            new(q2, "What is the uptime SLA?", 2, tplSla, 0.8, 0.028, [docPolicy, docRunbook], now.AddHours(-3)),
            // Low RRF / zero-result knowledge gap
            new(q3, "Quantum encryption rotation procedure", 0, null, 0.0, 0.0, Array.Empty<Guid>(), now.AddHours(-2)),
            // Repeated negative feedback knowledge gap
            new(q4, "Legacy billing export format", 1, null, 0.45, 0.015, [docRunbook], now.AddHours(-1))
        };

        var feedback = new List<FeedbackSample>
        {
            new(q1, 1, now.AddHours(-4)),
            new(q2, -1, now.AddHours(-3)),
            new(q4, -1, now.AddHours(-1)),
            new(q4, -1, now.AddMinutes(-30))
        };

        var templates = new Dictionary<Guid, string> { [tplSla] = "sla-check" };
        var docs = new Dictionary<Guid, string>
        {
            [docPolicy] = "SLA Policy",
            [docRunbook] = "Incident Runbook"
        };

        var report = RagQualityAnalyzer.Analyze("tenant-alpha", queries, feedback, templates, docs, now.AddDays(-1), now);

        Assert.Equal(4, report.TotalQueries);
        Assert.Equal(4, report.TotalFeedback);
        Assert.Equal(1, report.PositiveFeedback);
        Assert.Equal(3, report.NegativeFeedback);
        Assert.Equal(25.0, report.SatisfactionRatePercent);
        Assert.Equal(0.5625, report.AverageGroundingScore);
        Assert.Equal(0.0188, report.AverageTopRrfScore);

        var tplMetric = Assert.Single(report.TemplateMetrics);
        Assert.Equal(tplSla, tplMetric.TemplateId);
        Assert.Equal("sla-check", tplMetric.TemplateName);
        Assert.Equal(2, tplMetric.ExecutionCount);
        Assert.Equal(1, tplMetric.PositiveFeedback);
        Assert.Equal(1, tplMetric.NegativeFeedback);
        Assert.Equal(50.0, tplMetric.SatisfactionRatePercent);
        Assert.Equal(0.9, tplMetric.AverageGroundingScore);

        Assert.Equal(2, report.DocumentMetrics.Count);
        var policyMetric = report.DocumentMetrics.Single(d => d.DocumentId == docPolicy);
        Assert.Equal(2, policyMetric.CitationCount);
        Assert.Equal(1, policyMetric.PositiveFeedback);
        Assert.Equal(1, policyMetric.NegativeFeedback);
        Assert.Equal(50.0, policyMetric.SatisfactionRatePercent);

        var runbookMetric = report.DocumentMetrics.Single(d => d.DocumentId == docRunbook);
        Assert.Equal(2, runbookMetric.CitationCount);
        Assert.Equal(0, runbookMetric.PositiveFeedback);
        Assert.Equal(3, runbookMetric.NegativeFeedback);
        Assert.Equal(0.0, runbookMetric.SatisfactionRatePercent);

        // Both q3 (zero results / low RRF) and q4 (repeated negative feedback + low grounding) should be flagged as Knowledge Gaps
        Assert.Equal(2, report.KnowledgeGaps.Count);
        Assert.Contains(report.KnowledgeGaps, g => g.QueryText == "Quantum encryption rotation procedure");
        Assert.Contains(report.KnowledgeGaps, g => g.QueryText == "Legacy billing export format" && g.NegativeFeedbackCount == 2);
    }
}

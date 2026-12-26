namespace DocIntel.Application.Contracts;

public sealed record TemplateQualityMetricDto(
    Guid TemplateId,
    string TemplateName,
    int ExecutionCount,
    int PositiveFeedback,
    int NegativeFeedback,
    double SatisfactionRatePercent,
    double AverageGroundingScore);

public sealed record DocumentQualityMetricDto(
    Guid DocumentId,
    string Title,
    int CitationCount,
    int PositiveFeedback,
    int NegativeFeedback,
    double SatisfactionRatePercent);

public sealed record KnowledgeGapDto(
    string QueryText,
    int OccurrenceCount,
    int NegativeFeedbackCount,
    double AverageTopRrfScore,
    double AverageGroundingScore,
    string Reason,
    DateTimeOffset LastAskedAt);

public sealed record RagQualityAnalyticsDto(
    string TenantSlug,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int TotalQueries,
    int TotalFeedback,
    int PositiveFeedback,
    int NegativeFeedback,
    double SatisfactionRatePercent,
    double AverageGroundingScore,
    double AverageTopRrfScore,
    IReadOnlyList<TemplateQualityMetricDto> TemplateMetrics,
    IReadOnlyList<DocumentQualityMetricDto> DocumentMetrics,
    IReadOnlyList<KnowledgeGapDto> KnowledgeGaps);

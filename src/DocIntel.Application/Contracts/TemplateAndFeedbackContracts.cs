namespace DocIntel.Application.Contracts;

public sealed record CreatePromptTemplateRequest(
    string Name,
    string TemplateText,
    string? Description = null,
    int DefaultTopK = 5,
    IReadOnlyList<string>? DefaultTags = null);

public sealed record PromptTemplateDto(
    Guid Id,
    string Name,
    string? Description,
    string TemplateText,
    IReadOnlyList<string> Variables,
    int DefaultTopK,
    IReadOnlyList<string>? DefaultTags,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ExecutePromptTemplateRequest(
    IReadOnlyDictionary<string, string>? Variables = null,
    int? TopKOverride = null);

public sealed record SubmitQueryFeedbackRequest(
    Guid QueryLogId,
    short Rating,
    string? Comment = null);

public sealed record QueryFeedbackDto(
    Guid Id,
    Guid QueryLogId,
    short Rating,
    string? Comment,
    DateTimeOffset CreatedAt);

public sealed record TenantFeedbackSummaryDto(
    string TenantSlug,
    int TotalFeedback,
    int PositiveCount,
    int NegativeCount,
    double SatisfactionRatePercent);

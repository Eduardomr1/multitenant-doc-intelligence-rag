using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

public interface IPromptTemplateService
{
    Task<IReadOnlyList<PromptTemplateDto>> ListTemplatesAsync(CancellationToken ct = default);
    Task<PromptTemplateDto> CreateTemplateAsync(CreatePromptTemplateRequest request, CancellationToken ct = default);
    Task<bool> DeleteTemplateAsync(Guid templateId, CancellationToken ct = default);
    Task<QueryResponse?> ExecuteTemplateAsync(Guid templateId, ExecutePromptTemplateRequest request, CancellationToken ct = default);
}

public interface IQueryFeedbackService
{
    Task<QueryFeedbackDto?> SubmitFeedbackAsync(SubmitQueryFeedbackRequest request, CancellationToken ct = default);
    Task<TenantFeedbackSummaryDto> GetFeedbackSummaryAsync(CancellationToken ct = default);
    Task<RagQualityAnalyticsDto> GetRagQualityAnalyticsAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken ct = default);
}

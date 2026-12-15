namespace DocIntel.Application.Contracts;

public sealed record CreateSessionRequest(string? Title = null);

public sealed record SendSessionMessageRequest(string Message, int TopK = 5);

public sealed record ChatMessageDto(
    Guid Id,
    string Role,
    string Content,
    IReadOnlyList<CitationDto> Citations,
    int TokensConsumed,
    DateTimeOffset CreatedAt);

public sealed record ChatSessionSummaryDto(
    Guid Id,
    string Title,
    int MessageCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ChatSessionDetailDto(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ChatMessageDto> Messages);

public sealed record DailyAnalyticsPointDto(
    string Date,
    int QueryCount,
    long TokensConsumed,
    double AvgLatencyMs);

public sealed record TopCitedDocumentDto(
    Guid DocumentId,
    string Title,
    int QueryHits);

public sealed record TenantAnalyticsDto(
    string TenantSlug,
    double P50LatencyMs,
    double P95LatencyMs,
    double CacheHitRatePercent,
    IReadOnlyList<DailyAnalyticsPointDto> DailySeries,
    IReadOnlyList<TopCitedDocumentDto> TopDocuments);

public sealed record CreateTenantAdminRequest(
    string Slug,
    string Name,
    long MonthlyTokenQuota);

public sealed record UpdateTenantQuotaRequest(
    long MonthlyTokenQuota,
    bool ResetCurrentUsage = false);

public sealed record TenantAdminDto(
    Guid Id,
    string Slug,
    string Name,
    long MonthlyTokenQuota,
    long MonthlyTokensUsed,
    DateTimeOffset QuotaResetAt,
    string? InitialApiKey = null);

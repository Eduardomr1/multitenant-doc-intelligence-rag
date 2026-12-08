namespace DocIntel.Application.Contracts;

public sealed record IngestDocumentRequest(
    string Title,
    string Content,
    string ContentType = "text/plain",
    string? MetadataJson = null);

public sealed record DocumentSummaryDto(
    Guid Id,
    string Title,
    string ContentType,
    int TokenCount,
    int ChunkCount,
    DateTimeOffset CreatedAt);

public sealed record QueryRequest(
    string Query,
    int TopK = 5);

public sealed record CitationDto(
    Guid DocumentId,
    string Title,
    int PageNumber,
    int ChunkIndex,
    string Snippet,
    double Score,
    double VectorScore,
    double Bm25Score);

public sealed record QueryResponse(
    string Answer,
    IReadOnlyList<CitationDto> Citations,
    int TokensConsumed,
    double LatencyMs,
    string EmbeddingProvider);

public sealed record TenantUsageDto(
    string TenantSlug,
    string TenantName,
    long MonthlyTokenQuota,
    long MonthlyTokensUsed,
    long RemainingTokens,
    double UtilizationPercent,
    DateTimeOffset QuotaResetAt,
    int DocumentCount,
    int TotalQueries,
    double AvgQueryLatencyMs);

public sealed record WhoAmIDto(
    string TenantSlug,
    string AuthMode,
    string? ApiKeyPrefix,
    IReadOnlyList<string> Scopes);

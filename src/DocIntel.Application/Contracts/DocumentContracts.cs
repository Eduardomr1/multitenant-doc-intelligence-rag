namespace DocIntel.Application.Contracts;

public sealed record IngestDocumentRequest(
    string Title,
    string Content,
    string ContentType = "text/plain",
    string? MetadataJson = null,
    IReadOnlyList<string>? Tags = null,
    string? Category = null,
    string? SourceUri = null,
    bool RedactPii = false);

public sealed record DocumentSummaryDto(
    Guid Id,
    string Title,
    string ContentType,
    int TokenCount,
    int ChunkCount,
    DateTimeOffset CreatedAt,
    string Status = "Indexed",
    DateTimeOffset? ProcessedAt = null,
    IReadOnlyList<string>? Tags = null,
    string? Category = null,
    int Version = 1,
    int PiiRedactedCount = 0);

public sealed record IngestDocumentResult(
    DocumentSummaryDto Document,
    bool IsIdempotentReplay,
    bool IsAsyncQueued);

public sealed record DocumentStatusDto(
    Guid Id,
    string Title,
    string Status,
    int ChunkCount,
    int TokenCount,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ProcessedAt);

public sealed record QueryRequest(
    string Query,
    int TopK = 5,
    double VectorWeight = 1.0,
    double Bm25Weight = 1.0,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<Guid>? DocumentIds = null,
    bool UseReranker = true,
    Guid? PromptTemplateId = null);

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
    string EmbeddingProvider,
    double GroundingScore = 1.0,
    IReadOnlyList<string>? ExpandedTerms = null,
    Guid? QueryLogId = null);

public sealed record StreamingQueryPlan(
    IReadOnlyList<CitationDto> Citations,
    IAsyncEnumerable<string> AnswerTokens,
    string EmbeddingProvider,
    string SynthesizerProvider,
    Func<string, CancellationToken, Task<(int TokensConsumed, double LatencyMs)>> CompleteAsync);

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

namespace DocIntel.Application.Contracts;

public sealed record CreateApiKeyRequest(
    string Label,
    IReadOnlyList<string> Scopes,
    int? ExpiresInDays = null);

public sealed record ApiKeySummaryDto(
    Guid Id,
    string KeyPrefix,
    string Label,
    IReadOnlyList<string> Scopes,
    bool IsActive,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset CreatedAt);

public sealed record CreatedApiKeyDto(
    ApiKeySummaryDto Key,
    string RawApiKey);

public sealed record CreateWebhookRequest(
    string Url,
    IReadOnlyList<string> Events);

public sealed record WebhookSummaryDto(
    Guid Id,
    string Url,
    IReadOnlyList<string> Events,
    bool IsActive,
    int FailureCount,
    DateTimeOffset? LastTriggeredAt,
    DateTimeOffset CreatedAt);

public sealed record CreatedWebhookDto(
    WebhookSummaryDto Webhook,
    string SigningSecret);

public sealed record DocumentVersionDto(
    Guid Id,
    int VersionNumber,
    string ContentHash,
    int TokenCount,
    int ChunkCount,
    string? ChangeSummary,
    DateTimeOffset CreatedAt);

public sealed record UpdateDocumentRequest(
    string Title,
    string Content,
    string ContentType = "text/plain",
    string? ChangeSummary = null,
    bool RedactPii = false);

public sealed record PiiCategoryCountDto(
    string Category,
    int Count);

public sealed record PiiScanRequest(
    string Text);

public sealed record PiiScanResponse(
    bool HadRedactions,
    int TotalRedactions,
    IReadOnlyList<PiiCategoryCountDto> Findings,
    string RedactedPreview);

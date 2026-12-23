using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

public interface IRagService
{
    Task<IngestDocumentResult> IngestDocumentAsync(
        IngestDocumentRequest request,
        string? idempotencyKey = null,
        bool asyncMode = false,
        CancellationToken cancellationToken = default);

    Task<DocumentStatusDto?> GetDocumentStatusAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<DocumentSummaryDto?> UpdateDocumentAsync(Guid documentId, UpdateDocumentRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DocumentVersionDto>?> GetDocumentVersionsAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DocumentChunkDetailDto>?> GetDocumentChunksAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<BatchIngestResponse> BatchIngestAsync(BatchIngestRequest request, CancellationToken cancellationToken = default);
    Task ProcessQueuedDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(
        string? tag = null,
        string? contentType = null,
        string? search = null,
        CancellationToken cancellationToken = default);
    Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<QueryResponse> QueryAsync(QueryRequest request, CancellationToken cancellationToken = default);
    Task<StreamingQueryPlan> PrepareStreamingQueryAsync(QueryRequest request, CancellationToken cancellationToken = default);
    Task<TenantUsageDto> GetTenantUsageAsync(CancellationToken cancellationToken = default);
    Task<TenantAnalyticsDto> GetTenantAnalyticsAsync(CancellationToken cancellationToken = default);
}

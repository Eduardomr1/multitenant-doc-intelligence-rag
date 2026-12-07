using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

public interface IRagService
{
    Task<DocumentSummaryDto> IngestDocumentAsync(IngestDocumentRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(CancellationToken cancellationToken = default);
    Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<QueryResponse> QueryAsync(QueryRequest request, CancellationToken cancellationToken = default);
    Task<TenantUsageDto> GetTenantUsageAsync(CancellationToken cancellationToken = default);
}

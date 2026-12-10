using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

public interface IAuditLogger
{
    Task RecordAsync(
        string action,
        string outcome,
        string? resourceId = null,
        object? details = null,
        CancellationToken cancellationToken = default);

    Task<PagedAuditResponse> QueryAsync(
        int page = 1,
        int pageSize = 20,
        string? actionFilter = null,
        CancellationToken cancellationToken = default);
}

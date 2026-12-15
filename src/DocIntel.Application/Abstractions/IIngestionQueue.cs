namespace DocIntel.Application.Abstractions;

public sealed record IngestionJob(
    Guid TenantId,
    string TenantSlug,
    Guid DocumentId,
    string AuthMode,
    string? ApiKeyPrefix);

public interface IIngestionQueue
{
    int PendingCount { get; }
    ValueTask EnqueueAsync(IngestionJob job, CancellationToken cancellationToken = default);
    IAsyncEnumerable<IngestionJob> DequeueAllAsync(CancellationToken cancellationToken = default);
}

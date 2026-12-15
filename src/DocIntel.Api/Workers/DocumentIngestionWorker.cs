using DocIntel.Application.Abstractions;
using DocIntel.Domain.Security;
using DocIntel.Infrastructure.MultiTenancy;

namespace DocIntel.Api.Workers;

public sealed class DocumentIngestionWorker : BackgroundService
{
    private readonly IIngestionQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DocumentIngestionWorker> _logger;

    public DocumentIngestionWorker(
        IIngestionQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<DocumentIngestionWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _queue.DequeueAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var tenantContext = scope.ServiceProvider.GetRequiredService<MutableTenantContext>();
                tenantContext.SetTenant(
                    job.TenantId,
                    job.TenantSlug,
                    job.AuthMode,
                    TenantScopes.All,
                    job.ApiKeyPrefix);

                var ragService = scope.ServiceProvider.GetRequiredService<IRagService>();
                await ragService.ProcessQueuedDocumentAsync(job.DocumentId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unhandled error processing queued document {DocumentId} for tenant {TenantSlug}",
                    job.DocumentId,
                    job.TenantSlug);
            }
        }
    }
}

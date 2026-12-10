using System.Text.Json;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class AuditLogger : IAuditLogger
{
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;

    public AuditLogger(DocIntelDbContext db, ITenantContext tenantContext)
    {
        _db = db;
        _tenantContext = tenantContext;
    }

    public async Task RecordAsync(
        string action,
        string outcome,
        string? resourceId = null,
        object? details = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved)
        {
            return;
        }

        var entry = new AuditEvent
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            Action = action,
            Actor = BuildActor(_tenantContext),
            ResourceId = resourceId,
            Outcome = outcome,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details),
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.AuditEvents.Add(entry);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<PagedAuditResponse> QueryAsync(
        int page = 1,
        int pageSize = 20,
        string? actionFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }

        int safePage = Math.Max(1, page);
        int safePageSize = Math.Clamp(pageSize, 1, 100);

        IQueryable<AuditEvent> query = _db.AuditEvents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(actionFilter))
        {
            string normalized = actionFilter.Trim().ToLowerInvariant();
            query = query.Where(e => e.Action == normalized);
        }

        var allItems = await query
            .Select(e => new AuditEventDto(
                e.Id,
                e.Action,
                e.Actor,
                e.ResourceId,
                e.Outcome,
                e.DetailsJson,
                e.CreatedAt))
            .ToListAsync(cancellationToken);

        var ordered = allItems
            .OrderByDescending(e => e.CreatedAt)
            .ToList();

        var pageItems = ordered
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToList();

        return new PagedAuditResponse(safePage, safePageSize, ordered.Count, pageItems);
    }

    private static string BuildActor(ITenantContext ctx) =>
        string.Equals(ctx.AuthMode, "api-key", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(ctx.ApiKeyPrefix)
            ? $"api-key:{ctx.ApiKeyPrefix}"
            : $"{ctx.AuthMode}:{ctx.TenantSlug}";
}

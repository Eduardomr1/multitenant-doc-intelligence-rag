using Dapper;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class QueryFeedbackService : IQueryFeedbackService
{
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IAuditLogger _auditLogger;

    public QueryFeedbackService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        IAuditLogger auditLogger)
    {
        _db = db;
        _tenantContext = tenantContext;
        _auditLogger = auditLogger;
    }

    public async Task<QueryFeedbackDto?> SubmitFeedbackAsync(
        SubmitQueryFeedbackRequest request,
        CancellationToken ct = default)
    {
        EnsureTenantResolved();

        if (request.Rating is not (-1 or 1))
        {
            throw new ArgumentException("Rating must be either 1 (helpful) or -1 (unhelpful).", nameof(request));
        }

        // Global Query Filter ensures QueryLog belongs to the active tenant.
        bool logExists = await _db.QueryLogs
            .AsNoTracking()
            .AnyAsync(q => q.Id == request.QueryLogId, ct);
        if (!logExists)
        {
            return null;
        }

        var entity = new QueryFeedback
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            QueryLogId = request.QueryLogId,
            Rating = request.Rating,
            Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim(),
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.QueryFeedback.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "query.feedback_submitted",
            "Success",
            entity.QueryLogId.ToString(),
            new { entity.Rating },
            ct);

        return new QueryFeedbackDto(
            entity.Id,
            entity.QueryLogId,
            entity.Rating,
            entity.Comment,
            entity.CreatedAt);
    }

    public async Task<TenantFeedbackSummaryDto> GetFeedbackSummaryAsync(CancellationToken ct = default)
    {
        EnsureTenantResolved();

        if (_db.Database.IsSqlServer())
        {
            var conn = _db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
            {
                await conn.OpenAsync(ct);
            }

            const string sql = """
                SELECT TenantSlug, TotalFeedback, PositiveCount, NegativeCount, SatisfactionRatePercent
                FROM dbo.vw_TenantFeedbackSummary
                WHERE TenantId = @TenantId;
                """;

            var row = await conn.QuerySingleOrDefaultAsync<FeedbackSqlRow>(sql, new { _tenantContext.TenantId });
            if (row is not null)
            {
                return new TenantFeedbackSummaryDto(
                    row.TenantSlug,
                    row.TotalFeedback,
                    row.PositiveCount,
                    row.NegativeCount,
                    Math.Round(row.SatisfactionRatePercent, 2));
            }
        }

        var ratings = await _db.QueryFeedback
            .AsNoTracking()
            .Select(f => f.Rating)
            .ToListAsync(ct);

        int total = ratings.Count;
        int positive = ratings.Count(r => r == 1);
        int negative = ratings.Count(r => r == -1);
        double rate = total > 0 ? Math.Round((double)positive / total * 100.0, 2) : 0.0;

        return new TenantFeedbackSummaryDto(_tenantContext.TenantSlug, total, positive, negative, rate);
    }

    private void EnsureTenantResolved()
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }
    }

    private sealed record FeedbackSqlRow(
        string TenantSlug,
        int TotalFeedback,
        int PositiveCount,
        int NegativeCount,
        double SatisfactionRatePercent);
}

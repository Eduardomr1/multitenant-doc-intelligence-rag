using System.Text.Json;
using Dapper;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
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

    public async Task<RagQualityAnalyticsDto> GetRagQualityAnalyticsAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        EnsureTenantResolved();

        // All DbSets below enforce ADR-001 EF Core Global Query Filters for the active tenant.
        var rawLogs = await _db.QueryLogs
            .AsNoTracking()
            .Select(q => new
            {
                q.Id,
                q.QueryText,
                q.ResultCount,
                q.PromptTemplateId,
                q.GroundingScore,
                q.TopRrfScore,
                q.CitedDocumentIdsJson,
                q.CreatedAt
            })
            .ToListAsync(ct);

        var filteredLogs = rawLogs
            .Where(q => (!from.HasValue || q.CreatedAt >= from.Value) &&
                        (!to.HasValue || q.CreatedAt <= to.Value))
            .ToList();

        var allowedQueryIds = filteredLogs.Select(q => q.Id).ToHashSet();

        var rawFeedback = await _db.QueryFeedback
            .AsNoTracking()
            .Select(f => new { f.QueryLogId, f.Rating, f.CreatedAt })
            .ToListAsync(ct);

        var filteredFeedback = rawFeedback
            .Where(f => allowedQueryIds.Contains(f.QueryLogId))
            .Select(f => new FeedbackSample(f.QueryLogId, f.Rating, f.CreatedAt))
            .ToList();

        var templates = await _db.PromptTemplates
            .AsNoTracking()
            .Select(t => new { t.Id, t.Name })
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        var documents = await _db.Documents
            .AsNoTracking()
            .Select(d => new { d.Id, d.Title })
            .ToDictionaryAsync(d => d.Id, d => d.Title, ct);

        var samples = filteredLogs
            .Select(q => new QueryQualitySample(
                q.Id,
                q.QueryText,
                q.ResultCount,
                q.PromptTemplateId,
                q.GroundingScore,
                q.TopRrfScore,
                DeserializeDocIds(q.CitedDocumentIdsJson),
                q.CreatedAt))
            .ToList();

        return RagQualityAnalyzer.Analyze(
            _tenantContext.TenantSlug,
            samples,
            filteredFeedback,
            templates,
            documents,
            from,
            to);
    }

    private static IReadOnlyList<Guid> DeserializeDocIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<Guid>();
        }

        try
        {
            return JsonSerializer.Deserialize<Guid[]>(json) ?? Array.Empty<Guid>();
        }
        catch (JsonException)
        {
            return Array.Empty<Guid>();
        }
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

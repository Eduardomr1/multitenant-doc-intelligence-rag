using System.Diagnostics;
using System.Text.Json;
using Dapper;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
using DocIntel.Domain.Entities;
using DocIntel.Domain.Exceptions;
using DocIntel.Infrastructure.Persistence;
using DocIntel.Infrastructure.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class RagService : IRagService
{
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ISemanticChunker _chunker;
    private readonly IEmbeddingProvider _embeddingProvider;
    private readonly DocIntelMetrics _metrics;
    private readonly IAuditLogger _auditLogger;

    public RagService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        ISemanticChunker chunker,
        IEmbeddingProvider embeddingProvider,
        DocIntelMetrics metrics,
        IAuditLogger auditLogger)
    {
        _db = db;
        _tenantContext = tenantContext;
        _chunker = chunker;
        _embeddingProvider = embeddingProvider;
        _metrics = metrics;
        _auditLogger = auditLogger;
    }

    public async Task<DocumentSummaryDto> IngestDocumentAsync(
        IngestDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var chunks = _chunker.Chunk(request.Content, request.ContentType);
        int totalTokens = Math.Max(1, chunks.Sum(c => c.TokenCount));

        var tenant = await EnsureQuotaAvailableAsync(totalTokens, cancellationToken);

        var document = new Document
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Title = request.Title.Trim(),
            ContentType = request.ContentType,
            RawContent = request.Content,
            TokenCount = totalTokens,
            ChunkCount = chunks.Count,
            MetadataJson = request.MetadataJson,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var chunkEntities = new List<DocumentChunk>(chunks.Count);
        foreach (var chunk in chunks)
        {
            var embedding = await _embeddingProvider.EmbedAsync(chunk.Content, cancellationToken);
            chunkEntities.Add(new DocumentChunk
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                DocumentId = document.Id,
                ChunkIndex = chunk.ChunkIndex,
                PageNumber = chunk.PageNumber,
                StartOffset = chunk.StartOffset,
                EndOffset = chunk.EndOffset,
                Content = chunk.Content,
                TokenCount = chunk.TokenCount,
                EmbeddingJson = JsonSerializer.Serialize(embedding)
            });
        }

        tenant.MonthlyTokensUsed += totalTokens;
        _db.Documents.Add(document);
        _db.DocumentChunks.AddRange(chunkEntities);
        await _db.SaveChangesAsync(cancellationToken);

        _metrics.RecordIngestion(tenant.Slug, totalTokens);
        await _auditLogger.RecordAsync(
            "document.ingested",
            "Success",
            document.Id.ToString(),
            new { document.Title, document.ContentType, document.ChunkCount, document.TokenCount },
            cancellationToken);

        return new DocumentSummaryDto(
            document.Id,
            document.Title,
            document.ContentType,
            document.TokenCount,
            document.ChunkCount,
            document.CreatedAt);
    }

    public async Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var items = await _db.Documents
            .AsNoTracking()
            .Select(d => new DocumentSummaryDto(
                d.Id,
                d.Title,
                d.ContentType,
                d.TokenCount,
                d.ChunkCount,
                d.CreatedAt))
            .ToListAsync(cancellationToken);

        return items.OrderByDescending(d => d.CreatedAt).ToList();
    }

    public async Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var doc = await _db.Documents
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (doc is null)
        {
            return false;
        }

        string deletedTitle = doc.Title;
        _db.Documents.Remove(doc);
        await _db.SaveChangesAsync(cancellationToken);

        await _auditLogger.RecordAsync(
            "document.deleted",
            "Success",
            documentId.ToString(),
            new { Title = deletedTitle },
            cancellationToken);

        return true;
    }

    public async Task<QueryResponse> QueryAsync(QueryRequest request, CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();
        var sw = Stopwatch.StartNew();

        int queryTokens = Math.Max(1, TextTokenizer.CountTokens(request.Query));
        var tenant = await EnsureQuotaAvailableAsync(queryTokens, cancellationToken);

        var queryEmbedding = await _embeddingProvider.EmbedAsync(request.Query, cancellationToken);

        // Global Query Filter guarantees only active tenant's chunks and documents are loaded.
        var rawChunks = await _db.DocumentChunks
            .AsNoTracking()
            .Include(c => c.Document)
            .Select(c => new
            {
                c.DocumentId,
                Title = c.Document != null ? c.Document.Title : "Untitled",
                c.ChunkIndex,
                c.PageNumber,
                c.Content,
                c.EmbeddingJson
            })
            .ToListAsync(cancellationToken);

        var corpus = new List<IndexedChunk>(rawChunks.Count);
        foreach (var rc in rawChunks)
        {
            var vec = JsonSerializer.Deserialize<float[]>(rc.EmbeddingJson) ?? Array.Empty<float>();
            corpus.Add(new IndexedChunk(
                rc.DocumentId,
                rc.Title,
                rc.ChunkIndex,
                rc.PageNumber,
                rc.Content,
                vec));
        }

        var citations = HybridSearchEngine.RankHybrid(request.Query, queryEmbedding, corpus, request.TopK);
        var answer = HybridSearchEngine.SynthesizeAnswer(request.Query, citations);

        int responseTokens = Math.Max(1, TextTokenizer.CountTokens(answer));
        int totalConsumed = queryTokens + Math.Min(responseTokens, 250);

        sw.Stop();
        double latencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);

        tenant.MonthlyTokensUsed += totalConsumed;
        _db.QueryLogs.Add(new QueryLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            QueryText = request.Query,
            TopK = request.TopK,
            TokensConsumed = totalConsumed,
            LatencyMs = latencyMs,
            ResultCount = citations.Count,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        _metrics.RecordQuery(tenant.Slug, totalConsumed, latencyMs);
        await _auditLogger.RecordAsync(
            "query.executed",
            "Success",
            null,
            new { request.TopK, ResultCount = citations.Count, TokensConsumed = totalConsumed, LatencyMs = latencyMs },
            cancellationToken);

        return new QueryResponse(
            answer,
            citations,
            totalConsumed,
            latencyMs,
            _embeddingProvider.ProviderName);
    }

    public async Task<TenantUsageDto> GetTenantUsageAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        if (_db.Database.IsSqlServer())
        {
            var conn = _db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
            {
                await conn.OpenAsync(cancellationToken);
            }

            const string sql = """
                SELECT
                    TenantSlug,
                    TenantName,
                    MonthlyTokenQuota,
                    MonthlyTokensUsed,
                    RemainingTokens,
                    QuotaResetAt,
                    DocumentCount,
                    TotalQueries,
                    AvgQueryLatencyMs
                FROM dbo.vw_TenantUsageSummary
                WHERE TenantId = @TenantId;
                """;

            var row = await conn.QuerySingleOrDefaultAsync<TenantUsageSqlRow>(
                sql,
                new { _tenantContext.TenantId });

            if (row is not null)
            {
                double pct = row.MonthlyTokenQuota > 0
                    ? Math.Round((double)row.MonthlyTokensUsed / row.MonthlyTokenQuota * 100.0, 2)
                    : 0.0;

                return new TenantUsageDto(
                    row.TenantSlug,
                    row.TenantName,
                    row.MonthlyTokenQuota,
                    row.MonthlyTokensUsed,
                    row.RemainingTokens,
                    pct,
                    row.QuotaResetAt,
                    row.DocumentCount,
                    row.TotalQueries,
                    Math.Round(row.AvgQueryLatencyMs, 2));
            }
        }

        var tenant = await _db.Tenants
            .AsNoTracking()
            .FirstAsync(t => t.Id == _tenantContext.TenantId, cancellationToken);

        int docCount = await _db.Documents.CountAsync(cancellationToken);
        var queryStats = await _db.QueryLogs
            .AsNoTracking()
            .Select(q => q.LatencyMs)
            .ToListAsync(cancellationToken);

        long remaining = Math.Max(0, tenant.MonthlyTokenQuota - tenant.MonthlyTokensUsed);
        double utilization = tenant.MonthlyTokenQuota > 0
            ? Math.Round((double)tenant.MonthlyTokensUsed / tenant.MonthlyTokenQuota * 100.0, 2)
            : 0.0;
        double avgLatency = queryStats.Count > 0 ? Math.Round(queryStats.Average(), 2) : 0.0;

        return new TenantUsageDto(
            tenant.Slug,
            tenant.Name,
            tenant.MonthlyTokenQuota,
            tenant.MonthlyTokensUsed,
            remaining,
            utilization,
            tenant.QuotaResetAt,
            docCount,
            queryStats.Count,
            avgLatency);
    }

    private async Task<Tenant> EnsureQuotaAvailableAsync(int requestedTokens, CancellationToken cancellationToken)
    {
        var tenant = await _db.Tenants
            .FirstAsync(t => t.Id == _tenantContext.TenantId, cancellationToken);

        if (DateTimeOffset.UtcNow >= tenant.QuotaResetAt)
        {
            tenant.MonthlyTokensUsed = 0;
            tenant.QuotaResetAt = DateTimeOffset.UtcNow.AddMonths(1);
        }

        if (tenant.MonthlyTokensUsed + requestedTokens > tenant.MonthlyTokenQuota)
        {
            _metrics.RecordQuotaRejection(tenant.Slug);
            await _auditLogger.RecordAsync(
                "quota.exceeded",
                "Throttled",
                null,
                new { tenant.MonthlyTokenQuota, tenant.MonthlyTokensUsed, RequestedTokens = requestedTokens },
                cancellationToken);

            throw new QuotaExceededException(
                tenant.Slug,
                tenant.MonthlyTokenQuota,
                tenant.MonthlyTokensUsed,
                requestedTokens);
        }

        return tenant;
    }

    private void EnsureTenantResolved()
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }
    }

    private sealed record TenantUsageSqlRow(
        string TenantSlug,
        string TenantName,
        long MonthlyTokenQuota,
        long MonthlyTokensUsed,
        long RemainingTokens,
        DateTimeOffset QuotaResetAt,
        int DocumentCount,
        int TotalQueries,
        double AvgQueryLatencyMs);
}

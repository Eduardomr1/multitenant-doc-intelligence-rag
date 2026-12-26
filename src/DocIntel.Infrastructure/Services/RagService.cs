using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Dapper;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
using DocIntel.Application.Security;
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
    private readonly IDocumentParser _documentParser;
    private readonly IPiiRedactor _piiRedactor;
    private readonly ISemanticChunker _chunker;
    private readonly IEmbeddingProvider _embeddingProvider;
    private readonly IQueryExpander _queryExpander;
    private readonly IReranker _reranker;
    private readonly IAnswerSynthesizer _synthesizer;
    private readonly ITenantCache _tenantCache;
    private readonly IIngestionQueue _ingestionQueue;
    private readonly IWebhookService _webhookService;
    private readonly DocIntelMetrics _metrics;
    private readonly IAuditLogger _auditLogger;

    public RagService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        IDocumentParser documentParser,
        IPiiRedactor piiRedactor,
        ISemanticChunker chunker,
        IEmbeddingProvider embeddingProvider,
        IQueryExpander queryExpander,
        IReranker reranker,
        IAnswerSynthesizer synthesizer,
        ITenantCache tenantCache,
        IIngestionQueue ingestionQueue,
        IWebhookService webhookService,
        DocIntelMetrics metrics,
        IAuditLogger auditLogger)
    {
        _db = db;
        _tenantContext = tenantContext;
        _documentParser = documentParser;
        _piiRedactor = piiRedactor;
        _chunker = chunker;
        _embeddingProvider = embeddingProvider;
        _queryExpander = queryExpander;
        _reranker = reranker;
        _synthesizer = synthesizer;
        _tenantCache = tenantCache;
        _ingestionQueue = ingestionQueue;
        _webhookService = webhookService;
        _metrics = metrics;
        _auditLogger = auditLogger;
    }

    public async Task<IngestDocumentResult> IngestDocumentAsync(
        IngestDocumentRequest request,
        string? idempotencyKey = null,
        bool asyncMode = false,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();
        using var activity = DocIntelTracing.Source.StartActivity("rag.ingest");
        activity?.SetTag("tenant.slug", _tenantContext.TenantSlug);
        activity?.SetTag("ingestion.async", asyncMode);

        string? normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (normalizedKey is not null)
        {
            var existingByKey = await _db.Documents
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.IdempotencyKey == normalizedKey, cancellationToken);

            if (existingByKey is not null)
            {
                bool inFlight = existingByKey.Status is DocumentStatuses.Pending or DocumentStatuses.Processing;
                return new IngestDocumentResult(MapSummary(existingByKey), IsIdempotentReplay: true, IsAsyncQueued: inFlight);
            }
        }

        string effectiveContent = request.Content;
        int piiRedactedCount = 0;
        IReadOnlyList<PiiFinding> piiFindings = Array.Empty<PiiFinding>();
        if (request.RedactPii)
        {
            var redaction = _piiRedactor.Redact(request.Content);
            effectiveContent = redaction.RedactedText;
            piiRedactedCount = redaction.TotalRedactions;
            piiFindings = redaction.Findings;
        }

        string contentHash = ContentHasher.ComputeSha256Hex(request.ContentType, effectiveContent);
        var duplicate = await _db.Documents
            .AsNoTracking()
            .FirstOrDefaultAsync(
                d => d.ContentHash == contentHash && d.Status != DocumentStatuses.Failed,
                cancellationToken);

        if (duplicate is not null)
        {
            await _auditLogger.RecordAsync(
                "document.duplicate_rejected",
                "Denied",
                duplicate.Id.ToString(),
                new { duplicate.Title, ContentHash = contentHash },
                cancellationToken);

            throw new DuplicateDocumentException(_tenantContext.TenantSlug, duplicate.Id, contentHash);
        }

        var parsed = _documentParser.Parse(effectiveContent, request.ContentType);
        var chunks = _chunker.Chunk(parsed.NormalizedText, "text/plain");
        int totalTokens = Math.Max(1, chunks.Sum(c => c.TokenCount));

        var tenant = await EnsureQuotaAvailableAsync(totalTokens, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        string? normalizedTagsJson = SerializeNormalizedTags(request.Tags);
        string? normalizedCategory = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        string? normalizedSourceUri = string.IsNullOrWhiteSpace(request.SourceUri) ? null : request.SourceUri.Trim();

        if (asyncMode)
        {
            var pendingDoc = new Document
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Title = request.Title.Trim(),
                ContentType = request.ContentType,
                RawContent = effectiveContent,
                TokenCount = totalTokens,
                ChunkCount = 0,
                Version = 1,
                PiiRedactedCount = piiRedactedCount,
                Status = DocumentStatuses.Pending,
                ContentHash = contentHash,
                IdempotencyKey = normalizedKey,
                TagsJson = normalizedTagsJson,
                Category = normalizedCategory,
                SourceUri = normalizedSourceUri,
                MetadataJson = request.MetadataJson,
                CreatedAt = now
            };

            tenant.MonthlyTokensUsed += totalTokens;
            _db.Documents.Add(pendingDoc);
            await _db.SaveChangesAsync(cancellationToken);

            _metrics.RecordEnqueued(tenant.Slug);
            await _auditLogger.RecordAsync(
                "document.enqueued",
                "Success",
                pendingDoc.Id.ToString(),
                new { pendingDoc.Title, pendingDoc.ContentType, pendingDoc.TokenCount, PiiRedactedCount = piiRedactedCount },
                cancellationToken);

            await _ingestionQueue.EnqueueAsync(
                new IngestionJob(
                    tenant.Id,
                    tenant.Slug,
                    pendingDoc.Id,
                    _tenantContext.AuthMode,
                    _tenantContext.ApiKeyPrefix),
                cancellationToken);

            return new IngestDocumentResult(MapSummary(pendingDoc), IsIdempotentReplay: false, IsAsyncQueued: true);
        }

        var document = new Document
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Title = request.Title.Trim(),
            ContentType = request.ContentType,
            RawContent = effectiveContent,
            TokenCount = totalTokens,
            ChunkCount = chunks.Count,
            Version = 1,
            PiiRedactedCount = piiRedactedCount,
            Status = DocumentStatuses.Indexed,
            ContentHash = contentHash,
            IdempotencyKey = normalizedKey,
            TagsJson = normalizedTagsJson,
            Category = normalizedCategory,
            SourceUri = normalizedSourceUri,
            MetadataJson = request.MetadataJson,
            CreatedAt = now,
            ProcessedAt = now
        };

        var chunkEntities = await BuildChunkEntitiesAsync(tenant.Id, document.Id, chunks, cancellationToken);
        var initialVersion = new DocumentVersion
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            DocumentId = document.Id,
            VersionNumber = 1,
            ContentHash = contentHash,
            TokenCount = totalTokens,
            ChunkCount = chunks.Count,
            ChangeSummary = "Initial ingestion",
            CreatedAt = now
        };

        tenant.MonthlyTokensUsed += totalTokens;
        _db.Documents.Add(document);
        _db.DocumentChunks.AddRange(chunkEntities);
        _db.DocumentVersions.Add(initialVersion);
        await _db.SaveChangesAsync(cancellationToken);

        _tenantCache.InvalidateTenant(tenant.Id);
        _metrics.RecordIngestion(tenant.Slug, totalTokens);
        await _auditLogger.RecordAsync(
            "document.ingested",
            "Success",
            document.Id.ToString(),
            new { document.Title, document.ContentType, document.ChunkCount, document.TokenCount, PiiRedactedCount = piiRedactedCount },
            cancellationToken);

        if (piiRedactedCount > 0)
        {
            await _auditLogger.RecordAsync(
                "pii.redacted",
                "Success",
                document.Id.ToString(),
                new { TotalRedactions = piiRedactedCount, Findings = piiFindings },
                cancellationToken);
            await _webhookService.DispatchEventAsync(
                "pii.redacted",
                new { documentId = document.Id, totalRedactions = piiRedactedCount, findings = piiFindings },
                cancellationToken);
        }

        await _webhookService.DispatchEventAsync(
            "document.indexed",
            new { documentId = document.Id, title = document.Title, version = document.Version, chunkCount = document.ChunkCount },
            cancellationToken);

        return new IngestDocumentResult(MapSummary(document), IsIdempotentReplay: false, IsAsyncQueued: false);
    }

    public async Task<DocumentSummaryDto?> UpdateDocumentAsync(
        Guid documentId,
        UpdateDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var doc = await _db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (doc is null)
        {
            return null;
        }

        string effectiveContent = request.Content;
        int piiRedactedCount = 0;
        if (request.RedactPii)
        {
            var redaction = _piiRedactor.Redact(request.Content);
            effectiveContent = redaction.RedactedText;
            piiRedactedCount = redaction.TotalRedactions;
        }

        var parsed = _documentParser.Parse(effectiveContent, request.ContentType);
        var chunks = _chunker.Chunk(parsed.NormalizedText, "text/plain");
        int totalTokens = Math.Max(1, chunks.Sum(c => c.TokenCount));

        var tenant = await EnsureQuotaAvailableAsync(totalTokens, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        string contentHash = ContentHasher.ComputeSha256Hex(request.ContentType, effectiveContent);

        var oldChunks = await _db.DocumentChunks.Where(c => c.DocumentId == doc.Id).ToListAsync(cancellationToken);
        if (oldChunks.Count > 0)
        {
            _db.DocumentChunks.RemoveRange(oldChunks);
        }

        var newChunks = await BuildChunkEntitiesAsync(doc.TenantId, doc.Id, chunks, cancellationToken);
        _db.DocumentChunks.AddRange(newChunks);

        doc.Title = request.Title.Trim();
        doc.ContentType = request.ContentType;
        doc.RawContent = effectiveContent;
        doc.ContentHash = contentHash;
        doc.TokenCount = totalTokens;
        doc.ChunkCount = newChunks.Count;
        doc.Version += 1;
        doc.PiiRedactedCount += piiRedactedCount;
        doc.Status = DocumentStatuses.Indexed;
        doc.ErrorMessage = null;
        doc.ProcessedAt = now;

        tenant.MonthlyTokensUsed += totalTokens;

        _db.DocumentVersions.Add(new DocumentVersion
        {
            Id = Guid.NewGuid(),
            TenantId = doc.TenantId,
            DocumentId = doc.Id,
            VersionNumber = doc.Version,
            ContentHash = contentHash,
            TokenCount = totalTokens,
            ChunkCount = newChunks.Count,
            ChangeSummary = string.IsNullOrWhiteSpace(request.ChangeSummary)
                ? $"Updated to v{doc.Version}"
                : request.ChangeSummary.Trim(),
            CreatedAt = now
        });

        await _db.SaveChangesAsync(cancellationToken);
        _tenantCache.InvalidateTenant(doc.TenantId);
        _metrics.RecordIngestion(tenant.Slug, totalTokens);

        await _auditLogger.RecordAsync(
            "document.updated",
            "Success",
            doc.Id.ToString(),
            new { doc.Title, doc.Version, doc.ChunkCount, doc.TokenCount },
            cancellationToken);

        return MapSummary(doc);
    }

    public async Task<IReadOnlyList<DocumentVersionDto>?> GetDocumentVersionsAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        bool exists = await _db.Documents.AsNoTracking().AnyAsync(d => d.Id == documentId, cancellationToken);
        if (!exists)
        {
            return null;
        }

        var versions = await _db.DocumentVersions
            .AsNoTracking()
            .Where(v => v.DocumentId == documentId)
            .Select(v => new DocumentVersionDto(
                v.Id,
                v.VersionNumber,
                v.ContentHash,
                v.TokenCount,
                v.ChunkCount,
                v.ChangeSummary,
                v.CreatedAt))
            .ToListAsync(cancellationToken);

        return versions.OrderByDescending(v => v.VersionNumber).ToList();
    }

    public async Task<IReadOnlyList<DocumentChunkDetailDto>?> GetDocumentChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        bool exists = await _db.Documents.AsNoTracking().AnyAsync(d => d.Id == documentId, cancellationToken);
        if (!exists)
        {
            return null;
        }

        var chunks = await _db.DocumentChunks
            .AsNoTracking()
            .Where(c => c.DocumentId == documentId)
            .OrderBy(c => c.ChunkIndex)
            .Select(c => new DocumentChunkDetailDto(
                c.Id,
                c.ChunkIndex,
                c.PageNumber,
                c.StartOffset,
                c.EndOffset,
                c.TokenCount,
                c.Content))
            .ToListAsync(cancellationToken);

        return chunks;
    }

    public async Task<BatchIngestResponse> BatchIngestAsync(
        BatchIngestRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();
        var items = request.Documents ?? Array.Empty<IngestDocumentRequest>();
        var results = new List<BatchIngestItemResultDto>(items.Count);
        int succeeded = 0;
        int failed = 0;

        for (int i = 0; i < items.Count; i++)
        {
            var docReq = items[i];
            if (string.IsNullOrWhiteSpace(docReq.Title) || string.IsNullOrWhiteSpace(docReq.Content))
            {
                failed++;
                results.Add(new BatchIngestItemResultDto(i, docReq.Title ?? string.Empty, "Failed", null, "Title and Content are required."));
                continue;
            }

            try
            {
                var ingested = await IngestDocumentAsync(docReq, null, request.AsyncMode, cancellationToken);
                succeeded++;
                string outcome = ingested.IsIdempotentReplay
                    ? "Replayed"
                    : ingested.IsAsyncQueued ? "Queued" : "Indexed";
                results.Add(new BatchIngestItemResultDto(i, ingested.Document.Title, outcome, ingested.Document.Id));
            }
            catch (DuplicateDocumentException dup)
            {
                failed++;
                results.Add(new BatchIngestItemResultDto(i, docReq.Title, "Duplicate", dup.ExistingDocumentId, dup.Message));
            }
            catch (QuotaExceededException quotaEx)
            {
                failed++;
                results.Add(new BatchIngestItemResultDto(i, docReq.Title, "QuotaExceeded", null, quotaEx.Message));
            }
        }

        return new BatchIngestResponse(items.Count, succeeded, failed, results);
    }

    public async Task<DocumentStatusDto?> GetDocumentStatusAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        return await _db.Documents
            .AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new DocumentStatusDto(
                d.Id,
                d.Title,
                d.Status,
                d.ChunkCount,
                d.TokenCount,
                d.ErrorMessage,
                d.CreatedAt,
                d.ProcessedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task ProcessQueuedDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();
        using var activity = DocIntelTracing.Source.StartActivity("rag.process_queued");

        var doc = await _db.Documents
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (doc is null || string.Equals(doc.Status, DocumentStatuses.Indexed, StringComparison.Ordinal))
        {
            return;
        }

        doc.Status = DocumentStatuses.Processing;
        await _db.SaveChangesAsync(cancellationToken);

        try
        {
            var parsed = _documentParser.Parse(doc.RawContent, doc.ContentType);
            var chunks = _chunker.Chunk(parsed.NormalizedText, "text/plain");
            var chunkEntities = await BuildChunkEntitiesAsync(doc.TenantId, doc.Id, chunks, cancellationToken);

            var existingChunks = await _db.DocumentChunks
                .Where(c => c.DocumentId == doc.Id)
                .ToListAsync(cancellationToken);
            if (existingChunks.Count > 0)
            {
                _db.DocumentChunks.RemoveRange(existingChunks);
            }

            _db.DocumentChunks.AddRange(chunkEntities);
            doc.ChunkCount = chunkEntities.Count;
            doc.Status = DocumentStatuses.Indexed;
            doc.ErrorMessage = null;
            doc.ProcessedAt = DateTimeOffset.UtcNow;

            bool hasVersion = await _db.DocumentVersions.AnyAsync(
                v => v.DocumentId == doc.Id && v.VersionNumber == doc.Version,
                cancellationToken);
            if (!hasVersion)
            {
                _db.DocumentVersions.Add(new DocumentVersion
                {
                    Id = Guid.NewGuid(),
                    TenantId = doc.TenantId,
                    DocumentId = doc.Id,
                    VersionNumber = doc.Version,
                    ContentHash = doc.ContentHash,
                    TokenCount = doc.TokenCount,
                    ChunkCount = chunkEntities.Count,
                    ChangeSummary = "Async background indexing",
                    CreatedAt = doc.ProcessedAt.Value
                });
            }

            await _db.SaveChangesAsync(cancellationToken);

            _tenantCache.InvalidateTenant(doc.TenantId);
            _metrics.RecordIngestion(_tenantContext.TenantSlug, doc.TokenCount);
            await _auditLogger.RecordAsync(
                "document.indexed",
                "Success",
                doc.Id.ToString(),
                new { doc.Title, doc.ChunkCount, doc.TokenCount },
                cancellationToken);
            await _webhookService.DispatchEventAsync(
                "document.indexed",
                new { documentId = doc.Id, title = doc.Title, version = doc.Version, chunkCount = doc.ChunkCount },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            doc.Status = DocumentStatuses.Failed;
            doc.ErrorMessage = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
            doc.ProcessedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(CancellationToken.None);

            _metrics.RecordIngestionFailure(_tenantContext.TenantSlug);
            await _auditLogger.RecordAsync(
                "document.failed",
                "Failed",
                doc.Id.ToString(),
                new { Error = doc.ErrorMessage },
                CancellationToken.None);
        }
    }

    public async Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(
        string? tag = null,
        string? contentType = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        IQueryable<Document> query = _db.Documents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            string ct = contentType.Trim();
            query = query.Where(d => d.ContentType == ct);
        }

        var rows = await query
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.ContentType,
                d.TokenCount,
                d.ChunkCount,
                d.CreatedAt,
                d.Status,
                d.ProcessedAt,
                d.TagsJson,
                d.Category,
                d.Version,
                d.PiiRedactedCount
            })
            .ToListAsync(cancellationToken);

        string? normalizedTag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim().ToLowerInvariant();
        string? normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        var filtered = rows
            .Select(r => new DocumentSummaryDto(
                r.Id,
                r.Title,
                r.ContentType,
                r.TokenCount,
                r.ChunkCount,
                r.CreatedAt,
                r.Status,
                r.ProcessedAt,
                DeserializeTags(r.TagsJson),
                r.Category,
                r.Version,
                r.PiiRedactedCount))
            .Where(d =>
                (normalizedTag is null || (d.Tags is not null && d.Tags.Any(t => string.Equals(t, normalizedTag, StringComparison.OrdinalIgnoreCase)))) &&
                (normalizedSearch is null || d.Title.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) || (d.Category is not null && d.Category.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(d => d.CreatedAt)
            .ToList();

        return filtered;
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

        _tenantCache.InvalidateTenant(_tenantContext.TenantId);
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
        using var activity = DocIntelTracing.Source.StartActivity("rag.query");
        activity?.SetTag("tenant.slug", _tenantContext.TenantSlug);
        var sw = Stopwatch.StartNew();

        await EnforcePromptSafetyAsync(request.Query, cancellationToken);

        int queryTokens = Math.Max(1, TextTokenizer.CountTokens(request.Query));
        var tenant = await EnsureQuotaAvailableAsync(queryTokens, cancellationToken);

        var expanded = _queryExpander.Expand(request.Query);
        var retrievalRequest = expanded.AddedTerms.Count > 0
            ? request with { Query = expanded.ExpandedText }
            : request;

        var citations = await RetrieveCitationsAsync(tenant.Id, tenant.Slug, retrievalRequest, cancellationToken);

        string answer;
        using (DocIntelTracing.Source.StartActivity("rag.synthesize"))
        {
            answer = await _synthesizer.SynthesizeAsync(request.Query, citations, cancellationToken);
        }

        var validChunks = await LoadValidTenantChunkKeysAsync(citations, cancellationToken);
        var guard = CitationGroundednessGuard.Enforce(answer, citations, validChunks, _piiRedactor);
        answer = guard.SafeAnswer;
        citations = guard.VerifiedCitations;
        var verification = guard.Verification;

        if (guard.RejectedCitationCount > 0 || guard.OutputPiiRedactions > 0 || guard.BlockedIndirectInjectionCitations > 0)
        {
            await _auditLogger.RecordAsync(
                "rag.grounding_guard_triggered",
                "Enforced",
                null,
                new
                {
                    guard.RejectedCitationCount,
                    guard.OutputPiiRedactions,
                    guard.BlockedIndirectInjectionCitations,
                    verification.GroundingScore
                },
                cancellationToken);
        }

        int responseTokens = Math.Max(1, TextTokenizer.CountTokens(answer));
        int totalConsumed = queryTokens + Math.Min(responseTokens, 250);

        sw.Stop();
        double latencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);

        Guid queryLogId = await RecordQueryCompletionAsync(
            tenant,
            request,
            citations,
            verification.GroundingScore,
            totalConsumed,
            latencyMs,
            cancellationToken);

        return new QueryResponse(
            answer,
            citations,
            totalConsumed,
            latencyMs,
            _embeddingProvider.ProviderName,
            verification.GroundingScore,
            expanded.AddedTerms.Count > 0 ? expanded.AddedTerms : null,
            queryLogId);
    }

    public async Task<StreamingQueryPlan> PrepareStreamingQueryAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();
        var sw = Stopwatch.StartNew();

        await EnforcePromptSafetyAsync(request.Query, cancellationToken);

        int queryTokens = Math.Max(1, TextTokenizer.CountTokens(request.Query));
        var tenant = await EnsureQuotaAvailableAsync(queryTokens, cancellationToken);

        var expanded = _queryExpander.Expand(request.Query);
        var retrievalRequest = expanded.AddedTerms.Count > 0
            ? request with { Query = expanded.ExpandedText }
            : request;

        var citations = await RetrieveCitationsAsync(tenant.Id, tenant.Slug, retrievalRequest, cancellationToken);
        var validChunks = await LoadValidTenantChunkKeysAsync(citations, cancellationToken);
        var preStreamGuard = CitationGroundednessGuard.Enforce(string.Empty, citations, validChunks, _piiRedactor);
        citations = preStreamGuard.VerifiedCitations;
        var tokenStream = _synthesizer.StreamAnswerAsync(request.Query, citations, cancellationToken);

        return new StreamingQueryPlan(
            citations,
            tokenStream,
            _embeddingProvider.ProviderName,
            _synthesizer.ProviderName,
            async (fullAnswer, ct) =>
            {
                int responseTokens = Math.Max(1, TextTokenizer.CountTokens(fullAnswer));
                int totalConsumed = queryTokens + Math.Min(responseTokens, 250);
                sw.Stop();
                double latencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                var streamVerification = CitationVerifier.Verify(fullAnswer, citations);
                await RecordQueryCompletionAsync(
                    tenant,
                    request,
                    citations,
                    streamVerification.GroundingScore,
                    totalConsumed,
                    latencyMs,
                    ct);
                return (totalConsumed, latencyMs);
            });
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

    public async Task<TenantAnalyticsDto> GetTenantAnalyticsAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var logs = await _db.QueryLogs
            .AsNoTracking()
            .Select(q => new { q.LatencyMs, q.TokensConsumed, q.CreatedAt })
            .ToListAsync(cancellationToken);

        var sortedLatencies = logs.Select(l => l.LatencyMs).OrderBy(x => x).ToArray();
        double p50 = ComputePercentile(sortedLatencies, 0.50);
        double p95 = ComputePercentile(sortedLatencies, 0.95);

        List<DailyAnalyticsPointDto> dailySeries;
        if (_db.Database.IsSqlServer())
        {
            var conn = _db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
            {
                await conn.OpenAsync(cancellationToken);
            }

            const string sql = """
                SELECT UsageDate, QueryCount, TokensConsumed, AvgLatencyMs
                FROM dbo.vw_TenantDailyAnalytics
                WHERE TenantId = @TenantId
                ORDER BY UsageDate DESC;
                """;

            var rows = await conn.QueryAsync<DailyAnalyticsSqlRow>(sql, new { _tenantContext.TenantId });
            dailySeries = rows
                .Take(14)
                .OrderBy(r => r.UsageDate)
                .Select(r => new DailyAnalyticsPointDto(
                    r.UsageDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    r.QueryCount,
                    r.TokensConsumed,
                    Math.Round(r.AvgLatencyMs, 2)))
                .ToList();
        }
        else
        {
            dailySeries = logs
                .GroupBy(l => l.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .TakeLast(14)
                .Select(g => new DailyAnalyticsPointDto(
                    g.Key,
                    g.Count(),
                    g.Sum(x => (long)x.TokensConsumed),
                    Math.Round(g.Average(x => x.LatencyMs), 2)))
                .ToList();
        }

        var topDocuments = await _db.Documents
            .AsNoTracking()
            .Where(d => d.Status == DocumentStatuses.Indexed)
            .Select(d => new TopCitedDocumentDto(d.Id, d.Title, d.ChunkCount))
            .ToListAsync(cancellationToken);

        var stats = _tenantCache.GetStats();
        long totalCacheOps = stats.Hits + stats.Misses;
        double hitRate = totalCacheOps > 0 ? Math.Round((double)stats.Hits / totalCacheOps * 100.0, 2) : 0.0;

        return new TenantAnalyticsDto(
            _tenantContext.TenantSlug,
            p50,
            p95,
            hitRate,
            dailySeries,
            topDocuments.OrderByDescending(d => d.QueryHits).Take(5).ToList());
    }

    private async Task EnforcePromptSafetyAsync(string query, CancellationToken cancellationToken)
    {
        var safety = PromptInjectionGuard.Evaluate(query);
        if (!safety.IsSafe)
        {
            _metrics.RecordAuthFailure("prompt_injection_blocked");
            await _auditLogger.RecordAsync(
                "security.prompt_injection_blocked",
                "Denied",
                null,
                new { safety.MatchedRules, safety.RiskScore },
                cancellationToken);
            throw new UnsafePromptException(_tenantContext.TenantSlug, safety.MatchedRules, safety.RiskScore);
        }
    }

    private async Task<IReadOnlyList<CitationDto>> RetrieveCitationsAsync(
        Guid tenantId,
        string tenantSlug,
        QueryRequest request,
        CancellationToken cancellationToken)
    {
        string cacheKey = BuildSearchCacheKey(request);
        bool factoryExecuted = false;

        var citations = await _tenantCache.GetOrCreateAsync(
            tenantId,
            "search",
            cacheKey,
            async ct =>
            {
                factoryExecuted = true;
                float[] queryEmbedding;
                using (DocIntelTracing.Source.StartActivity("rag.embed_query"))
                {
                    queryEmbedding = await _tenantCache.GetOrCreateAsync(
                        tenantId,
                        "emb",
                        ContentHasher.ComputeSha256Hex("query", request.Query),
                        innerCt => _embeddingProvider.EmbedAsync(request.Query, innerCt),
                        TimeSpan.FromMinutes(15),
                        ct);
                }

                var rawChunks = await _db.DocumentChunks
                    .AsNoTracking()
                    .Include(c => c.Document)
                    .Where(c => c.Document != null && c.Document.Status == DocumentStatuses.Indexed)
                    .Select(c => new
                    {
                        c.DocumentId,
                        Title = c.Document != null ? c.Document.Title : "Untitled",
                        TagsJson = c.Document != null ? c.Document.TagsJson : null,
                        c.ChunkIndex,
                        c.PageNumber,
                        c.Content,
                        c.EmbeddingJson
                    })
                    .ToListAsync(ct);

                HashSet<Guid>? docFilter = request.DocumentIds is { Count: > 0 }
                    ? new HashSet<Guid>(request.DocumentIds)
                    : null;
                HashSet<string>? tagFilter = request.Tags is { Count: > 0 }
                    ? new HashSet<string>(request.Tags.Select(t => t.Trim().ToLowerInvariant()), StringComparer.OrdinalIgnoreCase)
                    : null;

                var corpus = new List<IndexedChunk>(rawChunks.Count);
                foreach (var rc in rawChunks)
                {
                    if (docFilter is not null && !docFilter.Contains(rc.DocumentId))
                    {
                        continue;
                    }

                    if (tagFilter is not null)
                    {
                        var docTags = DeserializeTags(rc.TagsJson);
                        if (docTags is null || !docTags.Any(t => tagFilter.Contains(t)))
                        {
                            continue;
                        }
                    }

                    var vec = JsonSerializer.Deserialize<float[]>(rc.EmbeddingJson) ?? Array.Empty<float>();
                    corpus.Add(new IndexedChunk(
                        rc.DocumentId,
                        rc.Title,
                        rc.ChunkIndex,
                        rc.PageNumber,
                        rc.Content,
                        vec));
                }

                int candidatePool = request.UseReranker ? Math.Min(20, Math.Max(request.TopK * 2, request.TopK)) : request.TopK;
                IReadOnlyList<CitationDto> ranked;
                using (DocIntelTracing.Source.StartActivity("rag.rank_rrf"))
                {
                    ranked = HybridSearchEngine.RankHybrid(
                        request.Query,
                        queryEmbedding,
                        corpus,
                        candidatePool,
                        request.VectorWeight,
                        request.Bm25Weight);
                }

                if (request.UseReranker && ranked.Count > 1)
                {
                    using (DocIntelTracing.Source.StartActivity("rag.rerank"))
                    {
                        return _reranker.Rerank(request.Query, ranked, request.TopK);
                    }
                }

                return ranked.Take(request.TopK).ToList();
            },
            TimeSpan.FromMinutes(5),
            cancellationToken);

        if (factoryExecuted)
        {
            _metrics.RecordCacheMiss(tenantSlug, "search");
        }
        else
        {
            _metrics.RecordCacheHit(tenantSlug, "search");
        }

        return citations;
    }

    private async Task<HashSet<TenantChunkKey>> LoadValidTenantChunkKeysAsync(
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken)
    {
        if (citations.Count == 0)
        {
            return new HashSet<TenantChunkKey>();
        }

        var docIds = citations.Select(c => c.DocumentId).Distinct().ToList();
        // ADR-001: EF Core Global Query Filters automatically restrict DocumentChunks to the active tenant.
        var existing = await _db.DocumentChunks
            .AsNoTracking()
            .Where(c => docIds.Contains(c.DocumentId))
            .Select(c => new { c.DocumentId, c.ChunkIndex })
            .ToListAsync(cancellationToken);

        return existing
            .Select(x => new TenantChunkKey(x.DocumentId, x.ChunkIndex))
            .ToHashSet();
    }

    private async Task<Guid> RecordQueryCompletionAsync(
        Tenant tenant,
        QueryRequest request,
        IReadOnlyList<CitationDto> citations,
        double groundingScore,
        int totalConsumed,
        double latencyMs,
        CancellationToken cancellationToken)
    {
        var queryLogId = Guid.NewGuid();
        var citedDocIds = citations.Select(c => c.DocumentId).Distinct().ToArray();
        double? topRrfScore = citations.Count > 0 ? Math.Round(citations.Max(c => c.Score), 6) : 0.0;

        tenant.MonthlyTokensUsed += totalConsumed;
        _db.QueryLogs.Add(new QueryLog
        {
            Id = queryLogId,
            TenantId = tenant.Id,
            QueryText = request.Query,
            TopK = request.TopK,
            TokensConsumed = totalConsumed,
            LatencyMs = latencyMs,
            ResultCount = citations.Count,
            PromptTemplateId = request.PromptTemplateId,
            GroundingScore = groundingScore,
            TopRrfScore = topRrfScore,
            CitedDocumentIdsJson = citedDocIds.Length > 0 ? JsonSerializer.Serialize(citedDocIds) : null,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        _metrics.RecordQuery(tenant.Slug, totalConsumed, latencyMs);
        await _auditLogger.RecordAsync(
            "query.executed",
            "Success",
            null,
            new { request.TopK, ResultCount = citations.Count, TokensConsumed = totalConsumed, LatencyMs = latencyMs, GroundingScore = groundingScore },
            cancellationToken);

        return queryLogId;
    }

    private async Task<List<DocumentChunk>> BuildChunkEntitiesAsync(
        Guid tenantId,
        Guid documentId,
        IReadOnlyList<TextChunk> chunks,
        CancellationToken cancellationToken)
    {
        var chunkEntities = new List<DocumentChunk>(chunks.Count);
        foreach (var chunk in chunks)
        {
            var embedding = await _embeddingProvider.EmbedAsync(chunk.Content, cancellationToken);
            chunkEntities.Add(new DocumentChunk
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                DocumentId = documentId,
                ChunkIndex = chunk.ChunkIndex,
                PageNumber = chunk.PageNumber,
                StartOffset = chunk.StartOffset,
                EndOffset = chunk.EndOffset,
                Content = chunk.Content,
                TokenCount = chunk.TokenCount,
                EmbeddingJson = JsonSerializer.Serialize(embedding)
            });
        }
        return chunkEntities;
    }

    private static string BuildSearchCacheKey(QueryRequest request)
    {
        string tagsPart = request.Tags is { Count: > 0 }
            ? string.Join(",", request.Tags.Select(t => t.Trim().ToLowerInvariant()).OrderBy(t => t, StringComparer.Ordinal))
            : string.Empty;
        string docsPart = request.DocumentIds is { Count: > 0 }
            ? string.Join(",", request.DocumentIds.OrderBy(id => id))
            : string.Empty;
        return ContentHasher.ComputeSha256Hex(
            "search",
            $"{request.Query}|{request.TopK}|{request.VectorWeight:F2}|{request.Bm25Weight:F2}|{request.UseReranker}|{tagsPart}|{docsPart}");
    }

    private static string? SerializeNormalizedTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return null;
        }

        var clean = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return clean.Length == 0 ? null : JsonSerializer.Serialize(clean);
    }

    private static IReadOnlyList<string>? DeserializeTags(string? tagsJson)
    {
        if (string.IsNullOrWhiteSpace(tagsJson))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<string[]>(tagsJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static double ComputePercentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0)
        {
            return 0.0;
        }

        double index = percentile * (sorted.Length - 1);
        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);
        if (lower == upper)
        {
            return Math.Round(sorted[lower], 2);
        }

        double weight = index - lower;
        return Math.Round(sorted[lower] * (1.0 - weight) + sorted[upper] * weight, 2);
    }

    private static DocumentSummaryDto MapSummary(Document doc) =>
        new(
            doc.Id,
            doc.Title,
            doc.ContentType,
            doc.TokenCount,
            doc.ChunkCount,
            doc.CreatedAt,
            doc.Status,
            doc.ProcessedAt,
            DeserializeTags(doc.TagsJson),
            doc.Category,
            doc.Version,
            doc.PiiRedactedCount);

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
            await _webhookService.DispatchEventAsync(
                "quota.exceeded",
                new { tenantSlug = tenant.Slug, monthlyLimit = tenant.MonthlyTokenQuota, currentUsage = tenant.MonthlyTokensUsed, requestedTokens },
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

    private sealed record DailyAnalyticsSqlRow(
        DateTime UsageDate,
        int QueryCount,
        long TokensConsumed,
        double AvgLatencyMs);
}

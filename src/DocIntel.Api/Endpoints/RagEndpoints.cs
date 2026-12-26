using System.Text;
using System.Text.Json;
using DocIntel.Api.Security;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Security;
using FluentValidation;

namespace DocIntel.Api.Endpoints;

public static class RagEndpoints
{
    private static readonly JsonSerializerOptions SseJsonOptions = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapRagEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/v1")
            .WithTags("DocIntel RAG");

        group.MapPost("/documents", async (
            IngestDocumentRequest request,
            HttpContext httpContext,
            IValidator<IngestDocumentRequest> validator,
            IRagService ragService,
            bool? async,
            CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(request, ct);
            string? idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
            var result = await ragService.IngestDocumentAsync(request, idempotencyKey, async ?? false, ct);

            if (result.IsIdempotentReplay)
            {
                httpContext.Response.Headers["X-Idempotent-Replay"] = "true";
                return Results.Ok(result.Document);
            }

            if (result.IsAsyncQueued)
            {
                return Results.Accepted($"/api/v1/documents/{result.Document.Id}/status", result.Document);
            }

            return Results.Created($"/api/v1/documents/{result.Document.Id}", result.Document);
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .WithName("IngestDocument")
        .Produces<DocumentSummaryDto>(StatusCodes.Status200OK)
        .Produces<DocumentSummaryDto>(StatusCodes.Status201Created)
        .Produces<DocumentSummaryDto>(StatusCodes.Status202Accepted)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status409Conflict)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/documents/upload", async (
            HttpContext httpContext,
            IDocumentParser parser,
            IValidator<IngestDocumentRequest> validator,
            IRagService ragService,
            bool? async,
            CancellationToken ct) =>
        {
            if (!httpContext.Request.HasFormContentType)
            {
                return Results.BadRequest(new { title = "Expected multipart/form-data request." });
            }

            var form = await httpContext.Request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0)
            {
                return Results.BadRequest(new { title = "A non-empty file field is required." });
            }

            if (file.Length > 2 * 1024 * 1024)
            {
                return Results.BadRequest(new { title = "Uploaded file exceeds 2 MB limit." });
            }

            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
            string content = await reader.ReadToEndAsync(ct);

            string title = form["title"].FirstOrDefault() ?? Path.GetFileNameWithoutExtension(file.FileName);
            string resolvedType = parser.ResolveContentType(file.FileName, file.ContentType);
            string? category = form["category"].FirstOrDefault();
            string? tagsRaw = form["tags"].FirstOrDefault();
            IReadOnlyList<string>? tags = string.IsNullOrWhiteSpace(tagsRaw)
                ? null
                : tagsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var ingestRequest = new IngestDocumentRequest(title, content, resolvedType, null, tags, category, file.FileName);
            await validator.ValidateAndThrowAsync(ingestRequest, ct);

            string? idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
            var result = await ragService.IngestDocumentAsync(ingestRequest, idempotencyKey, async ?? false, ct);

            if (result.IsIdempotentReplay)
            {
                httpContext.Response.Headers["X-Idempotent-Replay"] = "true";
                return Results.Ok(result.Document);
            }

            return result.IsAsyncQueued
                ? Results.Accepted($"/api/v1/documents/{result.Document.Id}/status", result.Document)
                : Results.Created($"/api/v1/documents/{result.Document.Id}", result.Document);
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .DisableAntiforgery()
        .WithName("UploadDocument")
        .Produces<DocumentSummaryDto>(StatusCodes.Status201Created)
        .Produces<DocumentSummaryDto>(StatusCodes.Status202Accepted)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/documents/{id:guid}/status", async (
            Guid id,
            IRagService ragService,
            CancellationToken ct) =>
        {
            var status = await ragService.GetDocumentStatusAsync(id, ct);
            return status is not null ? Results.Ok(status) : Results.NotFound();
        })
        .RequireScope(TenantScopes.DocumentsRead)
        .WithName("GetDocumentStatus")
        .Produces<DocumentStatusDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/documents", async (
            string? tag,
            string? contentType,
            string? search,
            IRagService ragService,
            CancellationToken ct) =>
        {
            var docs = await ragService.ListDocumentsAsync(tag, contentType, search, ct);
            return Results.Ok(docs);
        })
        .RequireScope(TenantScopes.DocumentsRead)
        .WithName("ListDocuments")
        .Produces<IReadOnlyList<DocumentSummaryDto>>(StatusCodes.Status200OK);

        group.MapDelete("/documents/{id:guid}", async (
            Guid id,
            IRagService ragService,
            CancellationToken ct) =>
        {
            var deleted = await ragService.DeleteDocumentAsync(id, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .WithName("DeleteDocument")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/documents/{id:guid}", async (
            Guid id,
            UpdateDocumentRequest request,
            IRagService ragService,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Content))
            {
                return Results.BadRequest(new { title = "Title and Content are required." });
            }

            var updated = await ragService.UpdateDocumentAsync(id, request, ct);
            return updated is not null ? Results.Ok(updated) : Results.NotFound();
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .WithName("UpdateDocument")
        .Produces<DocumentSummaryDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/documents/batch", async (
            BatchIngestRequest request,
            IRagService ragService,
            CancellationToken ct) =>
        {
            if (request.Documents is null || request.Documents.Count == 0 || request.Documents.Count > 25)
            {
                return Results.BadRequest(new { status = 400, title = "Invalid batch size", detail = "Batch must contain between 1 and 25 documents." });
            }

            var result = await ragService.BatchIngestAsync(request, ct);
            return Results.Ok(result);
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .WithName("BatchIngestDocuments")
        .Produces<BatchIngestResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/documents/{id:guid}/versions", async (
            Guid id,
            IRagService ragService,
            CancellationToken ct) =>
        {
            var versions = await ragService.GetDocumentVersionsAsync(id, ct);
            return versions is not null ? Results.Ok(versions) : Results.NotFound();
        })
        .RequireScope(TenantScopes.DocumentsRead)
        .WithName("GetDocumentVersions")
        .Produces<IReadOnlyList<DocumentVersionDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/documents/{id:guid}/chunks", async (
            Guid id,
            IRagService ragService,
            CancellationToken ct) =>
        {
            var chunks = await ragService.GetDocumentChunksAsync(id, ct);
            return chunks is not null ? Results.Ok(chunks) : Results.NotFound();
        })
        .RequireScope(TenantScopes.DocumentsRead)
        .WithName("GetDocumentChunks")
        .Produces<IReadOnlyList<DocumentChunkDetailDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/query", async (
            QueryRequest request,
            IValidator<QueryRequest> validator,
            IRagService ragService,
            CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(request, ct);
            var response = await ragService.QueryAsync(request, ct);
            return Results.Ok(response);
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("QueryDocuments")
        .Produces<QueryResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/query/stream", async (
            QueryRequest request,
            HttpContext httpContext,
            IValidator<QueryRequest> validator,
            IRagService ragService,
            CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(request, ct);
            var plan = await ragService.PrepareStreamingQueryAsync(request, ct);

            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            httpContext.Response.ContentType = "text/event-stream; charset=utf-8";
            httpContext.Response.Headers.CacheControl = "no-cache";

            await WriteSseEventAsync(httpContext.Response, "citations", plan.Citations, ct);

            var fullAnswer = new StringBuilder();
            await foreach (var delta in plan.AnswerTokens.WithCancellation(ct))
            {
                fullAnswer.Append(delta);
                await WriteSseEventAsync(httpContext.Response, "delta", new { text = delta }, ct);
            }

            var (tokensConsumed, latencyMs) = await plan.CompleteAsync(fullAnswer.ToString(), ct);
            await WriteSseEventAsync(httpContext.Response, "done", new
            {
                tokensConsumed,
                latencyMs,
                embeddingProvider = plan.EmbeddingProvider,
                synthesizerProvider = plan.SynthesizerProvider
            }, ct);
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("StreamQueryDocuments");

        group.MapGet("/tenants/usage", async (
            IRagService ragService,
            CancellationToken ct) =>
        {
            var usage = await ragService.GetTenantUsageAsync(ct);
            return Results.Ok(usage);
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("GetTenantUsage")
        .Produces<TenantUsageDto>(StatusCodes.Status200OK);

        group.MapGet("/tenants/analytics", async (
            IRagService ragService,
            CancellationToken ct) =>
        {
            var analytics = await ragService.GetTenantAnalyticsAsync(ct);
            return Results.Ok(analytics);
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("GetTenantAnalytics")
        .Produces<TenantAnalyticsDto>(StatusCodes.Status200OK);

        group.MapGet("/audit", async (
            int? page,
            int? pageSize,
            string? action,
            IAuditLogger auditLogger,
            CancellationToken ct) =>
        {
            var result = await auditLogger.QueryAsync(page ?? 1, pageSize ?? 20, action, ct);
            return Results.Ok(result);
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("GetAuditEvents")
        .Produces<PagedAuditResponse>(StatusCodes.Status200OK);

        group.MapGet("/auth/whoami", (ITenantContext tenantContext) =>
        {
            var payload = new WhoAmIDto(
                tenantContext.TenantSlug,
                tenantContext.AuthMode,
                tenantContext.ApiKeyPrefix,
                tenantContext.Scopes.OrderBy(s => s, StringComparer.Ordinal).ToList());
            return Results.Ok(payload);
        })
        .WithName("WhoAmI")
        .Produces<WhoAmIDto>(StatusCodes.Status200OK);

        // Multi-turn tenant-isolated chat sessions
        var sessions = group.MapGroup("/sessions").WithTags("Chat Sessions");

        sessions.MapPost("/", async (
            CreateSessionRequest request,
            IChatSessionService chatService,
            CancellationToken ct) =>
        {
            var created = await chatService.CreateSessionAsync(request, ct);
            return Results.Created($"/api/v1/sessions/{created.Id}", created);
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("CreateChatSession");

        sessions.MapGet("/", async (IChatSessionService chatService, CancellationToken ct) =>
            Results.Ok(await chatService.ListSessionsAsync(ct)))
        .RequireScope(TenantScopes.QueryRun)
        .WithName("ListChatSessions");

        sessions.MapGet("/{id:guid}", async (Guid id, IChatSessionService chatService, CancellationToken ct) =>
        {
            var detail = await chatService.GetSessionAsync(id, ct);
            return detail is not null ? Results.Ok(detail) : Results.NotFound();
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("GetChatSession");

        sessions.MapPost("/{id:guid}/messages", async (
            Guid id,
            SendSessionMessageRequest request,
            IChatSessionService chatService,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Message))
            {
                return Results.BadRequest(new { title = "Message cannot be empty." });
            }

            var reply = await chatService.SendMessageAsync(id, request, ct);
            return reply is not null ? Results.Ok(reply) : Results.NotFound();
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("SendChatMessage");

        sessions.MapDelete("/{id:guid}", async (Guid id, IChatSessionService chatService, CancellationToken ct) =>
        {
            bool deleted = await chatService.DeleteSessionAsync(id, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("DeleteChatSession");

        // Tenant administration endpoints
        var admin = group.MapGroup("/admin/tenants").WithTags("Tenant Admin");

        admin.MapPost("/", async (
            CreateTenantAdminRequest request,
            IValidator<CreateTenantAdminRequest> validator,
            ITenantAdminService adminService,
            CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(request, ct);
            try
            {
                var created = await adminService.CreateTenantAsync(request, ct);
                return Results.Created($"/api/v1/admin/tenants/{created.Slug}", created);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { status = 409, title = "Tenant already exists", detail = ex.Message });
            }
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("AdminCreateTenant");

        admin.MapPatch("/{slug}/quota", async (
            string slug,
            UpdateTenantQuotaRequest request,
            IValidator<UpdateTenantQuotaRequest> validator,
            ITenantAdminService adminService,
            CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(request, ct);
            var updated = await adminService.UpdateQuotaAsync(slug, request, ct);
            return updated is not null ? Results.Ok(updated) : Results.NotFound();
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("AdminUpdateTenantQuota");

        admin.MapGet("/export.csv", async (ITenantAdminService adminService, CancellationToken ct) =>
        {
            string csv = await adminService.ExportUsageCsvAsync(ct);
            return Results.Text(csv, "text/csv; charset=utf-8");
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("AdminExportUsageCsv");

        // Self-service tenant API key lifecycle
        var keys = group.MapGroup("/keys").WithTags("API Keys");

        keys.MapGet("/", async (IApiKeyManagementService keyService, CancellationToken ct) =>
            Results.Ok(await keyService.ListKeysAsync(ct)))
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("ListApiKeys");

        keys.MapPost("/", async (CreateApiKeyRequest request, IApiKeyManagementService keyService, CancellationToken ct) =>
        {
            try
            {
                var created = await keyService.CreateKeyAsync(request, ct);
                return Results.Created($"/api/v1/keys/{created.Key.Id}", created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { status = 400, title = "Invalid API key request", detail = ex.Message });
            }
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("CreateApiKey");

        keys.MapPost("/{id:guid}/rotate", async (Guid id, IApiKeyManagementService keyService, CancellationToken ct) =>
        {
            var rotated = await keyService.RotateKeyAsync(id, ct);
            return rotated is not null ? Results.Ok(rotated) : Results.NotFound();
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("RotateApiKey");

        keys.MapDelete("/{id:guid}", async (Guid id, IApiKeyManagementService keyService, CancellationToken ct) =>
        {
            bool revoked = await keyService.RevokeKeyAsync(id, ct);
            return revoked ? Results.NoContent() : Results.NotFound();
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("RevokeApiKey");

        // Tenant outbound webhooks
        var webhooks = group.MapGroup("/webhooks").WithTags("Webhooks");

        webhooks.MapGet("/", async (IWebhookService webhookService, CancellationToken ct) =>
            Results.Ok(await webhookService.ListWebhooksAsync(ct)))
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("ListWebhooks");

        webhooks.MapPost("/", async (CreateWebhookRequest request, IWebhookService webhookService, CancellationToken ct) =>
        {
            try
            {
                var created = await webhookService.CreateWebhookAsync(request, ct);
                return Results.Created($"/api/v1/webhooks/{created.Webhook.Id}", created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { status = 400, title = "Invalid webhook request", detail = ex.Message });
            }
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("CreateWebhook");

        webhooks.MapDelete("/{id:guid}", async (Guid id, IWebhookService webhookService, CancellationToken ct) =>
        {
            bool deleted = await webhookService.DeleteWebhookAsync(id, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("DeleteWebhook");

        webhooks.MapPost("/{id:guid}/test", async (Guid id, IWebhookService webhookService, CancellationToken ct) =>
        {
            var result = await webhookService.SendTestPingAsync(id, ct);
            return result is not null ? Results.Ok(result) : Results.NotFound();
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("TestWebhookPing")
        .Produces<WebhookTestResultDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        // Governance PII dry-run scanner
        group.MapPost("/governance/scan-pii", (PiiScanRequest request, IPiiRedactor redactor) =>
        {
            var res = redactor.Redact(request.Text ?? string.Empty);
            var dto = new PiiScanResponse(
                res.HadRedactions,
                res.TotalRedactions,
                res.Findings.Select(f => new PiiCategoryCountDto(f.Category, f.Count)).ToList(),
                res.RedactedText);
            return Results.Ok(dto);
        })
        .RequireScope(TenantScopes.DocumentsRead)
        .WithTags("Governance")
        .WithName("ScanPii");

        // Parameterized prompt templates per tenant
        var templates = group.MapGroup("/templates").WithTags("Prompt Templates");

        templates.MapGet("/", async (IPromptTemplateService templateService, CancellationToken ct) =>
            Results.Ok(await templateService.ListTemplatesAsync(ct)))
        .RequireScope(TenantScopes.QueryRun)
        .WithName("ListPromptTemplates");

        templates.MapPost("/", async (CreatePromptTemplateRequest request, IPromptTemplateService templateService, CancellationToken ct) =>
        {
            try
            {
                var created = await templateService.CreateTemplateAsync(request, ct);
                return Results.Created($"/api/v1/templates/{created.Id}", created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { status = 400, title = "Invalid prompt template", detail = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { status = 409, title = "Template already exists", detail = ex.Message });
            }
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .WithName("CreatePromptTemplate");

        templates.MapDelete("/{id:guid}", async (Guid id, IPromptTemplateService templateService, CancellationToken ct) =>
        {
            bool deleted = await templateService.DeleteTemplateAsync(id, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireScope(TenantScopes.DocumentsWrite)
        .WithName("DeletePromptTemplate");

        templates.MapPost("/{id:guid}/execute", async (
            Guid id,
            ExecutePromptTemplateRequest request,
            IPromptTemplateService templateService,
            CancellationToken ct) =>
        {
            try
            {
                var response = await templateService.ExecuteTemplateAsync(id, request, ct);
                return response is not null ? Results.Ok(response) : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { status = 400, title = "Missing template variables", detail = ex.Message });
            }
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("ExecutePromptTemplate");

        // RAG answer quality feedback loop
        var feedback = group.MapGroup("/feedback").WithTags("Query Feedback");

        feedback.MapPost("/", async (SubmitQueryFeedbackRequest request, IQueryFeedbackService feedbackService, CancellationToken ct) =>
        {
            try
            {
                var created = await feedbackService.SubmitFeedbackAsync(request, ct);
                return created is not null ? Results.Created($"/api/v1/feedback/{created.Id}", created) : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { status = 400, title = "Invalid feedback rating", detail = ex.Message });
            }
        })
        .RequireScope(TenantScopes.QueryRun)
        .WithName("SubmitQueryFeedback");

        feedback.MapGet("/summary", async (IQueryFeedbackService feedbackService, CancellationToken ct) =>
            Results.Ok(await feedbackService.GetFeedbackSummaryAsync(ct)))
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("GetFeedbackSummary");

        group.MapGet("/analytics/rag-quality", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            IQueryFeedbackService feedbackService,
            CancellationToken ct) =>
        {
            var report = await feedbackService.GetRagQualityAnalyticsAsync(from, to, ct);
            return Results.Ok(report);
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithTags("RAG Quality Analytics")
        .WithName("GetRagQualityAnalytics")
        .Produces<RagQualityAnalyticsDto>(StatusCodes.Status200OK);

        return group;
    }

    private static async Task WriteSseEventAsync(HttpResponse response, string eventName, object payload, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(payload, SseJsonOptions);
        await response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }
}

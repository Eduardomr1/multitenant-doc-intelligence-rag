using DocIntel.Api.Security;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Security;
using FluentValidation;

namespace DocIntel.Api.Endpoints;

public static class RagEndpoints
{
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
        .Produces(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/documents", async (
            IRagService ragService,
            CancellationToken ct) =>
        {
            var docs = await ragService.ListDocumentsAsync(ct);
            return Results.Ok(docs);
        })
        .RequireScope(TenantScopes.DocumentsRead)
        .WithName("ListDocuments")
        .Produces<IReadOnlyList<DocumentSummaryDto>>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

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
        .Produces(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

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
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/tenants/usage", async (
            IRagService ragService,
            CancellationToken ct) =>
        {
            var usage = await ragService.GetTenantUsageAsync(ct);
            return Results.Ok(usage);
        })
        .RequireScope(TenantScopes.AdminUsage)
        .WithName("GetTenantUsage")
        .Produces<TenantUsageDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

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
        .Produces<PagedAuditResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);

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
        .Produces<WhoAmIDto>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        return group;
    }
}

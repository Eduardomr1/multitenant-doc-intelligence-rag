using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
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
            IValidator<IngestDocumentRequest> validator,
            IRagService ragService,
            CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(request, ct);
            var created = await ragService.IngestDocumentAsync(request, ct);
            return Results.Created($"/api/v1/documents/{created.Id}", created);
        })
        .WithName("IngestDocument")
        .Produces<DocumentSummaryDto>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/documents", async (
            IRagService ragService,
            CancellationToken ct) =>
        {
            var docs = await ragService.ListDocumentsAsync(ct);
            return Results.Ok(docs);
        })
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
        .WithName("DeleteDocument")
        .Produces(StatusCodes.Status204NoContent)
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
        .WithName("QueryDocuments")
        .Produces<QueryResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/tenants/usage", async (
            IRagService ragService,
            CancellationToken ct) =>
        {
            var usage = await ragService.GetTenantUsageAsync(ct);
            return Results.Ok(usage);
        })
        .WithName("GetTenantUsage")
        .Produces<TenantUsageDto>(StatusCodes.Status200OK);

        return group;
    }
}

using DocIntel.Application.Abstractions;
using DocIntel.Infrastructure.Telemetry;
using Microsoft.AspNetCore.Mvc;

namespace DocIntel.Api.Security;

public sealed class ScopeEndpointFilter : IEndpointFilter
{
    private readonly string _requiredScope;

    public ScopeEndpointFilter(string requiredScope)
    {
        _requiredScope = requiredScope;
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var tenantContext = context.HttpContext.RequestServices.GetRequiredService<ITenantContext>();
        if (tenantContext.HasScope(_requiredScope))
        {
            return await next(context);
        }

        var metrics = context.HttpContext.RequestServices.GetRequiredService<DocIntelMetrics>();
        metrics.RecordAuthFailure("insufficient_scope");

        var auditLogger = context.HttpContext.RequestServices.GetRequiredService<IAuditLogger>();
        await auditLogger.RecordAsync(
            "auth.scope_denied",
            "Denied",
            context.HttpContext.Request.Path.Value,
            new { requiredScope = _requiredScope },
            context.HttpContext.RequestAborted);

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Insufficient API key scope",
            Detail = $"This endpoint requires scope '{_requiredScope}'.",
            Type = "https://httpstatuses.com/403",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["requiredScope"] = _requiredScope;
        problem.Extensions["tenantSlug"] = tenantContext.TenantSlug;

        return Results.Json(problem, statusCode: StatusCodes.Status403Forbidden, contentType: "application/problem+json");
    }
}

public static class ScopeEndpointExtensions
{
    public static RouteHandlerBuilder RequireScope(this RouteHandlerBuilder builder, string scope) =>
        builder.AddEndpointFilter(new ScopeEndpointFilter(scope));
}

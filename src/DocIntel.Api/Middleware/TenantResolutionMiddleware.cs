using DocIntel.Infrastructure.MultiTenancy;
using DocIntel.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Api.Middleware;

public sealed class TenantResolutionMiddleware
{
    public const string TenantHeaderName = "X-Tenant-Id";
    private readonly RequestDelegate _next;

    public TenantResolutionMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        DocIntelDbContext db,
        MutableTenantContext tenantContext)
    {
        if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        if (!context.Request.Headers.TryGetValue(TenantHeaderName, out var headerValues) ||
            string.IsNullOrWhiteSpace(headerValues.FirstOrDefault()))
        {
            await WriteProblemAsync(
                context,
                StatusCodes.Status400BadRequest,
                "Missing tenant header",
                $"Header '{TenantHeaderName}' is required for all /api requests.");
            return;
        }

        string slug = headerValues.First()!.Trim().ToLowerInvariant();
        var tenant = await db.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Slug == slug, context.RequestAborted);

        if (tenant is null)
        {
            await WriteProblemAsync(
                context,
                StatusCodes.Status404NotFound,
                "Tenant not found",
                $"No tenant exists with identifier '{slug}'.");
            return;
        }

        tenantContext.SetTenant(tenant.Id, tenant.Slug);
        await _next(context);
    }

    private static async Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
        string title,
        string detail)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = $"https://httpstatuses.com/{statusCode}",
            Instance = context.Request.Path
        };
        await context.Response.WriteAsJsonAsync(problem, context.RequestAborted);
    }
}

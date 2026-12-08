using DocIntel.Api.Security;
using DocIntel.Application.Security;
using DocIntel.Domain.Security;
using DocIntel.Infrastructure.MultiTenancy;
using DocIntel.Infrastructure.Persistence;
using DocIntel.Infrastructure.Telemetry;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Api.Middleware;

public sealed class TenantResolutionMiddleware
{
    public const string TenantHeaderName = "X-Tenant-Id";
    public const string ApiKeyHeaderName = "X-Api-Key";
    private readonly RequestDelegate _next;

    public TenantResolutionMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        DocIntelDbContext db,
        MutableTenantContext tenantContext,
        TenantAuthOptions authOptions,
        DocIntelMetrics metrics)
    {
        if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        string? rawApiKey = ExtractApiKey(context.Request);
        if (!string.IsNullOrWhiteSpace(rawApiKey))
        {
            await HandleApiKeyAuthAsync(context, db, tenantContext, metrics, rawApiKey);
            return;
        }

        if (!authOptions.AllowHeaderTenantFallback)
        {
            metrics.RecordAuthFailure("missing_api_key");
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "API key required",
                $"Provide a valid tenant API key via '{ApiKeyHeaderName}' or 'Authorization: Bearer <key>'.");
            return;
        }

        if (!context.Request.Headers.TryGetValue(TenantHeaderName, out var headerValues) ||
            string.IsNullOrWhiteSpace(headerValues.FirstOrDefault()))
        {
            metrics.RecordAuthFailure("missing_tenant_header");
            await WriteProblemAsync(
                context,
                StatusCodes.Status400BadRequest,
                "Missing tenant header",
                $"Header '{TenantHeaderName}' or '{ApiKeyHeaderName}' is required for all /api requests.");
            return;
        }

        string slug = headerValues.First()!.Trim().ToLowerInvariant();
        var tenant = await db.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Slug == slug, context.RequestAborted);

        if (tenant is null)
        {
            metrics.RecordAuthFailure("unknown_tenant");
            await WriteProblemAsync(
                context,
                StatusCodes.Status404NotFound,
                "Tenant not found",
                $"No tenant exists with identifier '{slug}'.");
            return;
        }

        tenantContext.SetTenant(tenant.Id, tenant.Slug, "header-fallback", TenantScopes.All);
        await _next(context);
    }

    private async Task HandleApiKeyAuthAsync(
        HttpContext context,
        DocIntelDbContext db,
        MutableTenantContext tenantContext,
        DocIntelMetrics metrics,
        string rawApiKey)
    {
        string computedHash = ApiKeyHasher.ComputeHash(rawApiKey);
        var keyEntity = await db.TenantApiKeys
            .IgnoreQueryFilters()
            .Include(k => k.Tenant)
            .FirstOrDefaultAsync(k => k.KeyHash == computedHash, context.RequestAborted);

        if (keyEntity is null || keyEntity.Tenant is null || !ApiKeyHasher.VerifyConstantTime(rawApiKey, keyEntity.KeyHash))
        {
            metrics.RecordAuthFailure("invalid_key");
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Invalid API key",
                "The supplied API key is invalid.");
            return;
        }

        if (!keyEntity.IsActive)
        {
            metrics.RecordAuthFailure("revoked_key");
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Revoked API key",
                "The supplied API key has been revoked.");
            return;
        }

        var utcNow = DateTimeOffset.UtcNow;
        if (keyEntity.IsExpired(utcNow))
        {
            metrics.RecordAuthFailure("expired_key");
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Expired API key",
                "The supplied API key has expired.");
            return;
        }

        // Prevent cross-tenant spoofing if X-Tenant-Id is also supplied alongside X-Api-Key
        if (context.Request.Headers.TryGetValue(TenantHeaderName, out var headerTenantValues))
        {
            string? requestedSlug = headerTenantValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(requestedSlug) &&
                !string.Equals(requestedSlug, keyEntity.Tenant.Slug, StringComparison.OrdinalIgnoreCase))
            {
                metrics.RecordAuthFailure("tenant_mismatch");
                await WriteProblemAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "Tenant header mismatch",
                    $"API key belongs to tenant '{keyEntity.Tenant.Slug}', not '{requestedSlug}'.");
                return;
            }
        }

        keyEntity.LastUsedAt = utcNow;
        await db.SaveChangesAsync(context.RequestAborted);

        var scopes = TenantScopes.Parse(keyEntity.Scopes);
        tenantContext.SetTenant(
            keyEntity.TenantId,
            keyEntity.Tenant.Slug,
            "api-key",
            scopes,
            keyEntity.KeyPrefix);

        await _next(context);
    }

    private static string? ExtractApiKey(HttpRequest request)
    {
        if (request.Headers.TryGetValue(ApiKeyHeaderName, out var apiKeyValues))
        {
            string? val = apiKeyValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val;
            }
        }

        if (request.Headers.TryGetValue("Authorization", out var authValues))
        {
            string? auth = authValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(auth) &&
                auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return auth["Bearer ".Length..].Trim();
            }
        }

        return null;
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

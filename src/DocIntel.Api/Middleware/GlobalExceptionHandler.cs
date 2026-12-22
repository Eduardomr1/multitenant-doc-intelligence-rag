using DocIntel.Domain.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace DocIntel.Api.Middleware;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        switch (exception)
        {
            case QuotaExceededException quotaEx:
                _logger.LogWarning(
                    "Quota exceeded for tenant {TenantSlug}: {CurrentUsage}/{MonthlyLimit}",
                    quotaEx.TenantSlug,
                    quotaEx.CurrentUsage,
                    quotaEx.MonthlyLimit);

                httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                httpContext.Response.Headers.RetryAfter = "3600";
                var quotaProblem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Monthly token quota exceeded",
                    Detail = quotaEx.Message,
                    Type = "https://httpstatuses.com/429",
                    Instance = httpContext.Request.Path
                };
                quotaProblem.Extensions["tenantSlug"] = quotaEx.TenantSlug;
                quotaProblem.Extensions["monthlyLimit"] = quotaEx.MonthlyLimit;
                quotaProblem.Extensions["currentUsage"] = quotaEx.CurrentUsage;
                quotaProblem.Extensions["requestedTokens"] = quotaEx.RequestedTokens;

                await httpContext.Response.WriteAsJsonAsync(quotaProblem, cancellationToken);
                return true;

            case DuplicateDocumentException dupEx:
                _logger.LogInformation(
                    "Duplicate document rejected for tenant {TenantSlug}: existing {DocumentId}",
                    dupEx.TenantSlug,
                    dupEx.ExistingDocumentId);

                httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
                var dupProblem = new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Duplicate document content",
                    Detail = dupEx.Message,
                    Type = "https://httpstatuses.com/409",
                    Instance = httpContext.Request.Path
                };
                dupProblem.Extensions["tenantSlug"] = dupEx.TenantSlug;
                dupProblem.Extensions["existingDocumentId"] = dupEx.ExistingDocumentId;
                dupProblem.Extensions["contentHash"] = dupEx.ContentHash;

                await httpContext.Response.WriteAsJsonAsync(dupProblem, cancellationToken);
                return true;

            case UnsafePromptException unsafeEx:
                _logger.LogWarning(
                    "Unsafe prompt blocked for tenant {TenantSlug}: rules={Rules}",
                    unsafeEx.TenantSlug,
                    string.Join(",", unsafeEx.MatchedRules));

                httpContext.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                var unsafeProblem = new ProblemDetails
                {
                    Status = StatusCodes.Status422UnprocessableEntity,
                    Title = "Query blocked by prompt safety policy",
                    Detail = unsafeEx.Message,
                    Type = "https://httpstatuses.com/422",
                    Instance = httpContext.Request.Path
                };
                unsafeProblem.Extensions["tenantSlug"] = unsafeEx.TenantSlug;
                unsafeProblem.Extensions["matchedRules"] = unsafeEx.MatchedRules;
                unsafeProblem.Extensions["riskScore"] = unsafeEx.RiskScore;

                await httpContext.Response.WriteAsJsonAsync(unsafeProblem, cancellationToken);
                return true;

            case ValidationException valEx:
                httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                var errors = valEx.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

                var valProblem = new ValidationProblemDetails(errors)
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation failed",
                    Type = "https://httpstatuses.com/400",
                    Instance = httpContext.Request.Path
                };
                await httpContext.Response.WriteAsJsonAsync(valProblem, cancellationToken);
                return true;

            default:
                _logger.LogError(exception, "Unhandled exception processing {Path}", httpContext.Request.Path);
                httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
                var serverProblem = new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "Internal server error",
                    Detail = "An unexpected error occurred while processing the request.",
                    Type = "https://httpstatuses.com/500",
                    Instance = httpContext.Request.Path
                };
                await httpContext.Response.WriteAsJsonAsync(serverProblem, cancellationToken);
                return true;
        }
    }
}

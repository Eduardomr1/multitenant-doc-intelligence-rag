using System.Threading.RateLimiting;
using DocIntel.Api.Endpoints;
using DocIntel.Api.Middleware;
using DocIntel.Api.Security;
using DocIntel.Api.Workers;
using DocIntel.Application.Validators;
using DocIntel.Infrastructure;
using DocIntel.Infrastructure.Telemetry;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

var authSection = builder.Configuration.GetSection(TenantAuthOptions.SectionName);
var tenantAuthOptions = new TenantAuthOptions
{
    AllowHeaderTenantFallback = !bool.TryParse(authSection["AllowHeaderTenantFallback"], out var fallback) || fallback
};
builder.Services.AddSingleton(tenantAuthOptions);

int defaultPermitLimit = int.TryParse(builder.Configuration["RateLimiting:RequestsPerMinute"], out var rpm) ? rpm : 120;

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        context.HttpContext.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Rate limit exceeded",
            Detail = "Too many requests for the current tenant. Please retry after 60 seconds.",
            Type = "https://httpstatuses.com/429",
            Instance = context.HttpContext.Request.Path
        };
        await context.HttpContext.Response.WriteAsJsonAsync(problem, ct);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (!httpContext.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            return RateLimitPartition.GetNoLimiter("non-api");
        }

        string partitionKey =
            httpContext.Request.Headers[TenantResolutionMiddleware.ApiKeyHeaderName].FirstOrDefault() ??
            httpContext.Request.Headers[TenantResolutionMiddleware.TenantHeaderName].FirstOrDefault() ??
            httpContext.Connection.RemoteIpAddress?.ToString() ??
            "anonymous";

        return RateLimitPartition.GetSlidingWindowLimiter(partitionKey, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = defaultPermitLimit,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 4,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
});

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddValidatorsFromAssemblyContaining<IngestDocumentRequestValidator>();
builder.Services.AddDocIntelInfrastructure(builder.Configuration);
builder.Services.AddHostedService<DocumentIngestionWorker>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "DocIntel Multi-Tenant RAG API",
        Version = "v2.0",
        Description = "Multi-tenant document intelligence platform with API key RBAC, async ingestion, SSE streaming, chat sessions, and hybrid BM25 + vector RRF retrieval."
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Description = "Tenant API Key via X-Api-Key header (e.g. di_alpha_full_dev_key_2026)",
        In = ParameterLocation.Header,
        Name = TenantResolutionMiddleware.ApiKeyHeaderName,
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendCors", policy =>
    {
        policy
            .AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddOpenTelemetry()
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation()
            .AddSource(DocIntelTracing.SourceName);
    })
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()
            .AddMeter(DocIntelMetrics.MeterName)
            .AddPrometheusExporter();
    });

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("FrontendCors");
app.UseRateLimiter();
app.UseMiddleware<TenantResolutionMiddleware>();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "DocIntel.Api", version = "2.0.0" }))
    .WithTags("Health");

app.MapPrometheusScrapingEndpoint("/metrics");
app.MapRagEndpoints();

app.Run();

public partial class Program { }

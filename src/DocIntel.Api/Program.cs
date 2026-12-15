using DocIntel.Api.Endpoints;
using DocIntel.Api.Middleware;
using DocIntel.Api.Security;
using DocIntel.Api.Workers;
using DocIntel.Application.Validators;
using DocIntel.Infrastructure;
using DocIntel.Infrastructure.Telemetry;
using FluentValidation;
using Microsoft.OpenApi.Models;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);

var authSection = builder.Configuration.GetSection(TenantAuthOptions.SectionName);
var tenantAuthOptions = new TenantAuthOptions
{
    AllowHeaderTenantFallback = !bool.TryParse(authSection["AllowHeaderTenantFallback"], out var fallback) || fallback
};
builder.Services.AddSingleton(tenantAuthOptions);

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
        Version = "v1",
        Description = "Multi-tenant document intelligence platform with API key RBAC and hybrid BM25 + vector RRF retrieval."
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
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()
            .AddMeter(DocIntelMetrics.MeterName)
            .AddPrometheusExporter();
    });

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("FrontendCors");
app.UseMiddleware<TenantResolutionMiddleware>();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "DocIntel.Api" }))
    .WithTags("Health");

app.MapPrometheusScrapingEndpoint("/metrics");
app.MapRagEndpoints();

app.Run();

public partial class Program { }

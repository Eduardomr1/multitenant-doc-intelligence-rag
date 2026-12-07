using DocIntel.Api.Endpoints;
using DocIntel.Api.Middleware;
using DocIntel.Application.Validators;
using DocIntel.Infrastructure;
using DocIntel.Infrastructure.Telemetry;
using FluentValidation;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddValidatorsFromAssemblyContaining<IngestDocumentRequestValidator>();
builder.Services.AddDocIntelInfrastructure(builder.Configuration);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "DocIntel Multi-Tenant RAG API",
        Version = "v1",
        Description = "Multi-tenant document intelligence platform with hybrid BM25 + vector RRF retrieval."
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

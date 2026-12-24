using DocIntel.Application.Abstractions;
using DocIntel.Application.Parsers;
using DocIntel.Application.Rag;
using DocIntel.Application.Security;
using DocIntel.Infrastructure.Caching;
using DocIntel.Infrastructure.Embeddings;
using DocIntel.Infrastructure.Ingestion;
using DocIntel.Infrastructure.MultiTenancy;
using DocIntel.Infrastructure.Persistence;
using DocIntel.Infrastructure.Rag;
using DocIntel.Infrastructure.Services;
using DocIntel.Infrastructure.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DocIntel.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddDocIntelInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=DocIntelDb;Trusted_Connection=True;TrustServerCertificate=True;";

        services.AddDbContext<DocIntelDbContext>(options =>
            options.UseSqlServer(connectionString));

        services.AddScoped<MutableTenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<MutableTenantContext>());
        services.AddSingleton<IDocumentParser>(_ => new CompositeDocumentParser());
        services.AddSingleton<IPiiRedactor, RegexPiiRedactor>();
        services.AddSingleton<ISemanticChunker, SemanticChunker>();
        services.AddSingleton<IQueryExpander, DomainQueryExpander>();
        services.AddSingleton<IReranker, HeuristicReranker>();
        services.AddSingleton<ITenantCache, InMemoryTenantCache>();
        services.AddSingleton<IIngestionQueue, ChannelIngestionQueue>();
        services.AddSingleton<HttpClient>();
        services.AddSingleton<DocIntelMetrics>();

        var embSection = configuration.GetSection(EmbeddingOptions.SectionName);
        var embOptions = new EmbeddingOptions
        {
            Provider = embSection["Provider"] ?? "Local",
            Endpoint = embSection["Endpoint"],
            ApiKey = embSection["ApiKey"],
            Model = embSection["Model"] ?? "text-embedding-3-small",
            Dimensions = int.TryParse(embSection["Dimensions"], out var dims) ? dims : 256
        };
        services.AddSingleton(embOptions);

        if (string.Equals(embOptions.Provider, "OpenAI", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(embOptions.Provider, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IEmbeddingProvider, HttpEmbeddingProvider>();
        }
        else
        {
            services.AddSingleton<IEmbeddingProvider, DeterministicEmbeddingProvider>();
        }

        var synSection = configuration.GetSection(SynthesisOptions.SectionName);
        var synOptions = new SynthesisOptions
        {
            Provider = synSection["Provider"] ?? "Local",
            Endpoint = synSection["Endpoint"],
            ApiKey = synSection["ApiKey"],
            Model = synSection["Model"] ?? "gpt-4o-mini"
        };
        services.AddSingleton(synOptions);

        if (string.Equals(synOptions.Provider, "OpenAI", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(synOptions.Provider, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<ExtractiveAnswerSynthesizer>();
            services.AddSingleton<IAnswerSynthesizer, HttpAnswerSynthesizer>();
        }
        else
        {
            services.AddSingleton<IAnswerSynthesizer, ExtractiveAnswerSynthesizer>();
        }

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<IApiKeyManagementService, ApiKeyManagementService>();
        services.AddScoped<IWebhookService, WebhookService>();
        services.AddScoped<IRagService, RagService>();
        services.AddScoped<IChatSessionService, ChatSessionService>();
        services.AddScoped<ITenantAdminService, TenantAdminService>();
        services.AddScoped<IPromptTemplateService, PromptTemplateService>();
        services.AddScoped<IQueryFeedbackService, QueryFeedbackService>();
        return services;
    }
}

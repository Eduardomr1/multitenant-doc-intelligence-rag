using DocIntel.Application.Abstractions;
using DocIntel.Application.Rag;
using DocIntel.Infrastructure.Embeddings;
using DocIntel.Infrastructure.Ingestion;
using DocIntel.Infrastructure.MultiTenancy;
using DocIntel.Infrastructure.Persistence;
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
        services.AddSingleton<ISemanticChunker, SemanticChunker>();
        services.AddSingleton<IIngestionQueue, ChannelIngestionQueue>();
        services.AddSingleton<DocIntelMetrics>();

        var section = configuration.GetSection(EmbeddingOptions.SectionName);
        var embOptions = new EmbeddingOptions
        {
            Provider = section["Provider"] ?? "Local",
            Endpoint = section["Endpoint"],
            ApiKey = section["ApiKey"],
            Model = section["Model"] ?? "text-embedding-3-small",
            Dimensions = int.TryParse(section["Dimensions"], out var dims) ? dims : 256
        };
        services.AddSingleton(embOptions);

        if (string.Equals(embOptions.Provider, "OpenAI", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(embOptions.Provider, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<HttpClient>();
            services.AddSingleton<IEmbeddingProvider, HttpEmbeddingProvider>();
        }
        else
        {
            services.AddSingleton<IEmbeddingProvider, DeterministicEmbeddingProvider>();
        }

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<IRagService, RagService>();
        return services;
    }
}

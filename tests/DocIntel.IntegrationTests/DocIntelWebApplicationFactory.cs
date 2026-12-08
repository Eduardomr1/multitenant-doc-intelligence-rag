using DocIntel.Api.Security;
using DocIntel.Application.Security;
using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocIntel.IntegrationTests;

public class DocIntelWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AlphaFullApiKey = "di_alpha_full_dev_key_2026";
    public const string AlphaReadOnlyApiKey = "di_alpha_read_dev_key_2026";
    public const string AlphaRevokedApiKey = "di_alpha_revoked_key_2026";
    public const string AlphaExpiredApiKey = "di_alpha_expired_key_2026";
    public const string BetaFullApiKey = "di_beta_full_dev_key_2026";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly bool _allowHeaderFallback;

    public DocIntelWebApplicationFactory() : this(allowHeaderFallback: true)
    {
    }

    protected DocIntelWebApplicationFactory(bool allowHeaderFallback)
    {
        _allowHeaderFallback = allowHeaderFallback;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var toRemove = services
                .Where(d =>
                    d.ServiceType == typeof(DbContextOptions<DocIntelDbContext>) ||
                    d.ServiceType == typeof(Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<DocIntelDbContext>) ||
                    d.ServiceType == typeof(TenantAuthOptions))
                .ToList();

            foreach (var d in toRemove)
            {
                services.Remove(d);
            }

            services.AddSingleton(new TenantAuthOptions
            {
                AllowHeaderTenantFallback = _allowHeaderFallback
            });

            services.AddDbContext<DocIntelDbContext>(options =>
                options.UseSqlite(_connection));
        });
    }

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DocIntelDbContext>();
        await db.Database.EnsureCreatedAsync();

        if (!await db.Tenants.AnyAsync())
        {
            var now = DateTimeOffset.UtcNow;
            var alphaId = Guid.Parse("11111111-1111-1111-1111-111111111111");
            var betaId = Guid.Parse("22222222-2222-2222-2222-222222222222");
            var tightId = Guid.Parse("44444444-4444-4444-4444-444444444444");

            db.Tenants.AddRange(
                new Tenant
                {
                    Id = alphaId,
                    Slug = "tenant-alpha",
                    Name = "Alpha Engineering Labs",
                    MonthlyTokenQuota = 50_000,
                    MonthlyTokensUsed = 0,
                    QuotaResetAt = now.AddMonths(1),
                    CreatedAt = now
                },
                new Tenant
                {
                    Id = betaId,
                    Slug = "tenant-beta",
                    Name = "Beta Financial Systems",
                    MonthlyTokenQuota = 25_000,
                    MonthlyTokensUsed = 0,
                    QuotaResetAt = now.AddMonths(1),
                    CreatedAt = now
                },
                new Tenant
                {
                    Id = tightId,
                    Slug = "tenant-tight",
                    Name = "Tight Quota Sandbox",
                    MonthlyTokenQuota = 10,
                    MonthlyTokensUsed = 0,
                    QuotaResetAt = now.AddMonths(1),
                    CreatedAt = now
                });

            db.TenantApiKeys.AddRange(
                new TenantApiKey
                {
                    Id = Guid.Parse("a1111111-1111-1111-1111-111111111101"),
                    TenantId = alphaId,
                    KeyPrefix = ApiKeyHasher.ExtractPrefix(AlphaFullApiKey),
                    KeyHash = ApiKeyHasher.ComputeHash(AlphaFullApiKey),
                    Label = "Alpha Full Access",
                    Scopes = "documents:read,documents:write,query:run,admin:usage",
                    IsActive = true,
                    CreatedAt = now
                },
                new TenantApiKey
                {
                    Id = Guid.Parse("a1111111-1111-1111-1111-111111111102"),
                    TenantId = alphaId,
                    KeyPrefix = ApiKeyHasher.ExtractPrefix(AlphaReadOnlyApiKey),
                    KeyHash = ApiKeyHasher.ComputeHash(AlphaReadOnlyApiKey),
                    Label = "Alpha Read Only",
                    Scopes = "documents:read,query:run",
                    IsActive = true,
                    CreatedAt = now
                },
                new TenantApiKey
                {
                    Id = Guid.Parse("a1111111-1111-1111-1111-111111111103"),
                    TenantId = alphaId,
                    KeyPrefix = ApiKeyHasher.ExtractPrefix(AlphaRevokedApiKey),
                    KeyHash = ApiKeyHasher.ComputeHash(AlphaRevokedApiKey),
                    Label = "Alpha Revoked",
                    Scopes = "documents:read",
                    IsActive = false,
                    CreatedAt = now
                },
                new TenantApiKey
                {
                    Id = Guid.Parse("a1111111-1111-1111-1111-111111111104"),
                    TenantId = alphaId,
                    KeyPrefix = ApiKeyHasher.ExtractPrefix(AlphaExpiredApiKey),
                    KeyHash = ApiKeyHasher.ComputeHash(AlphaExpiredApiKey),
                    Label = "Alpha Expired",
                    Scopes = "documents:read",
                    IsActive = true,
                    ExpiresAt = now.AddDays(-1),
                    CreatedAt = now.AddDays(-30)
                },
                new TenantApiKey
                {
                    Id = Guid.Parse("b2222222-2222-2222-2222-222222222201"),
                    TenantId = betaId,
                    KeyPrefix = ApiKeyHasher.ExtractPrefix(BetaFullApiKey),
                    KeyHash = ApiKeyHasher.ComputeHash(BetaFullApiKey),
                    Label = "Beta Full Access",
                    Scopes = "documents:read,documents:write,query:run,admin:usage",
                    IsActive = true,
                    CreatedAt = now
                });

            await db.SaveChangesAsync();
        }
    }

    public new async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
        await base.DisposeAsync();
    }
}

public sealed class StrictApiKeyWebApplicationFactory : DocIntelWebApplicationFactory
{
    public StrictApiKeyWebApplicationFactory() : base(allowHeaderFallback: false)
    {
    }
}

using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocIntel.IntegrationTests;

public sealed class DocIntelWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var toRemove = services
                .Where(d =>
                    d.ServiceType == typeof(DbContextOptions<DocIntelDbContext>) ||
                    d.ServiceType == typeof(Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<DocIntelDbContext>))
                .ToList();

            foreach (var d in toRemove)
            {
                services.Remove(d);
            }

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
            db.Tenants.AddRange(
                new Tenant
                {
                    Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    Slug = "tenant-alpha",
                    Name = "Alpha Engineering Labs",
                    MonthlyTokenQuota = 50_000,
                    MonthlyTokensUsed = 0,
                    QuotaResetAt = now.AddMonths(1),
                    CreatedAt = now
                },
                new Tenant
                {
                    Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                    Slug = "tenant-beta",
                    Name = "Beta Financial Systems",
                    MonthlyTokenQuota = 25_000,
                    MonthlyTokensUsed = 0,
                    QuotaResetAt = now.AddMonths(1),
                    CreatedAt = now
                },
                new Tenant
                {
                    Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
                    Slug = "tenant-tight",
                    Name = "Tight Quota Sandbox",
                    MonthlyTokenQuota = 10,
                    MonthlyTokensUsed = 0,
                    QuotaResetAt = now.AddMonths(1),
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

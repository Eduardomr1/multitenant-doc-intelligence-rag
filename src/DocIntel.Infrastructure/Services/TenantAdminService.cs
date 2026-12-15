using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Security;
using DocIntel.Domain.Entities;
using DocIntel.Domain.Security;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class TenantAdminService : ITenantAdminService
{
    private readonly DocIntelDbContext _db;
    private readonly IAuditLogger _auditLogger;

    public TenantAdminService(DocIntelDbContext db, IAuditLogger auditLogger)
    {
        _db = db;
        _auditLogger = auditLogger;
    }

    public async Task<TenantAdminDto> CreateTenantAsync(
        CreateTenantAdminRequest request,
        CancellationToken cancellationToken = default)
    {
        string slug = request.Slug.Trim().ToLowerInvariant();
        bool exists = await _db.Tenants.AnyAsync(t => t.Slug == slug, cancellationToken);
        if (exists)
        {
            throw new InvalidOperationException($"Tenant '{slug}' already exists.");
        }

        var now = DateTimeOffset.UtcNow;
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Slug = slug,
            Name = request.Name.Trim(),
            MonthlyTokenQuota = request.MonthlyTokenQuota,
            MonthlyTokensUsed = 0,
            QuotaResetAt = now.AddMonths(1),
            CreatedAt = now
        };

        string rawKey = $"di_{slug.Replace('-', '_')}_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}";
        var initialKey = new TenantApiKey
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            KeyPrefix = ApiKeyHasher.ExtractPrefix(rawKey),
            KeyHash = ApiKeyHasher.ComputeHash(rawKey),
            Label = "Initial Provisioned Key",
            Scopes = string.Join(",", TenantScopes.All),
            IsActive = true,
            CreatedAt = now
        };

        _db.Tenants.Add(tenant);
        _db.TenantApiKeys.Add(initialKey);
        await _db.SaveChangesAsync(cancellationToken);

        await _auditLogger.RecordAsync(
            "tenant.created",
            "Success",
            tenant.Id.ToString(),
            new { tenant.Slug, tenant.MonthlyTokenQuota },
            cancellationToken);

        return new TenantAdminDto(
            tenant.Id,
            tenant.Slug,
            tenant.Name,
            tenant.MonthlyTokenQuota,
            tenant.MonthlyTokensUsed,
            tenant.QuotaResetAt,
            rawKey);
    }

    public async Task<TenantAdminDto?> UpdateQuotaAsync(
        string tenantSlug,
        UpdateTenantQuotaRequest request,
        CancellationToken cancellationToken = default)
    {
        string normalized = tenantSlug.Trim().ToLowerInvariant();
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Slug == normalized, cancellationToken);
        if (tenant is null)
        {
            return null;
        }

        tenant.MonthlyTokenQuota = request.MonthlyTokenQuota;
        if (request.ResetCurrentUsage)
        {
            tenant.MonthlyTokensUsed = 0;
            tenant.QuotaResetAt = DateTimeOffset.UtcNow.AddMonths(1);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _auditLogger.RecordAsync(
            "tenant.quota_updated",
            "Success",
            tenant.Id.ToString(),
            new { tenant.Slug, tenant.MonthlyTokenQuota, request.ResetCurrentUsage },
            cancellationToken);

        return new TenantAdminDto(
            tenant.Id,
            tenant.Slug,
            tenant.Name,
            tenant.MonthlyTokenQuota,
            tenant.MonthlyTokensUsed,
            tenant.QuotaResetAt);
    }

    public async Task<string> ExportUsageCsvAsync(CancellationToken cancellationToken = default)
    {
        var tenants = await _db.Tenants
            .AsNoTracking()
            .OrderBy(t => t.Slug)
            .ToListAsync(cancellationToken);

        var sb = new StringBuilder();
        sb.AppendLine("TenantSlug,TenantName,MonthlyTokenQuota,MonthlyTokensUsed,RemainingTokens,QuotaResetAt");
        foreach (var t in tenants)
        {
            long remaining = Math.Max(0, t.MonthlyTokenQuota - t.MonthlyTokensUsed);
            string safeName = t.Name.Replace("\"", "\"\"");
            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{t.Slug},\"{safeName}\",{t.MonthlyTokenQuota},{t.MonthlyTokensUsed},{remaining},{t.QuotaResetAt:O}"));
        }

        return sb.ToString();
    }
}

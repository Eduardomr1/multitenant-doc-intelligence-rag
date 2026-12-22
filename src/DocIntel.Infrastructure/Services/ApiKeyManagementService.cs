using System.Security.Cryptography;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Security;
using DocIntel.Domain.Entities;
using DocIntel.Domain.Security;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class ApiKeyManagementService : IApiKeyManagementService
{
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IAuditLogger _auditLogger;

    public ApiKeyManagementService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        IAuditLogger auditLogger)
    {
        _db = db;
        _tenantContext = tenantContext;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<ApiKeySummaryDto>> ListKeysAsync(CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var keys = await _db.TenantApiKeys
            .AsNoTracking()
            .ToListAsync(ct);

        return keys
            .OrderByDescending(k => k.CreatedAt)
            .Select(MapSummary)
            .ToList();
    }

    public async Task<CreatedApiKeyDto> CreateKeyAsync(CreateApiKeyRequest request, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var validScopes = NormalizeScopes(request.Scopes);
        if (validScopes.Count == 0)
        {
            throw new ArgumentException("At least one valid scope is required.", nameof(request));
        }

        var now = DateTimeOffset.UtcNow;
        string rawKey = GenerateRawKey(_tenantContext.TenantSlug);
        var entity = new TenantApiKey
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            KeyPrefix = ApiKeyHasher.ExtractPrefix(rawKey),
            KeyHash = ApiKeyHasher.ComputeHash(rawKey),
            Label = string.IsNullOrWhiteSpace(request.Label) ? "API Key" : request.Label.Trim(),
            Scopes = string.Join(",", validScopes),
            IsActive = true,
            ExpiresAt = request.ExpiresInDays is > 0 ? now.AddDays(request.ExpiresInDays.Value) : null,
            CreatedAt = now
        };

        _db.TenantApiKeys.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "apikey.created",
            "Success",
            entity.Id.ToString(),
            new { entity.KeyPrefix, entity.Label, Scopes = validScopes },
            ct);

        return new CreatedApiKeyDto(MapSummary(entity), rawKey);
    }

    public async Task<CreatedApiKeyDto?> RotateKeyAsync(Guid keyId, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var existing = await _db.TenantApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, ct);
        if (existing is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        existing.IsActive = false;

        string rawKey = GenerateRawKey(_tenantContext.TenantSlug);
        var replacement = new TenantApiKey
        {
            Id = Guid.NewGuid(),
            TenantId = existing.TenantId,
            KeyPrefix = ApiKeyHasher.ExtractPrefix(rawKey),
            KeyHash = ApiKeyHasher.ComputeHash(rawKey),
            Label = existing.Label,
            Scopes = existing.Scopes,
            IsActive = true,
            ExpiresAt = existing.ExpiresAt,
            CreatedAt = now
        };

        _db.TenantApiKeys.Add(replacement);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "apikey.rotated",
            "Success",
            replacement.Id.ToString(),
            new { PreviousKeyId = existing.Id, PreviousPrefix = existing.KeyPrefix, NewPrefix = replacement.KeyPrefix },
            ct);

        return new CreatedApiKeyDto(MapSummary(replacement), rawKey);
    }

    public async Task<bool> RevokeKeyAsync(Guid keyId, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var existing = await _db.TenantApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, ct);
        if (existing is null)
        {
            return false;
        }

        existing.IsActive = false;
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "apikey.revoked",
            "Success",
            existing.Id.ToString(),
            new { existing.KeyPrefix, existing.Label },
            ct);

        return true;
    }

    private static string GenerateRawKey(string tenantSlug)
    {
        string prefix = tenantSlug.Replace("-", "_", StringComparison.Ordinal);
        string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        return $"di_{prefix}_{token}";
    }

    private static List<string> NormalizeScopes(IReadOnlyList<string>? requested)
    {
        if (requested is null || requested.Count == 0)
        {
            return new List<string>();
        }

        var allowed = new HashSet<string>(TenantScopes.All, StringComparer.OrdinalIgnoreCase);
        return requested
            .Where(s => !string.IsNullOrWhiteSpace(s) && allowed.Contains(s.Trim()))
            .Select(s => s.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
    }

    private static ApiKeySummaryDto MapSummary(TenantApiKey key) =>
        new(
            key.Id,
            key.KeyPrefix,
            key.Label,
            TenantScopes.Parse(key.Scopes).OrderBy(s => s, StringComparer.Ordinal).ToList(),
            key.IsActive,
            key.ExpiresAt,
            key.LastUsedAt,
            key.CreatedAt);

    private void EnsureTenantResolved()
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }
    }
}

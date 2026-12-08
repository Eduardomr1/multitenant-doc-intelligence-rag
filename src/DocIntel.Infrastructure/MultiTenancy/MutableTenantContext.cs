using DocIntel.Application.Abstractions;
using DocIntel.Domain.Security;

namespace DocIntel.Infrastructure.MultiTenancy;

public sealed class MutableTenantContext : ITenantContext
{
    private HashSet<string> _scopes = new(StringComparer.OrdinalIgnoreCase);

    public Guid TenantId { get; private set; }
    public string TenantSlug { get; private set; } = string.Empty;
    public bool IsResolved { get; private set; }
    public string AuthMode { get; private set; } = "unauthenticated";
    public string? ApiKeyPrefix { get; private set; }
    public IReadOnlySet<string> Scopes => _scopes;

    public bool HasScope(string scope) =>
        IsResolved && _scopes.Contains(scope);

    public void SetTenant(
        Guid tenantId,
        string tenantSlug,
        string authMode = "header-fallback",
        IEnumerable<string>? scopes = null,
        string? apiKeyPrefix = null)
    {
        TenantId = tenantId;
        TenantSlug = tenantSlug;
        AuthMode = authMode;
        ApiKeyPrefix = apiKeyPrefix;
        _scopes = scopes is not null
            ? new HashSet<string>(scopes, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(TenantScopes.All, StringComparer.OrdinalIgnoreCase);
        IsResolved = true;
    }
}

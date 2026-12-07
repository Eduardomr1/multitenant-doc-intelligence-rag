using DocIntel.Application.Abstractions;

namespace DocIntel.Infrastructure.MultiTenancy;

public sealed class MutableTenantContext : ITenantContext
{
    public Guid TenantId { get; private set; }
    public string TenantSlug { get; private set; } = string.Empty;
    public bool IsResolved { get; private set; }

    public void SetTenant(Guid tenantId, string tenantSlug)
    {
        TenantId = tenantId;
        TenantSlug = tenantSlug;
        IsResolved = true;
    }
}

namespace DocIntel.Api.Security;

public sealed class TenantAuthOptions
{
    public const string SectionName = "Authentication";

    /// <summary>
    /// Allows resolving tenants via X-Tenant-Id header when X-Api-Key is omitted (dev/demo mode).
    /// Set to false in strict production deployments to mandate X-Api-Key on all /api routes.
    /// </summary>
    public bool AllowHeaderTenantFallback { get; set; } = true;
}

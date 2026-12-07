namespace DocIntel.Domain.Exceptions;

public sealed class QuotaExceededException : Exception
{
    public string TenantSlug { get; }
    public long MonthlyLimit { get; }
    public long CurrentUsage { get; }
    public long RequestedTokens { get; }

    public QuotaExceededException(string tenantSlug, long monthlyLimit, long currentUsage, long requestedTokens)
        : base($"Tenant '{tenantSlug}' exceeded monthly token quota ({currentUsage}/{monthlyLimit}, requested +{requestedTokens}).")
    {
        TenantSlug = tenantSlug;
        MonthlyLimit = monthlyLimit;
        CurrentUsage = currentUsage;
        RequestedTokens = requestedTokens;
    }
}

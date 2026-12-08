namespace DocIntel.Domain.Entities;

public sealed class Tenant
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public long MonthlyTokenQuota { get; set; }
    public long MonthlyTokensUsed { get; set; }
    public DateTimeOffset QuotaResetAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Document> Documents { get; set; } = new List<Document>();
    public ICollection<TenantApiKey> ApiKeys { get; set; } = new List<TenantApiKey>();
}

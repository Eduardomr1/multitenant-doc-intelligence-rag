namespace DocIntel.Domain.Entities;

/// <summary>
/// Tenant-scoped outbound webhook subscription with per-endpoint HMAC-SHA256 signing secret.
/// </summary>
public sealed class TenantWebhook : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Url { get; set; } = string.Empty;
    public string Secret { get; set; } = string.Empty;
    public string EventsCsv { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int FailureCount { get; set; }
    public DateTimeOffset? LastTriggeredAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public bool SubscribesTo(string eventType)
    {
        if (string.IsNullOrWhiteSpace(eventType) || string.IsNullOrWhiteSpace(EventsCsv))
        {
            return false;
        }

        string normalized = eventType.Trim();

        foreach (string entry in EventsCsv.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(entry, "*", StringComparison.Ordinal) ||
                string.Equals(entry, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

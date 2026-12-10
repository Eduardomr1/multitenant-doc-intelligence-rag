namespace DocIntel.Domain.Entities;

/// <summary>
/// Immutable, append-only tenant audit event for security and operational traceability.
/// </summary>
public sealed class AuditEvent : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string? ResourceId { get; set; }
    public string Outcome { get; set; } = "Success";
    public string? DetailsJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

namespace DocIntel.Domain.Entities;

/// <summary>
/// Marks an entity as strictly isolated per tenant via EF Core global query filters.
/// </summary>
public interface ITenantScoped
{
    Guid TenantId { get; set; }
}

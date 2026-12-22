namespace DocIntel.Domain.Entities;

public sealed class DocumentVersion : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DocumentId { get; set; }
    public int VersionNumber { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public int TokenCount { get; set; }
    public int ChunkCount { get; set; }
    public string? ChangeSummary { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Document? Document { get; set; }
}

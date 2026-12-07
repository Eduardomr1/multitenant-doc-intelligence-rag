namespace DocIntel.Domain.Entities;

public sealed class Document : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ContentType { get; set; } = "text/plain";
    public string RawContent { get; set; } = string.Empty;
    public int TokenCount { get; set; }
    public int ChunkCount { get; set; }
    public string? MetadataJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Tenant? Tenant { get; set; }
    public ICollection<DocumentChunk> Chunks { get; set; } = new List<DocumentChunk>();
}

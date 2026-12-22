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
    public int Version { get; set; } = 1;
    public int PiiRedactedCount { get; set; }
    public string Status { get; set; } = DocumentStatuses.Indexed;
    public string ContentHash { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public string? ErrorMessage { get; set; }
    public string? TagsJson { get; set; }
    public string? Category { get; set; }
    public string? SourceUri { get; set; }
    public string? MetadataJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }

    public Tenant? Tenant { get; set; }
    public ICollection<DocumentChunk> Chunks { get; set; } = new List<DocumentChunk>();
    public ICollection<DocumentVersion> Versions { get; set; } = new List<DocumentVersion>();
}

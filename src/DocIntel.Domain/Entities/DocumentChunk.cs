namespace DocIntel.Domain.Entities;

public sealed class DocumentChunk : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public int PageNumber { get; set; }
    public int StartOffset { get; set; }
    public int EndOffset { get; set; }
    public string Content { get; set; } = string.Empty;
    public int TokenCount { get; set; }
    public string EmbeddingJson { get; set; } = "[]";

    public Document? Document { get; set; }
}

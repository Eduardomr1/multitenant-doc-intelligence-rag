namespace DocIntel.Domain.Entities;

public sealed class PromptTemplate : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TemplateText { get; set; } = string.Empty;
    public int DefaultTopK { get; set; } = 5;
    public string? DefaultTagsJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class QueryFeedback : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid QueryLogId { get; set; }
    public short Rating { get; set; } // +1 helpful, -1 unhelpful
    public string? Comment { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public QueryLog? QueryLog { get; set; }
}

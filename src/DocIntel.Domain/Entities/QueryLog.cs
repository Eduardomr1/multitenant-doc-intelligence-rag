namespace DocIntel.Domain.Entities;

public sealed class QueryLog : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string QueryText { get; set; } = string.Empty;
    public int TopK { get; set; }
    public int TokensConsumed { get; set; }
    public double LatencyMs { get; set; }
    public int ResultCount { get; set; }
    public Guid? PromptTemplateId { get; set; }
    public double? GroundingScore { get; set; }
    public double? TopRrfScore { get; set; }
    public string? CitedDocumentIdsJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

using DocIntel.Application.Abstractions;
using DocIntel.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Persistence;

public sealed class DocIntelDbContext : DbContext
{
    private readonly ITenantContext _tenantContext;

    public DocIntelDbContext(
        DbContextOptions<DocIntelDbContext> options,
        ITenantContext tenantContext) : base(options)
    {
        _tenantContext = tenantContext;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantApiKey> TenantApiKeys => Set<TenantApiKey>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();
    public DbSet<QueryLog> QueryLogs => Set<QueryLog>();
    public DbSet<ChatSession> ChatSessions => Set<ChatSession>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<TenantWebhook> TenantWebhooks => Set<TenantWebhook>();
    public DbSet<PromptTemplate> PromptTemplates => Set<PromptTemplate>();
    public DbSet<QueryFeedback> QueryFeedback => Set<QueryFeedback>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.ToTable("Tenants");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Slug).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<TenantApiKey>(entity =>
        {
            entity.ToTable("TenantApiKeys");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.KeyPrefix).HasMaxLength(16).IsRequired();
            entity.Property(x => x.KeyHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Label).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Scopes).HasMaxLength(400).IsRequired();
            entity.HasIndex(x => x.KeyHash).IsUnique();
            entity.HasOne(x => x.Tenant)
                .WithMany(t => t.ApiKeys)
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<Document>(entity =>
        {
            entity.ToTable("Documents");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.RawContent).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ContentHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(128);
            entity.Property(x => x.ErrorMessage).HasMaxLength(1000);
            entity.Property(x => x.Category).HasMaxLength(100);
            entity.Property(x => x.SourceUri).HasMaxLength(500);
            entity.HasIndex(x => new { x.TenantId, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => new { x.TenantId, x.ContentHash });
            entity.HasOne(x => x.Tenant)
                .WithMany(t => t.Documents)
                .HasForeignKey(x => x.TenantId);
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<DocumentChunk>(entity =>
        {
            entity.ToTable("DocumentChunks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Content).IsRequired();
            entity.Property(x => x.EmbeddingJson).IsRequired();
            entity.HasOne(x => x.Document)
                .WithMany(d => d.Chunks)
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<QueryLog>(entity =>
        {
            entity.ToTable("QueryLogs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.QueryText).HasMaxLength(2000).IsRequired();
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.ToTable("AuditEvents");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Action).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(120).IsRequired();
            entity.Property(x => x.ResourceId).HasMaxLength(100);
            entity.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<ChatSession>(entity =>
        {
            entity.ToTable("ChatSessions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.ToTable("ChatMessages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Content).IsRequired();
            entity.HasOne(x => x.Session)
                .WithMany(s => s.Messages)
                .HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<DocumentVersion>(entity =>
        {
            entity.ToTable("DocumentVersions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ContentHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ChangeSummary).HasMaxLength(300);
            entity.HasIndex(x => new { x.DocumentId, x.VersionNumber }).IsUnique();
            entity.HasOne(x => x.Document)
                .WithMany(d => d.Versions)
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<TenantWebhook>(entity =>
        {
            entity.ToTable("TenantWebhooks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Url).HasMaxLength(500).IsRequired();
            entity.Property(x => x.Secret).HasMaxLength(128).IsRequired();
            entity.Property(x => x.EventsCsv).HasMaxLength(400).IsRequired();
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<PromptTemplate>(entity =>
        {
            entity.ToTable("PromptTemplates");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(400);
            entity.Property(x => x.TemplateText).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });

        modelBuilder.Entity<QueryFeedback>(entity =>
        {
            entity.ToTable("QueryFeedback");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Comment).HasMaxLength(1000);
            entity.HasOne(x => x.QueryLog)
                .WithMany()
                .HasForeignKey(x => x.QueryLogId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
        });
    }
}

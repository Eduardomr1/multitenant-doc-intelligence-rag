using System.Text.Json;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;
using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class PromptTemplateService : IPromptTemplateService
{
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IRagService _ragService;
    private readonly IAuditLogger _auditLogger;

    public PromptTemplateService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        IRagService ragService,
        IAuditLogger auditLogger)
    {
        _db = db;
        _tenantContext = tenantContext;
        _ragService = ragService;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<PromptTemplateDto>> ListTemplatesAsync(CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var items = await _db.PromptTemplates
            .AsNoTracking()
            .ToListAsync(ct);

        return items
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapDto)
            .ToList();
    }

    public async Task<PromptTemplateDto> CreateTemplateAsync(CreatePromptTemplateRequest request, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.TemplateText))
        {
            throw new ArgumentException("Template Name and TemplateText are required.", nameof(request));
        }

        string name = request.Name.Trim();
        bool exists = await _db.PromptTemplates.AnyAsync(t => t.Name == name, ct);
        if (exists)
        {
            throw new InvalidOperationException($"A prompt template named '{name}' already exists in this tenant.");
        }

        var now = DateTimeOffset.UtcNow;
        var cleanTags = request.DefaultTags?
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var entity = new PromptTemplate
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            TemplateText = request.TemplateText.Trim(),
            DefaultTopK = Math.Clamp(request.DefaultTopK, 1, 20),
            DefaultTagsJson = cleanTags is { Length: > 0 } ? JsonSerializer.Serialize(cleanTags) : null,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.PromptTemplates.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "template.created",
            "Success",
            entity.Id.ToString(),
            new { entity.Name, entity.DefaultTopK },
            ct);

        return MapDto(entity);
    }

    public async Task<bool> DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var entity = await _db.PromptTemplates.FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (entity is null)
        {
            return false;
        }

        _db.PromptTemplates.Remove(entity);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "template.deleted",
            "Success",
            templateId.ToString(),
            new { entity.Name },
            ct);

        return true;
    }

    public async Task<QueryResponse?> ExecuteTemplateAsync(
        Guid templateId,
        ExecutePromptTemplateRequest request,
        CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var template = await _db.PromptTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (template is null)
        {
            return null;
        }

        string renderedQuery = TemplateRenderer.Render(template.TemplateText, request.Variables);
        int topK = Math.Clamp(request.TopKOverride ?? template.DefaultTopK, 1, 20);
        IReadOnlyList<string>? tags = DeserializeTags(template.DefaultTagsJson);

        return await _ragService.QueryAsync(
            new QueryRequest(renderedQuery, topK, Tags: tags, PromptTemplateId: template.Id),
            ct);
    }

    private static PromptTemplateDto MapDto(PromptTemplate entity) =>
        new(
            entity.Id,
            entity.Name,
            entity.Description,
            entity.TemplateText,
            TemplateRenderer.ExtractVariables(entity.TemplateText),
            entity.DefaultTopK,
            DeserializeTags(entity.DefaultTagsJson),
            entity.CreatedAt,
            entity.UpdatedAt);

    private static IReadOnlyList<string>? DeserializeTags(string? tagsJson)
    {
        if (string.IsNullOrWhiteSpace(tagsJson))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<string[]>(tagsJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void EnsureTenantResolved()
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }
    }
}

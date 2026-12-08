namespace DocIntel.Application.Abstractions;

public interface ITenantContext
{
    Guid TenantId { get; }
    string TenantSlug { get; }
    bool IsResolved { get; }
    string AuthMode { get; }
    string? ApiKeyPrefix { get; }
    IReadOnlySet<string> Scopes { get; }
    bool HasScope(string scope);
}

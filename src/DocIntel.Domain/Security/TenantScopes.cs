namespace DocIntel.Domain.Security;

public static class TenantScopes
{
    public const string DocumentsRead = "documents:read";
    public const string DocumentsWrite = "documents:write";
    public const string QueryRun = "query:run";
    public const string AdminUsage = "admin:usage";

    public static readonly IReadOnlyList<string> All =
    [
        DocumentsRead,
        DocumentsWrite,
        QueryRun,
        AdminUsage
    ];

    public static HashSet<string> Parse(string? rawScopes)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawScopes))
        {
            return result;
        }

        foreach (var part in rawScopes.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, "*", StringComparison.Ordinal))
            {
                foreach (var scope in All)
                {
                    result.Add(scope);
                }
            }
            else
            {
                result.Add(part.ToLowerInvariant());
            }
        }

        return result;
    }
}

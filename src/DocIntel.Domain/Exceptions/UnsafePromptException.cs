namespace DocIntel.Domain.Exceptions;

public sealed class UnsafePromptException : Exception
{
    public string TenantSlug { get; }
    public IReadOnlyList<string> MatchedRules { get; }
    public double RiskScore { get; }

    public UnsafePromptException(string tenantSlug, IReadOnlyList<string> matchedRules, double riskScore)
        : base($"Query blocked by prompt safety policy in tenant '{tenantSlug}' (rules: {string.Join(", ", matchedRules)}).")
    {
        TenantSlug = tenantSlug;
        MatchedRules = matchedRules;
        RiskScore = riskScore;
    }
}

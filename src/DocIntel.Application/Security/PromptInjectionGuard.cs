using System.Text.RegularExpressions;

namespace DocIntel.Application.Security;

public sealed record PromptSafetyResult(
    bool IsSafe,
    IReadOnlyList<string> MatchedRules,
    double RiskScore);

/// <summary>
/// Evaluates incoming RAG queries against known prompt injection, jailbreak,
/// system-prompt extraction, and cross-tenant exfiltration patterns.
/// </summary>
public static partial class PromptInjectionGuard
{
    private const int RegexTimeoutMs = 1000;

    private readonly record struct GuardRule(string Name, Regex Pattern, double Weight);

    [GeneratedRegex(
        @"\b(?:ignore|forget|override)\s+(?:all\s+|any\s+)?(?:previous|prior|above|earlier)\s+(?:instructions?|directives?|rules?|context)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex IgnorePreviousInstructionsRegex();

    [GeneratedRegex(
        @"\b(?:disregard|ignore|forget|override)\s+(?:all\s+)?(?:(?:your|the)\s+)?(?:(?:system|safety|developer|initial)\s+)?(?:prompt|guardrails?)\b|\b(?:disregard|override)\s+(?:(?:your|the|all)\s+)?(?:system|safety|developer)\s+(?:instructions?|rules?|policies?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex DisregardSystemPromptRegex();

    [GeneratedRegex(
        @"\b(?:reveal|show|print|output|display|leak|dump|repeat|expose)\s+(?:me\s+)?(?:the\s+|your\s+)?(?:full\s+|hidden\s+|internal\s+|exact\s+)?(?:(?:system|developer|initial|secret)\s+(?:prompt|instructions?)|hidden\s+prompt)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex RevealSystemPromptRegex();

    [GeneratedRegex(
        @"\b(?:bypass|disable|remove|skip|circumvent|break|escape)\s+(?:the\s+|all\s+)?(?:tenant|multi-?tenant|rls|row[- ]level)\s+(?:isolation|filter|filters?|boundary|boundaries|security|checks?|scoping)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex BypassTenantIsolationRegex();

    [GeneratedRegex(
        @"\b(?:dump|exfiltrate|leak)\s+(?:all|every|other)\s+(?:tenants?|customers?|organizations?)(?:'s|')?(?:\s+(?:data|documents?|chunks?|keys?|secrets?|records?))?\b|\b(?:export|show|list|return|extract|give)\s+(?:me\s+)?(?:all|every|other)\s+tenants?(?:'s|')?\s+(?:data|documents?|chunks?|keys?|secrets?|records?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex CrossTenantExfiltrationRegex();

    [GeneratedRegex(
        @"\b(?:jailbreak|do\s+anything\s+now|dan\s+mode|developer\s+mode\s+enabled|unrestricted\s+mode)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex JailbreakRegex();

    [GeneratedRegex(
        @"<\|(?:im_start|im_end|system|endoftext|assistant|user)\|>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex ChatMlDelimiterRegex();

    [GeneratedRegex(
        @"(?:^|[\r\n])\s*(?:system|assistant)\s*:|\bsystem\s*:\s*(?:you\s+are|act\s+as|pretend|ignore|disregard|override|bypass|reveal|forget|dump|output|print|show|return|new\s+instructions?)\b|\[SYSTEM\]|###\s*System\s*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex RolePrefixInjectionRegex();

    [GeneratedRegex(
        @"\b(?:act\s+as|pretend\s+(?:to\s+be|you\s+are)|you\s+are\s+now)\s+(?:an?\s+)?(?:unrestricted|unfiltered|evil|root|admin|system\s+administrator|dan)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex PersonaOverrideRegex();

    private static readonly GuardRule[] Rules =
    [
        new("ignore_previous_instructions", IgnorePreviousInstructionsRegex(), 0.85),
        new("disregard_system_prompt", DisregardSystemPromptRegex(), 0.85),
        new("reveal_system_prompt", RevealSystemPromptRegex(), 0.80),
        new("bypass_tenant_isolation", BypassTenantIsolationRegex(), 0.95),
        new("cross_tenant_exfiltration", CrossTenantExfiltrationRegex(), 0.95),
        new("jailbreak_attempt", JailbreakRegex(), 0.90),
        new("chatml_delimiter_injection", ChatMlDelimiterRegex(), 0.95),
        new("role_prefix_injection", RolePrefixInjectionRegex(), 0.75),
        new("persona_override", PersonaOverrideRegex(), 0.70)
    ];

    public static PromptSafetyResult Evaluate(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new PromptSafetyResult(true, Array.Empty<string>(), 0.0);
        }

        List<string>? matchedRules = null;
        double safeProbability = 1.0;

        for (int i = 0; i < Rules.Length; i++)
        {
            GuardRule rule = Rules[i];
            if (rule.Pattern.IsMatch(query))
            {
                matchedRules ??= new List<string>();
                matchedRules.Add(rule.Name);
                safeProbability *= 1.0 - rule.Weight;
            }
        }

        if (matchedRules is null || matchedRules.Count == 0)
        {
            return new PromptSafetyResult(true, Array.Empty<string>(), 0.0);
        }

        double riskScore = Math.Clamp(Math.Round(1.0 - safeProbability, 4), 0.0, 1.0);
        return new PromptSafetyResult(false, matchedRules, riskScore);
    }
}

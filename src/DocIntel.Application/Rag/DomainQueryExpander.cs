using System.Collections.Frozen;
using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Rag;

/// <summary>
/// Deterministic technical and enterprise acronym/synonym query expander.
/// Expands shorthand acronyms (e.g. k8s, mtls, rbac, soc2) and sensible reverse
/// full-form phrases without duplicating terms already present in the query.
/// </summary>
public sealed class DomainQueryExpander : IQueryExpander
{
    private const int MaxPhraseLength = 4;

    private static readonly FrozenDictionary<string, string[]> SingleTokenExpansions =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["k8s"] = ["kubernetes"],
            ["kubernetes"] = ["k8s"],
            ["mtls"] = ["mutual", "tls"],
            ["rbac"] = ["role", "based", "access", "control"],
            ["pii"] = ["personally", "identifiable", "information"],
            ["sla"] = ["service", "level", "agreement"],
            ["slo"] = ["service", "level", "objective"],
            ["rrf"] = ["reciprocal", "rank", "fusion"],
            ["jwt"] = ["json", "web", "token"],
            ["sso"] = ["single", "sign", "on"],
            ["cicd"] = ["continuous", "integration", "deployment"],
            ["tls"] = ["transport", "layer", "security"],
            ["iam"] = ["identity", "access", "management"],
            ["ha"] = ["high", "availability"],
            ["dr"] = ["disaster", "recovery"],
            ["soc2"] = ["security", "compliance", "audit"],
            ["gdpr"] = ["data", "privacy", "compliance"],
            ["rls"] = ["row", "level", "security"],
            ["rpo"] = ["recovery", "point", "objective"],
            ["rto"] = ["recovery", "time", "objective"],
            ["hpa"] = ["horizontal", "pod", "autoscaler"],
            ["oidc"] = ["openid", "connect"],
            ["kms"] = ["key", "management", "service"]
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string[]> PhraseExpansions =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["mutual tls"] = ["mtls"],
            ["role based access control"] = ["rbac"],
            ["personally identifiable information"] = ["pii"],
            ["service level agreement"] = ["sla"],
            ["service level agreements"] = ["sla"],
            ["service level objective"] = ["slo"],
            ["reciprocal rank fusion"] = ["rrf"],
            ["json web token"] = ["jwt"],
            ["json web tokens"] = ["jwt"],
            ["single sign on"] = ["sso"],
            ["ci cd"] = ["cicd", "continuous", "integration", "deployment"],
            ["continuous integration deployment"] = ["cicd"],
            ["continuous integration"] = ["cicd"],
            ["continuous deployment"] = ["cicd"],
            ["transport layer security"] = ["tls"],
            ["identity access management"] = ["iam"],
            ["identity and access management"] = ["iam"],
            ["high availability"] = ["ha"],
            ["disaster recovery"] = ["dr"],
            ["soc 2"] = ["soc2", "security", "compliance", "audit"],
            ["row level security"] = ["rls"],
            ["recovery point objective"] = ["rpo"],
            ["recovery time objective"] = ["rto"],
            ["horizontal pod autoscaler"] = ["hpa"],
            ["openid connect"] = ["oidc"],
            ["key management service"] = ["kms"]
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public ExpandedQuery Expand(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            string safe = query ?? string.Empty;
            return new ExpandedQuery(safe, safe, Array.Empty<string>());
        }

        var tokens = TextTokenizer.Tokenize(query);
        if (tokens.Count == 0)
        {
            return new ExpandedQuery(query, query, Array.Empty<string>());
        }

        var seenTerms = new HashSet<string>(tokens, StringComparer.Ordinal);
        var addedTerms = new List<string>();

        for (int i = 0; i < tokens.Count; i++)
        {
            if (SingleTokenExpansions.TryGetValue(tokens[i], out var singleExpansions))
            {
                AppendUniqueTerms(singleExpansions, seenTerms, addedTerms);
            }

            int maxLen = Math.Min(MaxPhraseLength, tokens.Count - i);
            for (int len = maxLen; len >= 2; len--)
            {
                string phrase = BuildPhrase(tokens, i, len);
                if (PhraseExpansions.TryGetValue(phrase, out var phraseExpansions))
                {
                    AppendUniqueTerms(phraseExpansions, seenTerms, addedTerms);
                }
            }
        }

        if (addedTerms.Count == 0)
        {
            return new ExpandedQuery(query, query, Array.Empty<string>());
        }

        string expandedText = string.Concat(query.TrimEnd(), " ", string.Join(' ', addedTerms));
        return new ExpandedQuery(query, expandedText, addedTerms);
    }

    private static void AppendUniqueTerms(
        string[] candidates,
        HashSet<string> seenTerms,
        List<string> addedTerms)
    {
        for (int i = 0; i < candidates.Length; i++)
        {
            string term = candidates[i];
            if (seenTerms.Add(term))
            {
                addedTerms.Add(term);
            }
        }
    }

    private static string BuildPhrase(IReadOnlyList<string> tokens, int startIndex, int length) =>
        length switch
        {
            2 => string.Concat(tokens[startIndex], " ", tokens[startIndex + 1]),
            3 => string.Concat(tokens[startIndex], " ", tokens[startIndex + 1], " ", tokens[startIndex + 2]),
            4 => string.Concat(
                tokens[startIndex], " ",
                tokens[startIndex + 1], " ",
                tokens[startIndex + 2], " ",
                tokens[startIndex + 3]),
            _ => string.Join(' ', tokens.Skip(startIndex).Take(length))
        };
}

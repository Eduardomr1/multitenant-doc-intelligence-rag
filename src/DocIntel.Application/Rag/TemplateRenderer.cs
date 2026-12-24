using System.Text.RegularExpressions;

namespace DocIntel.Application.Rag;

/// <summary>
/// Extracts and renders deterministic {{variable}} placeholders in reusable tenant prompt templates.
/// </summary>
public static partial class TemplateRenderer
{
    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    public static IReadOnlyList<string> ExtractVariables(string templateText)
    {
        if (string.IsNullOrWhiteSpace(templateText))
        {
            return Array.Empty<string>();
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();
        foreach (Match match in PlaceholderRegex().Matches(templateText))
        {
            string name = match.Groups[1].Value;
            if (seen.Add(name))
            {
                ordered.Add(name);
            }
        }
        return ordered;
    }

    public static string Render(string templateText, IReadOnlyDictionary<string, string>? variables)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateText);

        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (variables is not null)
        {
            foreach (var kvp in variables)
            {
                lookup[kvp.Key.Trim()] = kvp.Value ?? string.Empty;
            }
        }

        var missing = new List<string>();
        string rendered = PlaceholderRegex().Replace(templateText, match =>
        {
            string name = match.Groups[1].Value;
            if (lookup.TryGetValue(name, out string? value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }

            missing.Add(name);
            return match.Value;
        });

        if (missing.Count > 0)
        {
            string distinctMissing = string.Join(", ", missing.Distinct(StringComparer.OrdinalIgnoreCase));
            throw new ArgumentException($"Missing required template variable(s): {distinctMissing}.", nameof(variables));
        }

        return rendered.Trim();
    }
}

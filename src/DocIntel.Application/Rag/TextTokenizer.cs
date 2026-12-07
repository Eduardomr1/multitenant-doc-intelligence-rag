using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DocIntel.Application.Rag;

public readonly record struct TokenSpan(string Term, int StartOffset, int EndOffset);

public static partial class TextTokenizer
{
    [GeneratedRegex(@"[a-zA-Z0-9\u00C0-\u024F]+", RegexOptions.Compiled)]
    private static partial Regex WordRegex();

    public static IReadOnlyList<TokenSpan> TokenizeWithSpans(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<TokenSpan>();
        }

        var matches = WordRegex().Matches(text);
        var spans = new List<TokenSpan>(matches.Count);
        foreach (Match match in matches)
        {
            spans.Add(new TokenSpan(
                match.Value.ToLowerInvariant(),
                match.Index,
                match.Index + match.Length));
        }
        return spans;
    }

    public static IReadOnlyList<string> Tokenize(string text)
    {
        var spans = TokenizeWithSpans(text);
        var terms = new string[spans.Count];
        for (int i = 0; i < spans.Count; i++)
        {
            terms[i] = spans[i].Term;
        }
        return terms;
    }

    public static int CountTokens(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }
        return WordRegex().Count(text);
    }

    /// <summary>
    /// Flattens structured JSON into readable key-value lines so chunking and BM25
    /// operate cleanly on JSON documents as well as plain text and Markdown.
    /// </summary>
    public static string NormalizeContent(string content, string contentType)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        if (!string.Equals(contentType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return content;
        }

        try
        {
            using var doc = JsonDocument.Parse(content);
            var sb = new StringBuilder();
            FlattenJson(doc.RootElement, string.Empty, sb);
            return sb.ToString().Trim();
        }
        catch (JsonException)
        {
            return content;
        }
    }

    private static void FlattenJson(JsonElement element, string prefix, StringBuilder sb)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJson(prop.Value, key, sb);
                }
                break;

            case JsonValueKind.Array:
                int idx = 0;
                foreach (var item in element.EnumerateArray())
                {
                    FlattenJson(item, $"{prefix}[{idx}]", sb);
                    idx++;
                }
                break;

            case JsonValueKind.String:
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                sb.Append(prefix).Append(": ").AppendLine(element.ToString());
                break;
        }
    }
}

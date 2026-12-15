namespace DocIntel.Application.Rag;

/// <summary>
/// Represents a single non-overlapping character span within a snippet or document
/// that matched a query token.
/// </summary>
public readonly record struct HighlightSpan(int Start, int Length, string Term);

/// <summary>
/// Extracts exact case-insensitive token match offsets for highlighting retrieved evidence.
/// </summary>
public static class HighlightExtractor
{
    public static IReadOnlyList<HighlightSpan> ExtractSpans(string query, string text)
    {
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<HighlightSpan>();
        }

        var queryTerms = new HashSet<string>(TextTokenizer.Tokenize(query), StringComparer.Ordinal);
        if (queryTerms.Count == 0)
        {
            return Array.Empty<HighlightSpan>();
        }

        var textTokens = TextTokenizer.TokenizeWithSpans(text);
        if (textTokens.Count == 0)
        {
            return Array.Empty<HighlightSpan>();
        }

        var spans = new List<HighlightSpan>();
        foreach (var token in textTokens)
        {
            if (queryTerms.Contains(token.Term))
            {
                spans.Add(new HighlightSpan(
                    token.StartOffset,
                    token.EndOffset - token.StartOffset,
                    token.Term));
            }
        }

        return spans;
    }
}

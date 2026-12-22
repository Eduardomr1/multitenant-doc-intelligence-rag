using System.Collections.Frozen;
using System.Text.RegularExpressions;
using DocIntel.Application.Contracts;

namespace DocIntel.Application.Rag;

/// <summary>
/// Verification summary measuring how well sentences in a synthesized answer
/// are lexically grounded in the retrieved citations.
/// </summary>
public sealed record CitationVerificationReport(
    double GroundingScore,
    int VerifiedSentences,
    int TotalSentences,
    IReadOnlyList<string> UnverifiedSentences);

/// <summary>
/// Deterministic post-synthesis citation grounding verifier that segments answers
/// into substantive claim sentences, filters common stop words, and verifies
/// lexical overlap against retrieved citation snippets and document titles.
/// </summary>
public static partial class CitationVerifier
{
    private const double SentenceVerificationThreshold = 0.50;

    private static readonly FrozenSet<string> StopWords = new HashSet<string>(StringComparer.Ordinal)
    {
        "a", "about", "above", "according", "across", "additionally", "after", "against",
        "all", "along", "already", "also", "always", "am", "among", "an", "and", "another",
        "any", "are", "aren", "as", "at", "based", "be", "been", "before", "behind", "being",
        "below", "between", "both", "but", "by", "can", "could", "couldn", "did", "didn",
        "do", "does", "doesn", "don", "during", "each", "even", "every", "for", "from",
        "furthermore", "had", "hadn", "has", "hasn", "have", "haven", "he", "her", "here",
        "his", "how", "however", "i", "if", "in", "into", "is", "isn", "it", "its", "just",
        "many", "may", "might", "more", "moreover", "most", "much", "must", "my", "never",
        "no", "nor", "not", "now", "of", "off", "often", "on", "only", "onto", "or", "other",
        "our", "out", "over", "per", "shall", "she", "should", "shouldn", "since", "so",
        "some", "still", "such", "than", "that", "the", "their", "them", "then", "there",
        "therefore", "these", "they", "this", "those", "through", "thus", "to", "toward",
        "under", "until", "up", "upon", "used", "using", "very", "via", "was", "wasn", "we",
        "well", "were", "weren", "what", "when", "where", "which", "while", "who", "whom",
        "whose", "why", "will", "with", "within", "without", "won", "would", "wouldn", "yes",
        "you", "your"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> CommonAbbreviations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "approx", "corp", "dept", "dr", "eg", "est", "etc", "fig", "ie", "inc",
        "ltd", "mr", "mrs", "ms", "no", "p", "pp", "st", "vs"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(
        @"^\s*Based\s+on\s+\d+\s+retrieved\s+source(?:\(s\)|s)?(?:\s+for\s+(?:""[^""]*""|[^:\r\n]+))?\s*:\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BoilerplatePrefixRegex();

    [GeneratedRegex(
        @"(?:\[\s*(?:source\s*)?\d+(?:\s*[,;\-]\s*\d+)*\s*\]\s*)?\([^()\r\n]*?\b(?:p\.\s*\d+|page\s+\d+)\s*\)\s*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StructuredCitationLeadInRegex();

    [GeneratedRegex(
        @"\([^()\r\n]*?\b(?:p\.\s*\d+|page\s+\d+)\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InlinePageCitationRegex();

    [GeneratedRegex(
        @"\[\s*(?:source\s*)?\d+(?:\s*[,;\-]\s*\d+)*\s*\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InlineBracketCitationRegex();

    [GeneratedRegex(
        @"^\s*(?:[-*•]+|\d+[.)])\s+",
        RegexOptions.CultureInvariant)]
    private static partial Regex LeadingListMarkerRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"\s+([.!?,;:])", RegexOptions.CultureInvariant)]
    private static partial Regex SpaceBeforePunctuationRegex();

    [GeneratedRegex(@"""[^""]*""", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedTextRegex();

    [GeneratedRegex(
        @"\b(?:no\s+(?:indexed\s+|supporting\s+|relevant\s+|matching\s+|retrieved\s+)?(?:evidence|sources?|documents?|information|records?|data)\b|not\s+enough\s+evidence\b|insufficient\s+(?:evidence|information)\b|(?:cannot|could\s+not|unable\s+to)\s+(?:find|locate|answer|verify)\b|does\s+not\s+contain\b|do\s+not\s+contain\b|not\s+(?:found|mentioned)\s+in\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoEvidencePhraseRegex();

    public static CitationVerificationReport Verify(string answer, IReadOnlyList<CitationDto> citations)
    {
        ArgumentNullException.ThrowIfNull(citations);

        if (string.IsNullOrWhiteSpace(answer))
        {
            return new CitationVerificationReport(0.0, 0, 0, Array.Empty<string>());
        }

        if (citations.Count == 0 && IsNoEvidenceMessage(answer))
        {
            return new CitationVerificationReport(1.0, 0, 0, Array.Empty<string>());
        }

        var sentences = ExtractSubstantiveSentences(answer);
        if (sentences.Count == 0)
        {
            return new CitationVerificationReport(0.0, 0, 0, Array.Empty<string>());
        }

        var evidenceTerms = BuildEvidenceTermSet(citations);
        int verifiedCount = 0;
        var unverified = new List<string>();

        foreach (var sentence in sentences)
        {
            double overlapRatio = ComputeLexicalOverlapRatio(sentence.ContentTokens, evidenceTerms);
            if (overlapRatio >= SentenceVerificationThreshold)
            {
                verifiedCount++;
            }
            else
            {
                unverified.Add(sentence.Text);
            }
        }

        double groundingScore = Math.Round((double)verifiedCount / sentences.Count, 4);
        return new CitationVerificationReport(
            groundingScore,
            verifiedCount,
            sentences.Count,
            unverified);
    }

    private static bool IsNoEvidenceMessage(string answer)
    {
        string withoutQuotes = QuotedTextRegex().Replace(answer, " ");
        var sentences = ExtractSubstantiveSentences(withoutQuotes);
        if (sentences.Count == 0)
        {
            return NoEvidencePhraseRegex().IsMatch(withoutQuotes);
        }

        foreach (var sentence in sentences)
        {
            if (!NoEvidencePhraseRegex().IsMatch(sentence.Text))
            {
                return false;
            }
        }

        return true;
    }

    private static HashSet<string> BuildEvidenceTermSet(IReadOnlyList<CitationDto> citations)
    {
        var evidenceTerms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var citation in citations)
        {
            AddEvidenceTokens(citation.Title, evidenceTerms);
            AddEvidenceTokens(citation.Snippet, evidenceTerms);
        }

        return evidenceTerms;
    }

    private static void AddEvidenceTokens(string? text, HashSet<string> destination)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var tokens = TextTokenizer.Tokenize(text);
        foreach (var token in tokens)
        {
            if (IsSignificantToken(token))
            {
                destination.Add(token);
                string normalized = NormalizeToken(token);
                if (!string.Equals(normalized, token, StringComparison.Ordinal))
                {
                    destination.Add(normalized);
                }
            }
        }
    }

    private static double ComputeLexicalOverlapRatio(
        HashSet<string> sentenceTokens,
        HashSet<string> evidenceTerms)
    {
        if (sentenceTokens.Count == 0 || evidenceTerms.Count == 0)
        {
            return 0.0;
        }

        int matched = 0;
        foreach (var token in sentenceTokens)
        {
            if (evidenceTerms.Contains(token) || evidenceTerms.Contains(NormalizeToken(token)))
            {
                matched++;
            }
        }

        return (double)matched / sentenceTokens.Count;
    }

    private static List<(string Text, HashSet<string> ContentTokens)> ExtractSubstantiveSentences(string answer)
    {
        string cleaned = BoilerplatePrefixRegex().Replace(answer, string.Empty);
        cleaned = StructuredCitationLeadInRegex().Replace(cleaned, "\n");
        cleaned = InlinePageCitationRegex().Replace(cleaned, " ");
        cleaned = InlineBracketCitationRegex().Replace(cleaned, " ");

        var results = new List<(string Text, HashSet<string> ContentTokens)>();
        var rawLines = cleaned.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (string rawLine in rawLines)
        {
            string line = LeadingListMarkerRegex().Replace(rawLine.Trim(), string.Empty);
            line = MultiWhitespaceRegex().Replace(line, " ");
            line = SpaceBeforePunctuationRegex().Replace(line, "$1").Trim();

            if (line.Length == 0)
            {
                continue;
            }

            foreach (string sentence in SplitLineIntoSentences(line))
            {
                var contentTokens = ExtractSignificantTokens(sentence);
                if (contentTokens.Count > 0)
                {
                    results.Add((sentence, contentTokens));
                }
            }
        }

        return results;
    }

    private static List<string> SplitLineIntoSentences(string line)
    {
        var sentences = new List<string>();
        int start = 0;

        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch is not ('.' or '!' or '?'))
            {
                continue;
            }

            int end = i;
            while (end + 1 < line.Length && line[end + 1] is '.' or '!' or '?')
            {
                end++;
            }

            bool isSinglePeriod = ch == '.' && end == i;
            if (isSinglePeriod && IsAbbreviationAt(line, i))
            {
                continue;
            }

            int afterPunct = end + 1;
            while (afterPunct < line.Length && line[afterPunct] is '"' or '\'' or ')' or ']')
            {
                afterPunct++;
            }

            bool isBoundary = afterPunct >= line.Length || char.IsWhiteSpace(line[afterPunct]);
            if (!isBoundary)
            {
                i = end;
                continue;
            }

            string candidate = line[start..afterPunct].Trim();
            if (candidate.Length > 0)
            {
                sentences.Add(candidate);
            }

            int nextStart = afterPunct;
            while (nextStart < line.Length && char.IsWhiteSpace(line[nextStart]))
            {
                nextStart++;
            }

            start = nextStart;
            i = Math.Max(end, nextStart - 1);
        }

        if (start < line.Length)
        {
            string remainder = line[start..].Trim();
            if (remainder.Length > 0)
            {
                sentences.Add(remainder);
            }
        }

        return sentences;
    }

    private static bool IsAbbreviationAt(string line, int periodIndex)
    {
        if (periodIndex == 0)
        {
            return false;
        }

        int wordStart = periodIndex - 1;
        while (wordStart >= 0 && char.IsLetter(line[wordStart]))
        {
            wordStart--;
        }

        wordStart++;
        int wordLen = periodIndex - wordStart;
        if (wordLen == 0)
        {
            return false;
        }

        // Single-letter dotted abbreviations such as "e.g." or "i.e."
        if (wordLen == 1 && wordStart >= 2 && line[wordStart - 1] == '.')
        {
            return true;
        }

        string word = line.Substring(wordStart, wordLen);
        return CommonAbbreviations.Contains(word);
    }

    private static HashSet<string> ExtractSignificantTokens(string text)
    {
        var tokens = TextTokenizer.Tokenize(text);
        var significant = new HashSet<string>(StringComparer.Ordinal);

        foreach (var token in tokens)
        {
            if (IsSignificantToken(token))
            {
                significant.Add(token);
            }
        }

        return significant;
    }

    private static bool IsSignificantToken(string token)
    {
        if (token.Length == 0 || StopWords.Contains(token))
        {
            return false;
        }

        return token.Length > 1 || char.IsDigit(token[0]);
    }

    private static string NormalizeToken(string token)
    {
        if (token.Length > 4 && token.EndsWith("ies", StringComparison.Ordinal))
        {
            return string.Concat(token.AsSpan(0, token.Length - 3), "y");
        }

        if (token.Length > 4 &&
            (token.EndsWith("xes", StringComparison.Ordinal) ||
             token.EndsWith("sses", StringComparison.Ordinal) ||
             token.EndsWith("shes", StringComparison.Ordinal) ||
             token.EndsWith("zes", StringComparison.Ordinal)))
        {
            return token[..^2];
        }

        if (token.Length > 3 &&
            token.EndsWith('s') &&
            !token.EndsWith("ss", StringComparison.Ordinal) &&
            !token.EndsWith("us", StringComparison.Ordinal) &&
            !token.EndsWith("is", StringComparison.Ordinal))
        {
            return token[..^1];
        }

        return token;
    }
}

using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;

namespace DocIntel.Application.Rag;

/// <summary>
/// Deterministic second-stage heuristic reranker that combines first-stage RRF scores
/// with lexical precision signals: exact query phrase match, query-term coverage ratio,
/// consecutive bigram overlap, and document title keyword match boost.
/// </summary>
public sealed class HeuristicReranker : IReranker
{
    private const double ExactPhraseWeight = 0.12;
    private const double TermCoverageWeight = 0.10;
    private const double BigramOverlapWeight = 0.08;
    private const double TitleMatchWeight = 0.08;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "do", "does", "for",
        "from", "how", "in", "is", "it", "of", "on", "or", "that", "the",
        "this", "to", "was", "what", "when", "where", "which", "who", "why", "with"
    };

    public IReadOnlyList<CitationDto> Rerank(string query, IReadOnlyList<CitationDto> candidates, int topK)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0 || topK <= 0)
        {
            return Array.Empty<CitationDto>();
        }

        var queryTokens = TextTokenizer.Tokenize(query);
        if (queryTokens.Count == 0)
        {
            return candidates
                .Select((candidate, index) => (Candidate: candidate, Score: Math.Round(candidate.Score, 6), OriginalIndex: index))
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Candidate.Bm25Score)
                .ThenByDescending(x => x.Candidate.VectorScore)
                .ThenBy(x => x.OriginalIndex)
                .Take(topK)
                .Select(x => x.Candidate with { Score = x.Score })
                .ToList();
        }

        var distinctQueryTerms = BuildSignificantTerms(queryTokens);
        var queryBigrams = BuildQueryBigrams(queryTokens);

        var scored = new List<(CitationDto Candidate, double CombinedScore, int OriginalIndex)>(candidates.Count);

        for (int i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var snippetTokens = TextTokenizer.Tokenize(candidate.Snippet);
            var titleTokens = TextTokenizer.Tokenize(candidate.Title);

            double exactPhraseBonus = ComputeExactPhraseBonus(queryTokens, snippetTokens, titleTokens);
            double termCoverageBonus = ComputeTermCoverageBonus(distinctQueryTerms, snippetTokens, titleTokens);
            double bigramOverlapBonus = ComputeBigramOverlapBonus(queryBigrams, snippetTokens, titleTokens);
            double titleMatchBonus = ComputeTitleMatchBonus(distinctQueryTerms, titleTokens);

            double combined = Math.Round(
                candidate.Score + exactPhraseBonus + termCoverageBonus + bigramOverlapBonus + titleMatchBonus,
                6);

            scored.Add((candidate, combined, i));
        }

        return scored
            .OrderByDescending(x => x.CombinedScore)
            .ThenByDescending(x => x.Candidate.Score)
            .ThenByDescending(x => x.Candidate.Bm25Score)
            .ThenByDescending(x => x.Candidate.VectorScore)
            .ThenBy(x => x.OriginalIndex)
            .Take(topK)
            .Select(x => x.Candidate with { Score = x.CombinedScore })
            .ToList();
    }

    private static HashSet<string> BuildSignificantTerms(IReadOnlyList<string> queryTokens)
    {
        var significant = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in queryTokens)
        {
            if (!StopWords.Contains(token))
            {
                significant.Add(token);
            }
        }

        if (significant.Count == 0)
        {
            foreach (var token in queryTokens)
            {
                significant.Add(token);
            }
        }

        return significant;
    }

    private static HashSet<(string First, string Second)> BuildQueryBigrams(IReadOnlyList<string> queryTokens)
    {
        var bigrams = new HashSet<(string First, string Second)>();
        if (queryTokens.Count < 2)
        {
            return bigrams;
        }

        for (int i = 0; i < queryTokens.Count - 1; i++)
        {
            if (!StopWords.Contains(queryTokens[i]) || !StopWords.Contains(queryTokens[i + 1]))
            {
                bigrams.Add((queryTokens[i], queryTokens[i + 1]));
            }
        }

        if (bigrams.Count == 0)
        {
            for (int i = 0; i < queryTokens.Count - 1; i++)
            {
                bigrams.Add((queryTokens[i], queryTokens[i + 1]));
            }
        }

        return bigrams;
    }

    private static double ComputeExactPhraseBonus(
        IReadOnlyList<string> queryTokens,
        IReadOnlyList<string> snippetTokens,
        IReadOnlyList<string> titleTokens)
    {
        if (queryTokens.Count < 2)
        {
            return 0.0;
        }

        bool found = ContainsContiguousSequence(snippetTokens, queryTokens)
            || ContainsContiguousSequence(titleTokens, queryTokens);

        return found ? ExactPhraseWeight : 0.0;
    }

    private static bool ContainsContiguousSequence(IReadOnlyList<string> haystack, IReadOnlyList<string> needle)
    {
        if (needle.Count == 0 || haystack.Count < needle.Count)
        {
            return false;
        }

        int maxStart = haystack.Count - needle.Count;
        for (int start = 0; start <= maxStart; start++)
        {
            bool match = true;
            for (int j = 0; j < needle.Count; j++)
            {
                if (!string.Equals(haystack[start + j], needle[j], StringComparison.Ordinal))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static double ComputeTermCoverageBonus(
        HashSet<string> queryTerms,
        IReadOnlyList<string> snippetTokens,
        IReadOnlyList<string> titleTokens)
    {
        if (queryTerms.Count == 0)
        {
            return 0.0;
        }

        var candidateTerms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in snippetTokens)
        {
            candidateTerms.Add(token);
        }
        foreach (var token in titleTokens)
        {
            candidateTerms.Add(token);
        }

        int matched = 0;
        foreach (var term in queryTerms)
        {
            if (candidateTerms.Contains(term))
            {
                matched++;
            }
        }

        double coverageRatio = (double)matched / queryTerms.Count;
        return TermCoverageWeight * coverageRatio;
    }

    private static double ComputeBigramOverlapBonus(
        HashSet<(string First, string Second)> queryBigrams,
        IReadOnlyList<string> snippetTokens,
        IReadOnlyList<string> titleTokens)
    {
        if (queryBigrams.Count == 0)
        {
            return 0.0;
        }

        var candidateBigrams = new HashSet<(string First, string Second)>();
        AddBigrams(snippetTokens, candidateBigrams);
        AddBigrams(titleTokens, candidateBigrams);

        int matched = 0;
        foreach (var bigram in queryBigrams)
        {
            if (candidateBigrams.Contains(bigram))
            {
                matched++;
            }
        }

        double overlapRatio = (double)matched / queryBigrams.Count;
        return BigramOverlapWeight * overlapRatio;
    }

    private static void AddBigrams(IReadOnlyList<string> tokens, HashSet<(string First, string Second)> destination)
    {
        for (int i = 0; i < tokens.Count - 1; i++)
        {
            destination.Add((tokens[i], tokens[i + 1]));
        }
    }

    private static double ComputeTitleMatchBonus(
        HashSet<string> queryTerms,
        IReadOnlyList<string> titleTokens)
    {
        if (queryTerms.Count == 0 || titleTokens.Count == 0)
        {
            return 0.0;
        }

        var titleSet = new HashSet<string>(titleTokens, StringComparer.Ordinal);
        int matched = 0;
        foreach (var term in queryTerms)
        {
            if (titleSet.Contains(term))
            {
                matched++;
            }
        }

        double titleMatchRatio = (double)matched / queryTerms.Count;
        return TitleMatchWeight * titleMatchRatio;
    }
}

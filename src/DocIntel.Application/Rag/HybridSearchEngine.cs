using System.Text;
using DocIntel.Application.Contracts;

namespace DocIntel.Application.Rag;

public sealed record IndexedChunk(
    Guid DocumentId,
    string DocumentTitle,
    int ChunkIndex,
    int PageNumber,
    string Content,
    float[] Embedding);

public static class HybridSearchEngine
{
    private const double RrfK = 60.0;
    private const double Bm25K1 = 1.5;
    private const double Bm25B = 0.75;

    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            return 0.0;
        }

        double dot = 0.0;
        double normA = 0.0;
        double normB = 0.0;

        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        double denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom <= 1e-12 ? 0.0 : dot / denom;
    }

    public static double[] ComputeBm25Scores(string query, IReadOnlyList<IndexedChunk> corpus)
    {
        int n = corpus.Count;
        var scores = new double[n];
        if (n == 0 || string.IsNullOrWhiteSpace(query))
        {
            return scores;
        }

        var queryTerms = TextTokenizer.Tokenize(query).Distinct(StringComparer.Ordinal).ToArray();
        if (queryTerms.Length == 0)
        {
            return scores;
        }

        var docTokens = new IReadOnlyList<string>[n];
        var docTermFreqs = new Dictionary<string, int>[n];
        double totalLength = 0.0;

        for (int i = 0; i < n; i++)
        {
            var tokens = TextTokenizer.Tokenize(corpus[i].Content);
            docTokens[i] = tokens;
            totalLength += tokens.Count;

            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                tf[token] = tf.GetValueOrDefault(token) + 1;
            }
            docTermFreqs[i] = tf;
        }

        double avgDocLen = totalLength / n;
        if (avgDocLen <= 0.0)
        {
            return scores;
        }

        foreach (var term in queryTerms)
        {
            int docFreq = 0;
            for (int i = 0; i < n; i++)
            {
                if (docTermFreqs[i].ContainsKey(term))
                {
                    docFreq++;
                }
            }

            if (docFreq == 0)
            {
                continue;
            }

            double idf = Math.Log(((n - docFreq + 0.5) / (docFreq + 0.5)) + 1.0);

            for (int i = 0; i < n; i++)
            {
                int tf = docTermFreqs[i].GetValueOrDefault(term);
                if (tf == 0)
                {
                    continue;
                }

                double docLen = docTokens[i].Count;
                double numerator = tf * (Bm25K1 + 1.0);
                double denominator = tf + Bm25K1 * (1.0 - Bm25B + Bm25B * (docLen / avgDocLen));
                scores[i] += idf * (numerator / denominator);
            }
        }

        return scores;
    }

    public static IReadOnlyList<CitationDto> RankHybrid(
        string query,
        float[] queryEmbedding,
        IReadOnlyList<IndexedChunk> corpus,
        int topK) =>
        RankHybrid(query, queryEmbedding, corpus, topK, vectorWeight: 1.0, bm25Weight: 1.0);

    public static IReadOnlyList<CitationDto> RankHybrid(
        string query,
        float[] queryEmbedding,
        IReadOnlyList<IndexedChunk> corpus,
        int topK,
        double vectorWeight,
        double bm25Weight)
    {
        int n = corpus.Count;
        if (n == 0 || topK <= 0)
        {
            return Array.Empty<CitationDto>();
        }

        double vw = Math.Max(0.0, vectorWeight);
        double bw = Math.Max(0.0, bm25Weight);
        if (vw <= 0.0 && bw <= 0.0)
        {
            vw = 1.0;
            bw = 1.0;
        }

        var vectorScores = new double[n];
        for (int i = 0; i < n; i++)
        {
            vectorScores[i] = CosineSimilarity(queryEmbedding, corpus[i].Embedding);
        }

        var bm25Scores = ComputeBm25Scores(query, corpus);

        var vectorOrder = Enumerable.Range(0, n)
            .OrderByDescending(i => vectorScores[i])
            .ToArray();
        var bm25Order = Enumerable.Range(0, n)
            .OrderByDescending(i => bm25Scores[i])
            .ToArray();

        var vectorRank = new int[n];
        var bm25Rank = new int[n];
        for (int rank = 0; rank < n; rank++)
        {
            vectorRank[vectorOrder[rank]] = rank + 1;
            bm25Rank[bm25Order[rank]] = rank + 1;
        }

        var fused = new List<(int Index, double RrfScore)>(n);
        for (int i = 0; i < n; i++)
        {
            double rrf = (vw / (RrfK + vectorRank[i])) + (bw / (RrfK + bm25Rank[i]));
            double score = rrf + (bm25Scores[i] > 0 ? 1e-4 : 0.0);
            fused.Add((i, score));
        }

        return fused
            .OrderByDescending(x => x.RrfScore)
            .ThenByDescending(x => bm25Scores[x.Index])
            .ThenByDescending(x => vectorScores[x.Index])
            .Take(topK)
            .Select(x =>
            {
                var chunk = corpus[x.Index];
                return new CitationDto(
                    chunk.DocumentId,
                    chunk.DocumentTitle,
                    chunk.PageNumber,
                    chunk.ChunkIndex,
                    BuildSnippet(chunk.Content),
                    Math.Round(x.RrfScore, 6),
                    Math.Round(vectorScores[x.Index], 4),
                    Math.Round(bm25Scores[x.Index], 4));
            })
            .ToList();
    }

    public static string SynthesizeAnswer(string query, IReadOnlyList<CitationDto> citations)
    {
        if (citations.Count == 0)
        {
            return $"No indexed evidence was found for \"{query}\" within the active tenant workspace.";
        }

        var sb = new StringBuilder();
        sb.Append($"Based on {citations.Count} retrieved source(s) for \"{query}\": ");
        int limit = Math.Min(3, citations.Count);
        for (int i = 0; i < limit; i++)
        {
            var c = citations[i];
            if (i > 0)
            {
                sb.Append(' ');
            }
            sb.Append($"[{i + 1}] ({c.Title}, p.{c.PageNumber}): {c.Snippet}");
        }
        return sb.ToString();
    }

    private static string BuildSnippet(string content)
    {
        const int maxLen = 240;
        var clean = content.ReplaceLineEndings(" ").Trim();
        return clean.Length <= maxLen ? clean : string.Concat(clean.AsSpan(0, maxLen - 3), "...");
    }
}

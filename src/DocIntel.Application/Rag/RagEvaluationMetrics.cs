namespace DocIntel.Application.Rag;

/// <summary>
/// Single query evaluation input pairing retrieved document IDs (in rank order)
/// with ground-truth relevant document IDs.
/// </summary>
public sealed record QueryEvaluationCase(
    string Query,
    IReadOnlyList<Guid> RetrievedDocumentIds,
    IReadOnlySet<Guid> RelevantDocumentIds);

/// <summary>
/// Per-query retrieval quality metrics computed at a given cutoff K.
/// </summary>
public sealed record QueryEvaluationResult(
    string Query,
    double RecallAtK,
    double ReciprocalRank,
    double NdcgAtK,
    double CitationPrecision);

/// <summary>
/// Aggregate RAG evaluation report across a dataset of queries.
/// </summary>
public sealed record EvaluationReport(
    int TotalQueries,
    int K,
    double MeanRecallAtK,
    double MeanReciprocalRank,
    double MeanNdcgAtK,
    double MeanCitationPrecision,
    IReadOnlyList<QueryEvaluationResult> QueryResults);

/// <summary>
/// Standard information-retrieval evaluation metrics for RAG pipelines:
/// Recall@K, Mean Reciprocal Rank (MRR), NDCG@K, and Citation Precision.
/// </summary>
public static class RagEvaluationMetrics
{
    public static double RecallAtK(
        IReadOnlyList<Guid> retrievedDocumentIds,
        IReadOnlySet<Guid> relevantDocumentIds,
        int k)
    {
        ArgumentNullException.ThrowIfNull(retrievedDocumentIds);
        ArgumentNullException.ThrowIfNull(relevantDocumentIds);

        if (k <= 0 || retrievedDocumentIds.Count == 0 || relevantDocumentIds.Count == 0)
        {
            return 0.0;
        }

        int limit = Math.Min(k, retrievedDocumentIds.Count);
        var matchedRelevant = new HashSet<Guid>();

        for (int i = 0; i < limit; i++)
        {
            var docId = retrievedDocumentIds[i];
            if (relevantDocumentIds.Contains(docId))
            {
                matchedRelevant.Add(docId);
            }
        }

        return (double)matchedRelevant.Count / relevantDocumentIds.Count;
    }

    public static double ReciprocalRank(
        IReadOnlyList<Guid> retrievedDocumentIds,
        IReadOnlySet<Guid> relevantDocumentIds)
    {
        ArgumentNullException.ThrowIfNull(retrievedDocumentIds);
        ArgumentNullException.ThrowIfNull(relevantDocumentIds);

        if (retrievedDocumentIds.Count == 0 || relevantDocumentIds.Count == 0)
        {
            return 0.0;
        }

        for (int i = 0; i < retrievedDocumentIds.Count; i++)
        {
            if (relevantDocumentIds.Contains(retrievedDocumentIds[i]))
            {
                return 1.0 / (i + 1);
            }
        }

        return 0.0;
    }

    public static double MeanReciprocalRank(IReadOnlyList<QueryEvaluationCase> cases)
    {
        ArgumentNullException.ThrowIfNull(cases);

        if (cases.Count == 0)
        {
            return 0.0;
        }

        double total = 0.0;
        for (int i = 0; i < cases.Count; i++)
        {
            total += ReciprocalRank(cases[i].RetrievedDocumentIds, cases[i].RelevantDocumentIds);
        }

        return total / cases.Count;
    }

    public static double NdcgAtK(
        IReadOnlyList<Guid> retrievedDocumentIds,
        IReadOnlySet<Guid> relevantDocumentIds,
        int k)
    {
        ArgumentNullException.ThrowIfNull(retrievedDocumentIds);
        ArgumentNullException.ThrowIfNull(relevantDocumentIds);

        if (k <= 0 || retrievedDocumentIds.Count == 0 || relevantDocumentIds.Count == 0)
        {
            return 0.0;
        }

        int limit = Math.Min(k, retrievedDocumentIds.Count);
        var seenRelevant = new HashSet<Guid>();
        double dcg = 0.0;

        for (int i = 0; i < limit; i++)
        {
            var docId = retrievedDocumentIds[i];
            if (relevantDocumentIds.Contains(docId) && seenRelevant.Add(docId))
            {
                dcg += 1.0 / Math.Log2(i + 2);
            }
        }

        int idealCount = Math.Min(k, relevantDocumentIds.Count);
        double idcg = 0.0;
        for (int i = 0; i < idealCount; i++)
        {
            idcg += 1.0 / Math.Log2(i + 2);
        }

        return idcg <= 0.0 ? 0.0 : dcg / idcg;
    }

    public static double CitationPrecision(
        IReadOnlyList<Guid> retrievedDocumentIds,
        IReadOnlySet<Guid> relevantDocumentIds,
        int? k = null)
    {
        ArgumentNullException.ThrowIfNull(retrievedDocumentIds);
        ArgumentNullException.ThrowIfNull(relevantDocumentIds);

        if (retrievedDocumentIds.Count == 0 || relevantDocumentIds.Count == 0)
        {
            return 0.0;
        }

        int limit = k.HasValue ? Math.Min(k.Value, retrievedDocumentIds.Count) : retrievedDocumentIds.Count;
        if (limit <= 0)
        {
            return 0.0;
        }

        int relevantCitations = 0;
        for (int i = 0; i < limit; i++)
        {
            if (relevantDocumentIds.Contains(retrievedDocumentIds[i]))
            {
                relevantCitations++;
            }
        }

        return (double)relevantCitations / limit;
    }

    public static EvaluationReport Evaluate(IReadOnlyList<QueryEvaluationCase> cases, int k)
    {
        ArgumentNullException.ThrowIfNull(cases);
        if (k <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(k), "Cutoff k must be positive.");
        }

        if (cases.Count == 0)
        {
            return new EvaluationReport(0, k, 0.0, 0.0, 0.0, 0.0, Array.Empty<QueryEvaluationResult>());
        }

        var results = new List<QueryEvaluationResult>(cases.Count);
        double sumRecall = 0.0;
        double sumRr = 0.0;
        double sumNdcg = 0.0;
        double sumPrecision = 0.0;

        foreach (var evalCase in cases)
        {
            double recall = RecallAtK(evalCase.RetrievedDocumentIds, evalCase.RelevantDocumentIds, k);
            double rr = ReciprocalRank(evalCase.RetrievedDocumentIds, evalCase.RelevantDocumentIds);
            double ndcg = NdcgAtK(evalCase.RetrievedDocumentIds, evalCase.RelevantDocumentIds, k);
            double precision = CitationPrecision(evalCase.RetrievedDocumentIds, evalCase.RelevantDocumentIds, k);

            sumRecall += recall;
            sumRr += rr;
            sumNdcg += ndcg;
            sumPrecision += precision;

            results.Add(new QueryEvaluationResult(
                evalCase.Query,
                Math.Round(recall, 6),
                Math.Round(rr, 6),
                Math.Round(ndcg, 6),
                Math.Round(precision, 6)));
        }

        int count = cases.Count;
        return new EvaluationReport(
            count,
            k,
            Math.Round(sumRecall / count, 6),
            Math.Round(sumRr / count, 6),
            Math.Round(sumNdcg / count, 6),
            Math.Round(sumPrecision / count, 6),
            results);
    }
}

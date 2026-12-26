using DocIntel.Application.Contracts;

namespace DocIntel.Application.Rag;

public sealed record QueryQualitySample(
    Guid QueryLogId,
    string QueryText,
    int ResultCount,
    Guid? PromptTemplateId,
    double? GroundingScore,
    double? TopRrfScore,
    IReadOnlyList<Guid> CitedDocumentIds,
    DateTimeOffset CreatedAt);

public sealed record FeedbackSample(
    Guid QueryLogId,
    short Rating,
    DateTimeOffset CreatedAt);

public static class RagQualityAnalyzer
{
    public const double LowRrfThreshold = 0.02;
    public const double LowGroundingThreshold = 0.60;

    public static RagQualityAnalyticsDto Analyze(
        string tenantSlug,
        IReadOnlyList<QueryQualitySample> queries,
        IReadOnlyList<FeedbackSample> feedback,
        IReadOnlyDictionary<Guid, string> templateNames,
        IReadOnlyDictionary<Guid, string> documentTitles,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(feedback);
        ArgumentNullException.ThrowIfNull(templateNames);
        ArgumentNullException.ThrowIfNull(documentTitles);

        int totalQueries = queries.Count;
        int totalFeedback = feedback.Count;
        int positiveFeedback = feedback.Count(f => f.Rating == 1);
        int negativeFeedback = feedback.Count(f => f.Rating == -1);
        double satisfactionRate = ComputePercentage(positiveFeedback, totalFeedback);

        var groundingScores = queries.Where(q => q.GroundingScore.HasValue).Select(q => q.GroundingScore!.Value).ToList();
        double avgGrounding = groundingScores.Count > 0 ? Math.Round(groundingScores.Average(), 4) : 0.0;

        var rrfScores = queries.Where(q => q.TopRrfScore.HasValue).Select(q => q.TopRrfScore!.Value).ToList();
        double avgTopRrf = rrfScores.Count > 0 ? Math.Round(rrfScores.Average(), 4) : 0.0;

        var feedbackByQuery = feedback
            .GroupBy(f => f.QueryLogId)
            .ToDictionary(
                g => g.Key,
                g => (Positive: g.Count(x => x.Rating == 1), Negative: g.Count(x => x.Rating == -1)));

        var templateMetrics = BuildTemplateMetrics(queries, feedbackByQuery, templateNames);
        var documentMetrics = BuildDocumentMetrics(queries, feedbackByQuery, documentTitles);
        var knowledgeGaps = DetectKnowledgeGaps(queries, feedbackByQuery);

        return new RagQualityAnalyticsDto(
            tenantSlug,
            from,
            to,
            totalQueries,
            totalFeedback,
            positiveFeedback,
            negativeFeedback,
            satisfactionRate,
            avgGrounding,
            avgTopRrf,
            templateMetrics,
            documentMetrics,
            knowledgeGaps);
    }

    private static List<TemplateQualityMetricDto> BuildTemplateMetrics(
        IReadOnlyList<QueryQualitySample> queries,
        Dictionary<Guid, (int Positive, int Negative)> feedbackByQuery,
        IReadOnlyDictionary<Guid, string> templateNames)
    {
        return queries
            .Where(q => q.PromptTemplateId.HasValue)
            .GroupBy(q => q.PromptTemplateId!.Value)
            .Select(g =>
            {
                int pos = 0;
                int neg = 0;
                foreach (var q in g)
                {
                    if (feedbackByQuery.TryGetValue(q.QueryLogId, out var counts))
                    {
                        pos += counts.Positive;
                        neg += counts.Negative;
                    }
                }

                var scores = g.Where(q => q.GroundingScore.HasValue).Select(q => q.GroundingScore!.Value).ToList();
                double avgGrounding = scores.Count > 0 ? Math.Round(scores.Average(), 4) : 0.0;
                string name = templateNames.TryGetValue(g.Key, out var resolved) ? resolved : "Deleted Template";

                return new TemplateQualityMetricDto(
                    g.Key,
                    name,
                    g.Count(),
                    pos,
                    neg,
                    ComputePercentage(pos, pos + neg),
                    avgGrounding);
            })
            .OrderByDescending(m => m.ExecutionCount)
            .ThenBy(m => m.TemplateName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<DocumentQualityMetricDto> BuildDocumentMetrics(
        IReadOnlyList<QueryQualitySample> queries,
        Dictionary<Guid, (int Positive, int Negative)> feedbackByQuery,
        IReadOnlyDictionary<Guid, string> documentTitles)
    {
        var acc = new Dictionary<Guid, (int Citations, int Positive, int Negative)>();

        foreach (var query in queries)
        {
            if (query.CitedDocumentIds.Count == 0)
            {
                continue;
            }

            feedbackByQuery.TryGetValue(query.QueryLogId, out var fb);
            foreach (var docId in query.CitedDocumentIds.Distinct())
            {
                acc.TryGetValue(docId, out var current);
                acc[docId] = (
                    current.Citations + 1,
                    current.Positive + fb.Positive,
                    current.Negative + fb.Negative);
            }
        }

        return acc
            .Select(kvp =>
            {
                string title = documentTitles.TryGetValue(kvp.Key, out var resolved) ? resolved : "Deleted Document";
                var (citations, pos, neg) = kvp.Value;
                return new DocumentQualityMetricDto(
                    kvp.Key,
                    title,
                    citations,
                    pos,
                    neg,
                    ComputePercentage(pos, pos + neg));
            })
            .OrderByDescending(d => d.CitationCount)
            .ThenBy(d => d.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<KnowledgeGapDto> DetectKnowledgeGaps(
        IReadOnlyList<QueryQualitySample> queries,
        Dictionary<Guid, (int Positive, int Negative)> feedbackByQuery)
    {
        var gaps = new List<KnowledgeGapDto>();

        var grouped = queries
            .Where(q => !string.IsNullOrWhiteSpace(q.QueryText))
            .GroupBy(q => q.QueryText.Trim(), StringComparer.OrdinalIgnoreCase);

        foreach (var group in grouped)
        {
            int pos = 0;
            int neg = 0;
            int zeroResults = 0;
            foreach (var q in group)
            {
                if (q.ResultCount == 0)
                {
                    zeroResults++;
                }

                if (feedbackByQuery.TryGetValue(q.QueryLogId, out var fb))
                {
                    pos += fb.Positive;
                    neg += fb.Negative;
                }
            }

            var rrfValues = group.Where(q => q.TopRrfScore.HasValue).Select(q => q.TopRrfScore!.Value).ToList();
            var groundingValues = group.Where(q => q.GroundingScore.HasValue).Select(q => q.GroundingScore!.Value).ToList();

            double avgRrf = rrfValues.Count > 0 ? Math.Round(rrfValues.Average(), 4) : 0.0;
            double avgGrounding = groundingValues.Count > 0 ? Math.Round(groundingValues.Average(), 4) : 0.0;

            var reasons = new List<string>();
            if (zeroResults > 0)
            {
                reasons.Add("No matching chunks");
            }
            if (neg >= 2)
            {
                reasons.Add("Repeated negative feedback");
            }
            else if (neg > pos && neg >= 1)
            {
                reasons.Add("Negative feedback");
            }
            if (rrfValues.Count > 0 && avgRrf < LowRrfThreshold)
            {
                reasons.Add("Low Hybrid RRF score");
            }
            if (groundingValues.Count > 0 && avgGrounding < LowGroundingThreshold)
            {
                reasons.Add("Low grounding score");
            }

            if (reasons.Count == 0)
            {
                continue;
            }

            var latest = group.OrderByDescending(q => q.CreatedAt).First();
            gaps.Add(new KnowledgeGapDto(
                latest.QueryText.Trim(),
                group.Count(),
                neg,
                avgRrf,
                avgGrounding,
                string.Join("; ", reasons),
                latest.CreatedAt));
        }

        return gaps
            .OrderByDescending(g => g.NegativeFeedbackCount)
            .ThenByDescending(g => g.OccurrenceCount)
            .ThenBy(g => g.AverageTopRrfScore)
            .ThenByDescending(g => g.LastAskedAt)
            .Take(20)
            .ToList();
    }

    private static double ComputePercentage(int numerator, int denominator) =>
        denominator > 0 ? Math.Round((double)numerator / denominator * 100.0, 2) : 0.0;
}

using System.Diagnostics.Metrics;

namespace DocIntel.Infrastructure.Telemetry;

public sealed class DocIntelMetrics
{
    public const string MeterName = "DocIntel.Rag";

    private readonly Counter<long> _documentsIngested;
    private readonly Counter<long> _tokensConsumed;
    private readonly Counter<long> _quotaRejections;
    private readonly Counter<long> _authFailures;
    private readonly Histogram<double> _queryLatencyMs;

    public DocIntelMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _documentsIngested = meter.CreateCounter<long>("docintel.documents.ingested", description: "Total documents ingested");
        _tokensConsumed = meter.CreateCounter<long>("docintel.tokens.consumed", description: "Total tokens consumed across ingestion and queries");
        _quotaRejections = meter.CreateCounter<long>("docintel.quota.rejections", description: "Total requests rejected due to tenant quota exhaustion");
        _authFailures = meter.CreateCounter<long>("docintel.auth.failures", description: "Total authentication and authorization failures");
        _queryLatencyMs = meter.CreateHistogram<double>("docintel.query.latency_ms", unit: "ms", description: "Hybrid RAG query execution latency in milliseconds");
    }

    public void RecordIngestion(string tenantSlug, int tokens)
    {
        _documentsIngested.Add(1, new KeyValuePair<string, object?>("tenant", tenantSlug));
        _tokensConsumed.Add(tokens, new KeyValuePair<string, object?>("tenant", tenantSlug), new KeyValuePair<string, object?>("operation", "ingest"));
    }

    public void RecordQuery(string tenantSlug, int tokens, double latencyMs)
    {
        _tokensConsumed.Add(tokens, new KeyValuePair<string, object?>("tenant", tenantSlug), new KeyValuePair<string, object?>("operation", "query"));
        _queryLatencyMs.Record(latencyMs, new KeyValuePair<string, object?>("tenant", tenantSlug));
    }

    public void RecordQuotaRejection(string tenantSlug)
    {
        _quotaRejections.Add(1, new KeyValuePair<string, object?>("tenant", tenantSlug));
    }

    public void RecordAuthFailure(string reason)
    {
        _authFailures.Add(1, new KeyValuePair<string, object?>("reason", reason));
    }
}

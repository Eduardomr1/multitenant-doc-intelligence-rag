using System.Diagnostics;

namespace DocIntel.Infrastructure.Telemetry;

public static class DocIntelTracing
{
    public const string SourceName = "DocIntel.Rag.Tracing";
    public static readonly ActivitySource Source = new(SourceName, "2.0.0");
}

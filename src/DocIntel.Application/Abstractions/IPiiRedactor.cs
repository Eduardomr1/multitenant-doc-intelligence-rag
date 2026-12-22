namespace DocIntel.Application.Abstractions;

public sealed record PiiFinding(string Category, int Count);

public sealed record RedactionResult(
    string RedactedText,
    IReadOnlyList<PiiFinding> Findings,
    int TotalRedactions,
    bool HadRedactions);

/// <summary>
/// Redacts personally identifiable information (PII) and sensitive secrets
/// from document chunks, user queries, or synthesized responses.
/// </summary>
public interface IPiiRedactor
{
    RedactionResult Redact(string text);
}

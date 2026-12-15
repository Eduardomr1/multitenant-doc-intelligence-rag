namespace DocIntel.Application.Abstractions;

/// <summary>
/// Represents the normalized text and structural metadata extracted from a raw document.
/// </summary>
/// <param name="NormalizedText">Normalized text ready for semantic chunking and BM25/vector indexing.</param>
/// <param name="DetectedSections">Top-level sections, headings, or column headers detected in the document.</param>
/// <param name="DetectedContentType">Canonical MIME content type resolved for the parsed document.</param>
public sealed record ParsedDocument(
    string NormalizedText,
    IReadOnlyList<string> DetectedSections,
    string DetectedContentType);

/// <summary>
/// Parses raw document payloads into normalized text with structural metadata for downstream RAG indexing.
/// </summary>
public interface IDocumentParser
{
    /// <summary>
    /// Determines whether this parser supports the specified MIME content type.
    /// </summary>
    bool CanParse(string contentType);

    /// <summary>
    /// Parses and normalizes raw document content for chunking and retrieval.
    /// </summary>
    ParsedDocument Parse(string rawContent, string contentType);

    /// <summary>
    /// Resolves the canonical MIME content type from a file name extension and/or fallback content type.
    /// </summary>
    string ResolveContentType(string? fileName, string? fallbackContentType = null);
}

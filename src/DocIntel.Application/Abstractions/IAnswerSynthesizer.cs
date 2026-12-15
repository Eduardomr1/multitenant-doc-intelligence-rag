using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

/// <summary>
/// Generates grounded natural-language answers from retrieved RAG citations,
/// supporting both single-shot synthesis and incremental token streaming (SSE).
/// </summary>
public interface IAnswerSynthesizer
{
    /// <summary>
    /// Identifier of the active synthesis backend (e.g., <c>local-extractive-v1</c> or <c>http-openai-gpt-4o-mini</c>).
    /// </summary>
    string ProviderName { get; }

    /// <summary>
    /// Synthesizes a complete grounded answer from the supplied citations.
    /// </summary>
    Task<string> SynthesizeAsync(
        string query,
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams answer token/phrase chunks incrementally for Server-Sent Events (SSE) delivery.
    /// </summary>
    IAsyncEnumerable<string> StreamAnswerAsync(
        string query,
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken = default);
}

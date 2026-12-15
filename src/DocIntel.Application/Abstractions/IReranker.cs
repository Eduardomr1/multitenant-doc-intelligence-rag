using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

/// <summary>
/// Second-stage reranker that re-scores first-stage hybrid search candidates
/// against the user query and returns the top-K highest-relevance citations.
/// </summary>
public interface IReranker
{
    IReadOnlyList<CitationDto> Rerank(string query, IReadOnlyList<CitationDto> candidates, int topK);
}

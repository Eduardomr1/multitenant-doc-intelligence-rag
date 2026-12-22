namespace DocIntel.Application.Abstractions;

/// <summary>
/// Result of expanding a user query with deterministic domain-specific synonyms
/// or acronym expansions while preserving the original query verbatim.
/// </summary>
public sealed record ExpandedQuery(
    string OriginalQuery,
    string ExpandedText,
    IReadOnlyList<string> AddedTerms);

/// <summary>
/// Deterministic query expander that enriches acronym-heavy or shorthand queries
/// with domain-relevant terms to improve lexical and hybrid retrieval recall.
/// </summary>
public interface IQueryExpander
{
    ExpandedQuery Expand(string query);
}

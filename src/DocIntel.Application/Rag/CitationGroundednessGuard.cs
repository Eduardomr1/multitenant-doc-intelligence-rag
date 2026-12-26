using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Security;

namespace DocIntel.Application.Rag;

public readonly record struct TenantChunkKey(Guid DocumentId, int ChunkIndex);

public sealed record CitationGuardResult(
    string SafeAnswer,
    IReadOnlyList<CitationDto> VerifiedCitations,
    CitationVerificationReport Verification,
    int RejectedCitationCount,
    int OutputPiiRedactions,
    int BlockedIndirectInjectionCitations);

/// <summary>
/// Pre-response verification guard ensuring every citation points to an existing
/// DocumentChunk belonging to the active tenant and complies with ADR-005
/// (PII redaction and indirect prompt-injection defense).
/// </summary>
public static class CitationGroundednessGuard
{
    public static CitationGuardResult Enforce(
        string answer,
        IReadOnlyList<CitationDto> citations,
        IReadOnlySet<TenantChunkKey> validTenantChunks,
        IPiiRedactor piiRedactor)
    {
        ArgumentNullException.ThrowIfNull(citations);
        ArgumentNullException.ThrowIfNull(validTenantChunks);
        ArgumentNullException.ThrowIfNull(piiRedactor);

        var verifiedCitations = new List<CitationDto>(citations.Count);
        int rejectedCount = 0;
        int blockedInjectionCount = 0;
        int totalPiiRedactions = 0;

        foreach (var citation in citations)
        {
            var chunkKey = new TenantChunkKey(citation.DocumentId, citation.ChunkIndex);
            if (!validTenantChunks.Contains(chunkKey))
            {
                rejectedCount++;
                continue;
            }

            var snippetSafety = PromptInjectionGuard.Evaluate(citation.Snippet);
            if (!snippetSafety.IsSafe)
            {
                blockedInjectionCount++;
                continue;
            }

            var snippetRedaction = piiRedactor.Redact(citation.Snippet);
            if (snippetRedaction.HadRedactions)
            {
                totalPiiRedactions += snippetRedaction.TotalRedactions;
                verifiedCitations.Add(citation with { Snippet = snippetRedaction.RedactedText });
            }
            else
            {
                verifiedCitations.Add(citation);
            }
        }

        string safeAnswer = answer ?? string.Empty;
        var answerRedaction = piiRedactor.Redact(safeAnswer);
        if (answerRedaction.HadRedactions)
        {
            totalPiiRedactions += answerRedaction.TotalRedactions;
            safeAnswer = answerRedaction.RedactedText;
        }

        var verification = CitationVerifier.Verify(safeAnswer, verifiedCitations);

        return new CitationGuardResult(
            safeAnswer,
            verifiedCitations,
            verification,
            rejectedCount,
            totalPiiRedactions,
            blockedInjectionCount);
    }
}

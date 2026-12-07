using System.Text.RegularExpressions;
using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Rag;

public sealed partial class SemanticChunker : ISemanticChunker
{
    private const int DefaultTokensPerLogicalPage = 350;

    [GeneratedRegex(@"\[Page\s+(\d+)\]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PageMarkerRegex();

    public IReadOnlyList<TextChunk> Chunk(
        string content,
        string contentType,
        int maxTokensPerChunk = 160,
        int overlapTokens = 32)
    {
        if (maxTokensPerChunk <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTokensPerChunk), "Chunk size must be positive.");
        }
        if (overlapTokens < 0 || overlapTokens >= maxTokensPerChunk)
        {
            throw new ArgumentOutOfRangeException(nameof(overlapTokens), "Overlap must be >= 0 and < maxTokensPerChunk.");
        }

        var normalized = TextTokenizer.NormalizeContent(content, contentType);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return Array.Empty<TextChunk>();
        }

        var tokens = TextTokenizer.TokenizeWithSpans(normalized);
        if (tokens.Count == 0)
        {
            return new[]
            {
                new TextChunk(0, 1, 0, normalized.Length, normalized.Trim(), 0)
            };
        }

        var pageMarkers = BuildPageLookup(normalized);
        var chunks = new List<TextChunk>();
        int step = maxTokensPerChunk - overlapTokens;
        int chunkIndex = 0;

        for (int startTokenIdx = 0; startTokenIdx < tokens.Count; startTokenIdx += step)
        {
            int endTokenIdx = Math.Min(startTokenIdx + maxTokensPerChunk - 1, tokens.Count - 1);

            // Try to snap endTokenIdx forward/backward slightly to a sentence boundary if not at the end.
            if (endTokenIdx < tokens.Count - 1)
            {
                int snapped = FindSentenceBoundary(normalized, tokens, startTokenIdx, endTokenIdx);
                if (snapped > startTokenIdx)
                {
                    endTokenIdx = snapped;
                }
            }

            int startOffset = tokens[startTokenIdx].StartOffset;
            int endOffset = tokens[endTokenIdx].EndOffset;
            string slice = normalized[startOffset..endOffset].Trim();
            int pageNumber = ResolvePageNumber(startOffset, startTokenIdx, pageMarkers);
            int tokenCount = endTokenIdx - startTokenIdx + 1;

            chunks.Add(new TextChunk(
                chunkIndex++,
                pageNumber,
                startOffset,
                endOffset,
                slice,
                tokenCount));

            if (endTokenIdx >= tokens.Count - 1)
            {
                break;
            }
        }

        return chunks;
    }

    private static int FindSentenceBoundary(
        string text,
        IReadOnlyList<TokenSpan> tokens,
        int startTokenIdx,
        int targetEndIdx)
    {
        int minIdx = Math.Max(startTokenIdx + 1, targetEndIdx - 20);
        for (int i = targetEndIdx; i >= minIdx; i--)
        {
            int after = tokens[i].EndOffset;
            if (after < text.Length && (text[after] == '.' || text[after] == '!' || text[after] == '?' || text[after] == '\n'))
            {
                return i;
            }
        }
        return targetEndIdx;
    }

    private static List<(int Offset, int Page)> BuildPageLookup(string text)
    {
        var markers = new List<(int Offset, int Page)>();
        int currentPage = 1;
        markers.Add((0, currentPage));

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\f')
            {
                currentPage++;
                markers.Add((i + 1, currentPage));
            }
        }

        foreach (Match m in PageMarkerRegex().Matches(text))
        {
            if (int.TryParse(m.Groups[1].Value, out int parsedPage) && parsedPage > 0)
            {
                markers.Add((m.Index, parsedPage));
            }
        }

        markers.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return markers;
    }

    private static int ResolvePageNumber(int charOffset, int tokenIndex, List<(int Offset, int Page)> markers)
    {
        if (markers.Count > 1)
        {
            int resolved = 1;
            foreach (var (offset, page) in markers)
            {
                if (offset <= charOffset)
                {
                    resolved = page;
                }
                else
                {
                    break;
                }
            }
            return resolved;
        }

        return (tokenIndex / DefaultTokensPerLogicalPage) + 1;
    }
}

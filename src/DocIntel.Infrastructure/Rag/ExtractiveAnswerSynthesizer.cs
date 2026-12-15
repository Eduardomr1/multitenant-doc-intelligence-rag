using System.Runtime.CompilerServices;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Rag;

namespace DocIntel.Infrastructure.Rag;

/// <summary>
/// Deterministic local extractive answer synthesizer backed by <see cref="HybridSearchEngine.SynthesizeAnswer"/>.
/// Requires zero external API keys and streams incremental word/phrase chunks for SSE responses.
/// </summary>
public sealed class ExtractiveAnswerSynthesizer : IAnswerSynthesizer
{
    private const int DefaultWordsPerChunk = 3;

    private readonly int _wordsPerChunk;
    private readonly TimeSpan _chunkDelay;

    public ExtractiveAnswerSynthesizer(int wordsPerChunk = DefaultWordsPerChunk, TimeSpan? chunkDelay = null)
    {
        _wordsPerChunk = Math.Max(1, wordsPerChunk);
        _chunkDelay = chunkDelay is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }

    public string ProviderName => "local-extractive-v1";

    public Task<string> SynthesizeAsync(
        string query,
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(citations);
        cancellationToken.ThrowIfCancellationRequested();

        string answer = HybridSearchEngine.SynthesizeAnswer(query ?? string.Empty, citations);
        return Task.FromResult(answer);
    }

    public async IAsyncEnumerable<string> StreamAnswerAsync(
        string query,
        IReadOnlyList<CitationDto> citations,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(citations);
        cancellationToken.ThrowIfCancellationRequested();

        string fullAnswer = HybridSearchEngine.SynthesizeAnswer(query ?? string.Empty, citations);
        if (string.IsNullOrEmpty(fullAnswer))
        {
            yield break;
        }

        foreach (string chunk in SplitIntoWordChunks(fullAnswer, _wordsPerChunk))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_chunkDelay > TimeSpan.Zero)
            {
                await Task.Delay(_chunkDelay, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
            }

            yield return chunk;
        }
    }

    /// <summary>
    /// Splits text into contiguous word/phrase chunks while preserving exact whitespace
    /// so concatenating all chunks reconstructs the original text verbatim.
    /// </summary>
    internal static IEnumerable<string> SplitIntoWordChunks(string text, int wordsPerChunk)
    {
        int safeWordsPerChunk = Math.Max(1, wordsPerChunk);
        int index = 0;
        int length = text.Length;

        while (index < length)
        {
            int start = index;
            int words = 0;

            while (index < length && words < safeWordsPerChunk)
            {
                while (index < length && char.IsWhiteSpace(text[index]))
                {
                    index++;
                }

                if (index < length)
                {
                    while (index < length && !char.IsWhiteSpace(text[index]))
                    {
                        index++;
                    }
                    words++;
                }

                while (index < length && char.IsWhiteSpace(text[index]))
                {
                    index++;
                }
            }

            yield return text[start..index];
        }
    }
}

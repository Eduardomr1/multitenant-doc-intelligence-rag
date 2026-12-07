namespace DocIntel.Application.Abstractions;

public sealed record TextChunk(
    int ChunkIndex,
    int PageNumber,
    int StartOffset,
    int EndOffset,
    string Content,
    int TokenCount);

public interface ISemanticChunker
{
    IReadOnlyList<TextChunk> Chunk(
        string content,
        string contentType,
        int maxTokensPerChunk = 160,
        int overlapTokens = 32);
}

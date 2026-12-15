using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Parsers;

/// <summary>
/// Fallback plain-text document parser for <c>text/plain</c> payloads.
/// Normalizes line endings and whitespace while preserving <c>[Page N]</c> and form-feed (<c>\f</c>) markers.
/// </summary>
public sealed class PlainTextDocumentParser : IDocumentParser
{
    public const string MediaType = "text/plain";

    private static readonly char[] LineTrimChars = [' ', '\t'];

    public bool CanParse(string contentType)
    {
        var mediaType = NormalizeMediaType(contentType);
        return string.Equals(mediaType, MediaType, StringComparison.OrdinalIgnoreCase);
    }

    public ParsedDocument Parse(string rawContent, string contentType)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return new ParsedDocument(string.Empty, Array.Empty<string>(), MediaType);
        }

        var normalizedLineEndings = StripBom(rawContent)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);

        var rawLines = normalizedLineEndings.Split('\n');
        var compacted = new List<string>(rawLines.Length);
        bool previousBlank = true;

        foreach (var rawLine in rawLines)
        {
            var trimmedEnd = rawLine.TrimEnd(LineTrimChars);
            if (trimmedEnd.Length == 0)
            {
                if (!previousBlank)
                {
                    compacted.Add(string.Empty);
                    previousBlank = true;
                }
            }
            else
            {
                compacted.Add(trimmedEnd);
                previousBlank = false;
            }
        }

        while (compacted.Count > 0 && compacted[^1].Length == 0)
        {
            compacted.RemoveAt(compacted.Count - 1);
        }

        return new ParsedDocument(string.Join('\n', compacted), Array.Empty<string>(), MediaType);
    }

    public string ResolveContentType(string? fileName, string? fallbackContentType = null) => MediaType;

    private static string StripBom(string value) =>
        value.Length > 0 && value[0] == '\uFEFF' ? value[1..] : value;

    private static string NormalizeMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return string.Empty;
        }

        int semicolonIndex = contentType.IndexOf(';');
        var mediaType = semicolonIndex >= 0 ? contentType[..semicolonIndex] : contentType;
        return mediaType.Trim().ToLowerInvariant();
    }
}

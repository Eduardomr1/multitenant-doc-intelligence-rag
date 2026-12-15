using System.Text.Json;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Rag;

namespace DocIntel.Application.Parsers;

/// <summary>
/// Parses structured JSON (<c>application/json</c>) payloads into flattened key-value lines
/// using <see cref="TextTokenizer.NormalizeContent"/> and extracts top-level JSON keys into
/// <see cref="ParsedDocument.DetectedSections"/>.
/// </summary>
public sealed class JsonDocumentParser : IDocumentParser
{
    public const string MediaType = "application/json";

    public bool CanParse(string contentType)
    {
        var mediaType = NormalizeMediaType(contentType);
        return string.Equals(mediaType, MediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "text/json", StringComparison.OrdinalIgnoreCase);
    }

    public ParsedDocument Parse(string rawContent, string contentType)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return new ParsedDocument(string.Empty, Array.Empty<string>(), MediaType);
        }

        var cleanInput = StripBom(rawContent);
        var normalizedText = TextTokenizer.NormalizeContent(cleanInput, MediaType);
        var sections = ExtractTopLevelKeys(cleanInput);

        return new ParsedDocument(normalizedText, sections, MediaType);
    }

    public string ResolveContentType(string? fileName, string? fallbackContentType = null)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName.Trim());
            if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
            {
                return MediaType;
            }
        }

        var fallback = NormalizeMediaType(fallbackContentType);
        if (string.IsNullOrEmpty(fallback) || CanParse(fallback))
        {
            return MediaType;
        }

        return fallback;
    }

    private static IReadOnlyList<string> ExtractTopLevelKeys(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Array.Empty<string>();
            }

            var keys = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.IsNullOrWhiteSpace(property.Name) && seen.Add(property.Name))
                {
                    keys.Add(property.Name);
                }
            }

            return keys;
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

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

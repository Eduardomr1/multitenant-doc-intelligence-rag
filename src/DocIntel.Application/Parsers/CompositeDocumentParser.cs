using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Parsers;

/// <summary>
/// Composite <see cref="IDocumentParser"/> that delegates parsing to specialized format parsers
/// (Markdown, CSV/TSV, JSON, and Plain Text fallback) and resolves canonical content types from file extensions.
/// </summary>
public sealed class CompositeDocumentParser : IDocumentParser
{
    private static readonly Dictionary<string, string> ExtensionContentTypeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [".md"] = MarkdownDocumentParser.MediaType,
        [".markdown"] = MarkdownDocumentParser.MediaType,
        [".csv"] = CsvDocumentParser.CsvMediaType,
        [".tsv"] = CsvDocumentParser.TsvMediaType,
        [".json"] = JsonDocumentParser.MediaType,
        [".txt"] = PlainTextDocumentParser.MediaType
    };

    private static readonly Dictionary<string, string> ContentTypeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [MarkdownDocumentParser.MediaType] = MarkdownDocumentParser.MediaType,
        ["text/x-markdown"] = MarkdownDocumentParser.MediaType,
        [CsvDocumentParser.CsvMediaType] = CsvDocumentParser.CsvMediaType,
        [CsvDocumentParser.TsvMediaType] = CsvDocumentParser.TsvMediaType,
        [CsvDocumentParser.TsvAliasMediaType] = CsvDocumentParser.TsvMediaType,
        [JsonDocumentParser.MediaType] = JsonDocumentParser.MediaType,
        ["text/json"] = JsonDocumentParser.MediaType,
        [PlainTextDocumentParser.MediaType] = PlainTextDocumentParser.MediaType
    };

    private readonly IReadOnlyList<IDocumentParser> _parsers;
    private readonly IDocumentParser _fallbackParser;

    public CompositeDocumentParser()
        : this(
        [
            new MarkdownDocumentParser(),
            new CsvDocumentParser(),
            new JsonDocumentParser(),
            new PlainTextDocumentParser()
        ])
    {
    }

    public CompositeDocumentParser(IEnumerable<IDocumentParser> parsers)
    {
        ArgumentNullException.ThrowIfNull(parsers);

        var specialized = new List<IDocumentParser>();
        IDocumentParser? plainFallback = null;

        foreach (var parser in parsers)
        {
            if (parser is null || parser is CompositeDocumentParser)
            {
                continue;
            }

            if (parser is PlainTextDocumentParser)
            {
                plainFallback ??= parser;
                continue;
            }

            specialized.Add(parser);
        }

        _fallbackParser = plainFallback ?? new PlainTextDocumentParser();
        specialized.Add(_fallbackParser);
        _parsers = specialized;
    }

    public bool CanParse(string contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        foreach (var parser in _parsers)
        {
            if (parser.CanParse(contentType))
            {
                return true;
            }
        }

        return false;
    }

    public ParsedDocument Parse(string rawContent, string contentType)
    {
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            foreach (var parser in _parsers)
            {
                if (parser.CanParse(contentType))
                {
                    return parser.Parse(rawContent, contentType);
                }
            }
        }

        return _fallbackParser.Parse(rawContent, PlainTextDocumentParser.MediaType);
    }

    public string ResolveContentType(string? fileName, string? fallbackContentType = null)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var extension = Path.GetExtension(fileName.Trim());
            if (!string.IsNullOrEmpty(extension)
                && ExtensionContentTypeMap.TryGetValue(extension, out var mappedContentType))
            {
                return mappedContentType;
            }
        }

        var normalizedFallback = NormalizeMediaType(fallbackContentType);
        if (!string.IsNullOrEmpty(normalizedFallback))
        {
            if (ContentTypeAliases.TryGetValue(normalizedFallback, out var canonicalType))
            {
                return canonicalType;
            }

            foreach (var parser in _parsers)
            {
                if (parser.CanParse(normalizedFallback))
                {
                    return parser.ResolveContentType(null, normalizedFallback);
                }
            }
        }

        return PlainTextDocumentParser.MediaType;
    }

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

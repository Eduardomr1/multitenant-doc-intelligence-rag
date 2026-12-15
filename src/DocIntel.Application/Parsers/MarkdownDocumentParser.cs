using System.Text.RegularExpressions;
using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Parsers;

/// <summary>
/// Parses Markdown documents, extracting ATX headings into <see cref="ParsedDocument.DetectedSections"/>
/// and preserving hierarchical heading breadcrumbs alongside <c>[Page N]</c> and form-feed (<c>\f</c>) markers.
/// </summary>
public sealed partial class MarkdownDocumentParser : IDocumentParser
{
    public const string MediaType = "text/markdown";

    private const int MaxHeadingDepth = 6;

    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s+(.+?)\s*(?:\s#+\s*)?$", RegexOptions.Compiled)]
    private static partial Regex AtxHeadingRegex();

    [GeneratedRegex(@"^\s*(\[Page\s+\d+\])(?:\s+(.*))?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex LeadingPageMarkerRegex();

    [GeneratedRegex(@"^\s*(`{3,}|~{3,})", RegexOptions.Compiled)]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"^\s*([-*_])(?:\s*\1){2,}\s*$", RegexOptions.Compiled)]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^\s*\|?(?:\s*:?-{3,}:?\s*\|)+\s*:?-{3,}:?\s*\|?\s*$", RegexOptions.Compiled)]
    private static partial Regex TableSeparatorRegex();

    [GeneratedRegex(@"^\s*(?:>\s*)+", RegexOptions.Compiled)]
    private static partial Regex BlockquotePrefixRegex();

    [GeneratedRegex(@"^\s*[-*+]\s+", RegexOptions.Compiled)]
    private static partial Regex UnorderedListBulletRegex();

    [GeneratedRegex(@"!\[([^\]]*)\]\([^)]+\)", RegexOptions.Compiled)]
    private static partial Regex ImageRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)", RegexOptions.Compiled)]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.Compiled)]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"(\*\*|__)(?=\S)(.+?)(?<=\S)\1", RegexOptions.Compiled)]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~", RegexOptions.Compiled)]
    private static partial Regex StrikethroughRegex();

    [GeneratedRegex(@"(?<!\*)\*(?=\S)([^*]+?)(?<=\S)\*(?!\*)", RegexOptions.Compiled)]
    private static partial Regex ItalicRegex();

    public bool CanParse(string contentType)
    {
        var mediaType = NormalizeMediaType(contentType);
        return string.Equals(mediaType, MediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "text/x-markdown", StringComparison.OrdinalIgnoreCase);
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

        var headingStack = new string?[MaxHeadingDepth];
        var detectedSections = new List<string>();
        var seenSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outputLines = new List<string>();

        bool inCodeBlock = false;
        char activeFenceChar = '\0';
        int activeFenceLength = 0;

        foreach (var rawLine in normalizedLineEndings.Split('\n'))
        {
            if (rawLine.Contains('\f'))
            {
                var segments = rawLine.Split('\f');
                for (int i = 0; i < segments.Length; i++)
                {
                    if (segments[i].Length > 0)
                    {
                        ProcessLine(
                            segments[i],
                            headingStack,
                            detectedSections,
                            seenSections,
                            outputLines,
                            ref inCodeBlock,
                            ref activeFenceChar,
                            ref activeFenceLength);
                    }

                    if (i < segments.Length - 1)
                    {
                        outputLines.Add("\f");
                    }
                }
            }
            else
            {
                ProcessLine(
                    rawLine,
                    headingStack,
                    detectedSections,
                    seenSections,
                    outputLines,
                    ref inCodeBlock,
                    ref activeFenceChar,
                    ref activeFenceLength);
            }
        }

        var normalizedText = JoinCleanLines(outputLines);
        return new ParsedDocument(normalizedText, detectedSections, MediaType);
    }

    public string ResolveContentType(string? fileName, string? fallbackContentType = null)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName.Trim());
            if (string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".markdown", StringComparison.OrdinalIgnoreCase))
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

    private static void ProcessLine(
        string line,
        string?[] headingStack,
        List<string> detectedSections,
        HashSet<string> seenSections,
        List<string> outputLines,
        ref bool inCodeBlock,
        ref char activeFenceChar,
        ref int activeFenceLength)
    {
        var fenceMatch = CodeFenceRegex().Match(line);
        if (fenceMatch.Success)
        {
            var fence = fenceMatch.Groups[1].Value;
            if (!inCodeBlock)
            {
                inCodeBlock = true;
                activeFenceChar = fence[0];
                activeFenceLength = fence.Length;
                return;
            }

            if (fence[0] == activeFenceChar && fence.Length >= activeFenceLength)
            {
                inCodeBlock = false;
                activeFenceChar = '\0';
                activeFenceLength = 0;
                return;
            }
        }

        if (inCodeBlock)
        {
            outputLines.Add(line.TrimEnd());
            return;
        }

        if (string.IsNullOrWhiteSpace(line))
        {
            outputLines.Add(string.Empty);
            return;
        }

        if (HorizontalRuleRegex().IsMatch(line) || TableSeparatorRegex().IsMatch(line))
        {
            outputLines.Add(string.Empty);
            return;
        }

        var workingLine = line;
        var pageMatch = LeadingPageMarkerRegex().Match(workingLine);
        if (pageMatch.Success)
        {
            var pageMarker = pageMatch.Groups[1].Value;
            var remainder = pageMatch.Groups[2].Value.Trim();

            if (string.IsNullOrEmpty(remainder))
            {
                outputLines.Add(pageMarker);
                return;
            }

            if (AtxHeadingRegex().IsMatch(remainder))
            {
                outputLines.Add(pageMarker);
                workingLine = remainder;
            }
            else
            {
                outputLines.Add($"{pageMarker} {CleanInlineMarkdown(remainder)}");
                return;
            }
        }

        var headingMatch = AtxHeadingRegex().Match(workingLine);
        if (headingMatch.Success)
        {
            int level = headingMatch.Groups[1].Value.Length;
            var cleanTitle = CleanInlineMarkdown(headingMatch.Groups[2].Value).Trim();
            if (!string.IsNullOrEmpty(cleanTitle))
            {
                headingStack[level - 1] = cleanTitle;
                for (int i = level; i < headingStack.Length; i++)
                {
                    headingStack[i] = null;
                }

                if (seenSections.Add(cleanTitle))
                {
                    detectedSections.Add(cleanTitle);
                }

                var breadcrumb = BuildBreadcrumb(headingStack, level);
                outputLines.Add($"Section: {breadcrumb}");
            }

            return;
        }

        var cleanedBodyLine = CleanBodyLine(workingLine);
        if (!string.IsNullOrWhiteSpace(cleanedBodyLine))
        {
            outputLines.Add(cleanedBodyLine);
        }
    }

    private static string BuildBreadcrumb(string?[] headingStack, int currentLevel)
    {
        var parts = new List<string>(currentLevel);
        for (int i = 0; i < currentLevel; i++)
        {
            if (!string.IsNullOrWhiteSpace(headingStack[i]))
            {
                parts.Add(headingStack[i]!);
            }
        }

        return string.Join(" > ", parts);
    }

    private static string CleanBodyLine(string line)
    {
        var text = BlockquotePrefixRegex().Replace(line, string.Empty);
        text = UnorderedListBulletRegex().Replace(text, string.Empty);

        var trimmed = text.Trim();
        if (trimmed.StartsWith('|') && trimmed.EndsWith('|') && trimmed.Length > 2)
        {
            var cells = trimmed[1..^1]
                .Split('|')
                .Select(c => CleanInlineMarkdown(c).Trim())
                .Where(c => c.Length > 0);
            return string.Join(" | ", cells);
        }

        return CleanInlineMarkdown(trimmed);
    }

    private static string CleanInlineMarkdown(string text)
    {
        var result = ImageRegex().Replace(text, "$1");
        result = LinkRegex().Replace(result, "$1");
        result = InlineCodeRegex().Replace(result, "$1");
        result = BoldRegex().Replace(result, "$2");
        result = StrikethroughRegex().Replace(result, "$1");
        result = ItalicRegex().Replace(result, "$1");
        return result.Trim();
    }

    private static string JoinCleanLines(List<string> lines)
    {
        var compacted = new List<string>(lines.Count);
        bool previousBlank = true;

        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                if (!previousBlank)
                {
                    compacted.Add(string.Empty);
                    previousBlank = true;
                }
            }
            else
            {
                compacted.Add(line);
                previousBlank = false;
            }
        }

        while (compacted.Count > 0 && compacted[^1].Length == 0)
        {
            compacted.RemoveAt(compacted.Count - 1);
        }

        return string.Join('\n', compacted);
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

using System.Globalization;
using System.Text;
using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Parsers;

/// <summary>
/// Parses RFC 4180 CSV (<c>text/csv</c>) and TSV (<c>text/tab-separated-values</c> / <c>text/tsv</c>) documents,
/// detecting header rows and emitting structured <c>Header: Value | Header2: Value2</c> lines for BM25 and chunking.
/// </summary>
public sealed class CsvDocumentParser : IDocumentParser
{
    public const string CsvMediaType = "text/csv";
    public const string TsvMediaType = "text/tab-separated-values";
    public const string TsvAliasMediaType = "text/tsv";

    private static readonly string[] IsoDateFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-ddTHH:mm:ssZ",
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy/MM/dd",
        "MM/dd/yyyy"
    ];

    public bool CanParse(string contentType)
    {
        var mediaType = NormalizeMediaType(contentType);
        return string.Equals(mediaType, CsvMediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, TsvMediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, TsvAliasMediaType, StringComparison.OrdinalIgnoreCase);
    }

    public ParsedDocument Parse(string rawContent, string contentType)
    {
        var mediaType = NormalizeMediaType(contentType);
        bool isTsv = string.Equals(mediaType, TsvMediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, TsvAliasMediaType, StringComparison.OrdinalIgnoreCase);

        var canonicalContentType = isTsv ? TsvMediaType : CsvMediaType;
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return new ParsedDocument(string.Empty, Array.Empty<string>(), canonicalContentType);
        }

        char delimiter = isTsv ? '\t' : ',';
        var input = StripBom(rawContent);
        var records = ParseRecords(input, delimiter);
        if (records.Count == 0)
        {
            return new ParsedDocument(string.Empty, Array.Empty<string>(), canonicalContentType);
        }

        bool hasHeader = IsHeaderRow(records);
        IReadOnlyList<string> headers;
        IReadOnlyList<string> detectedSections;
        int startRowIndex;

        if (hasHeader)
        {
            var headerRow = records[0];
            var resolvedHeaders = new string[headerRow.Count];
            var sectionList = new List<string>(headerRow.Count);
            for (int i = 0; i < headerRow.Count; i++)
            {
                if (string.IsNullOrEmpty(headerRow[i]))
                {
                    resolvedHeaders[i] = $"Column {i + 1}";
                }
                else
                {
                    resolvedHeaders[i] = headerRow[i];
                    sectionList.Add(headerRow[i]);
                }
            }

            headers = resolvedHeaders;
            detectedSections = sectionList;
            startRowIndex = 1;
        }
        else
        {
            int maxColumns = 0;
            foreach (var row in records)
            {
                if (row.Count > maxColumns)
                {
                    maxColumns = row.Count;
                }
            }

            var syntheticHeaders = new string[maxColumns];
            for (int i = 0; i < maxColumns; i++)
            {
                syntheticHeaders[i] = $"Column {i + 1}";
            }

            headers = syntheticHeaders;
            detectedSections = Array.Empty<string>();
            startRowIndex = 0;
        }

        var outputLines = new List<string>(records.Count - startRowIndex);
        for (int rowIndex = startRowIndex; rowIndex < records.Count; rowIndex++)
        {
            var row = records[rowIndex];
            var pairs = new List<string>(row.Count);
            for (int colIndex = 0; colIndex < row.Count; colIndex++)
            {
                var value = row[colIndex];
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                var header = colIndex < headers.Count ? headers[colIndex] : $"Column {colIndex + 1}";
                pairs.Add($"{header}: {value}");
            }

            if (pairs.Count > 0)
            {
                outputLines.Add(string.Join(" | ", pairs));
            }
        }

        return new ParsedDocument(
            string.Join('\n', outputLines),
            detectedSections,
            canonicalContentType);
    }

    public string ResolveContentType(string? fileName, string? fallbackContentType = null)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName.Trim());
            if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                return CsvMediaType;
            }

            if (string.Equals(ext, ".tsv", StringComparison.OrdinalIgnoreCase))
            {
                return TsvMediaType;
            }
        }

        var fallback = NormalizeMediaType(fallbackContentType);
        if (string.Equals(fallback, TsvMediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fallback, TsvAliasMediaType, StringComparison.OrdinalIgnoreCase))
        {
            return TsvMediaType;
        }

        if (string.IsNullOrEmpty(fallback) || string.Equals(fallback, CsvMediaType, StringComparison.OrdinalIgnoreCase))
        {
            return CsvMediaType;
        }

        return fallback;
    }

    private static List<List<string>> ParseRecords(string input, char delimiter)
    {
        var records = new List<List<string>>();
        var currentRecord = new List<string>();
        var currentField = new StringBuilder();
        bool inQuotes = false;
        bool fieldStarted = false;

        for (int i = 0; i < input.Length; i++)
        {
            char ch = input[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < input.Length && input[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(ch);
                }

                continue;
            }

            if (!fieldStarted && ch == '"')
            {
                currentField.Clear();
                inQuotes = true;
                fieldStarted = true;
                continue;
            }

            if (ch == delimiter)
            {
                currentRecord.Add(NormalizeCellValue(currentField.ToString()));
                currentField.Clear();
                fieldStarted = false;
                continue;
            }

            if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < input.Length && input[i + 1] == '\n')
                {
                    i++;
                }

                currentRecord.Add(NormalizeCellValue(currentField.ToString()));
                currentField.Clear();
                fieldStarted = false;

                if (HasNonEmptyField(currentRecord))
                {
                    records.Add(currentRecord);
                }

                currentRecord = new List<string>();
                continue;
            }

            currentField.Append(ch);
            if (ch != ' ')
            {
                fieldStarted = true;
            }
        }

        if (fieldStarted || currentField.Length > 0 || currentRecord.Count > 0)
        {
            currentRecord.Add(NormalizeCellValue(currentField.ToString()));
            if (HasNonEmptyField(currentRecord))
            {
                records.Add(currentRecord);
            }
        }

        return records;
    }

    private static bool HasNonEmptyField(List<string> record)
    {
        foreach (var field in record)
        {
            if (field.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsHeaderRow(List<List<string>> records)
    {
        if (records.Count < 2)
        {
            return false;
        }

        var firstRow = records[0];
        var seenHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int nonEmptyCount = 0;

        foreach (var cell in firstRow)
        {
            if (cell.Length == 0)
            {
                continue;
            }

            nonEmptyCount++;
            if (cell.Length > 100 || LooksLikeDataValue(cell) || !seenHeaders.Add(cell))
            {
                return false;
            }
        }

        return nonEmptyCount > 0;
    }

    private static bool LooksLikeDataValue(string value)
    {
        if (bool.TryParse(value, out _))
        {
            return true;
        }

        var strippedNumeric = value.TrimStart('$', '€', '£').TrimEnd('%');
        if (double.TryParse(
            strippedNumeric,
            NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture,
            out _))
        {
            return true;
        }

        if (DateTimeOffset.TryParseExact(
            value,
            IsoDateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _))
        {
            return true;
        }

        return false;
    }

    private static string NormalizeCellValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        if (!trimmed.Contains('\r') && !trimmed.Contains('\n'))
        {
            return trimmed;
        }

        var sb = new StringBuilder(trimmed.Length);
        bool lastWasSpace = false;
        foreach (char ch in trimmed)
        {
            if (ch == '\r' || ch == '\n')
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                lastWasSpace = ch == ' ';
            }
        }

        return sb.ToString().Trim();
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

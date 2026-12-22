using System.Text.RegularExpressions;
using DocIntel.Application.Abstractions;

namespace DocIntel.Application.Security;

/// <summary>
/// Regex-based PII and secret redactor backed by source-generated compiled regular expressions
/// with Luhn checksum validation for payment card numbers to prevent false positives on numeric IDs.
/// </summary>
public sealed partial class RegexPiiRedactor : IPiiRedactor
{
    private const int RegexTimeoutMs = 1000;

    private const string SecretCategory = "SECRET";
    private const string EmailCategory = "EMAIL";
    private const string CreditCardCategory = "CREDIT_CARD";
    private const string SsnCategory = "SSN";
    private const string IpCategory = "IP";
    private const string PhoneCategory = "PHONE";

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])(?:sk-[A-Za-z0-9_-]{12,}|sk_(?:live|test)_[A-Za-z0-9_-]{12,}|di_[A-Za-z0-9]{2,}_[A-Za-z0-9_-]{4,}|eyJ[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]{4,})(?![A-Za-z0-9_-])",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex SecretRegex();

    [GeneratedRegex(
        @"\b[A-Za-z0-9_%+-]+(?:\.[A-Za-z0-9_%+-]+)*@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}\b",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(
        @"(?<!\d)(?:\d{13,19}|\d{4}(?:-\d{1,6}){2,4}|\d{4}(?: \d{1,6}){2,4})(?!\d)",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex CreditCardCandidateRegex();

    [GeneratedRegex(
        @"(?<!\d-)\b\d{3}-\d{2}-\d{4}\b(?!-\d)",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex SsnRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9])(?<!\d\.)(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?![A-Za-z0-9])(?!\.\d)",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(
        @"(?<!\d)(?<!\d[-.])(?:\+[1-9]\d{0,2}[\s.-]?\(\d{2,4}\)[\s.-]?\d{3,4}[\s.-]?\d{4}|\+[1-9]\d{0,2}(?:[-.]\d{2,4}){2,4}|\+[1-9]\d{0,2}(?: \d{2,4}){2,4}|\+[1-9]\d{9,14}|(?:1[\s.-]?)?\(\d{3}\)[\s.-]?\d{3}[\s.-]\d{4}|(?:1[-.])?\d{3}[-.]\d{3}[-.]\d{4})(?!\d)(?![-.]\d)",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex PhoneRegex();

    public RedactionResult Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new RedactionResult(text ?? string.Empty, Array.Empty<PiiFinding>(), 0, false);
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        string current = text;

        current = ApplyRule(current, SecretRegex(), SecretCategory, "[REDACTED:SECRET]", counts);
        current = ApplyRule(current, EmailRegex(), EmailCategory, "[REDACTED:EMAIL]", counts);
        current = ApplyRule(current, CreditCardCandidateRegex(), CreditCardCategory, "[REDACTED:CREDIT_CARD]", counts, IsValidLuhnMatch);
        current = ApplyRule(current, SsnRegex(), SsnCategory, "[REDACTED:SSN]", counts);
        current = ApplyRule(current, Ipv4Regex(), IpCategory, "[REDACTED:IP]", counts);
        current = ApplyRule(current, PhoneRegex(), PhoneCategory, "[REDACTED:PHONE]", counts, IsValidPhoneMatch);

        if (counts.Count == 0)
        {
            return new RedactionResult(current, Array.Empty<PiiFinding>(), 0, false);
        }

        var findings = counts
            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
            .Select(static kv => new PiiFinding(kv.Key, kv.Value))
            .ToArray();

        int totalRedactions = 0;
        for (int i = 0; i < findings.Length; i++)
        {
            totalRedactions += findings[i].Count;
        }

        return new RedactionResult(current, findings, totalRedactions, true);
    }

    private static string ApplyRule(
        string input,
        Regex regex,
        string category,
        string placeholder,
        Dictionary<string, int> counts,
        Func<Match, bool>? predicate = null)
    {
        int matched = 0;
        string replaced = regex.Replace(input, match =>
        {
            if (predicate is not null && !predicate(match))
            {
                return match.Value;
            }

            matched++;
            return placeholder;
        });

        if (matched > 0)
        {
            counts[category] = counts.TryGetValue(category, out int existing) ? existing + matched : matched;
        }

        return replaced;
    }

    private static bool IsValidLuhnMatch(Match match) => IsValidLuhn(match.ValueSpan);

    private static bool IsValidLuhn(ReadOnlySpan<char> candidate)
    {
        int sum = 0;
        int digitCount = 0;
        bool doubleDigit = false;
        bool anyNonZero = false;

        for (int i = candidate.Length - 1; i >= 0; i--)
        {
            char ch = candidate[i];
            if (ch is ' ' or '-')
            {
                continue;
            }

            if (ch < '0' || ch > '9')
            {
                return false;
            }

            int digit = ch - '0';
            if (digit != 0)
            {
                anyNonZero = true;
            }

            if (doubleDigit)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubleDigit = !doubleDigit;
            digitCount++;
        }

        return anyNonZero && digitCount is >= 13 and <= 19 && sum % 10 == 0;
    }

    private static bool IsValidPhoneMatch(Match match)
    {
        ReadOnlySpan<char> span = match.ValueSpan;
        int digitCount = 0;
        for (int i = 0; i < span.Length; i++)
        {
            if (char.IsAsciiDigit(span[i]))
            {
                digitCount++;
            }
        }

        bool isInternational = span.Length > 0 && span[0] == '+';
        return isInternational
            ? digitCount is >= 8 and <= 15
            : digitCount is 10 or 11;
    }
}

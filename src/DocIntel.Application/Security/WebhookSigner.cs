using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DocIntel.Application.Security;

/// <summary>
/// Computes and verifies HMAC-SHA256 webhook signature headers (<c>t=&lt;unix&gt;,v1=&lt;hex&gt;</c>)
/// with constant-time comparison and replay-window enforcement.
/// </summary>
public static class WebhookSigner
{
    public const string SignatureHeaderName = "X-DocIntel-Signature";
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    public static string ComputeSignatureHeader(string payload, string secret, DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        long unixTimestamp = timestamp.ToUnixTimeSeconds();
        string hexHmac = ComputeHmacHex(unixTimestamp, payload, secret);
        return string.Create(CultureInfo.InvariantCulture, $"t={unixTimestamp},v1={hexHmac}");
    }

    public static bool VerifySignatureHeader(
        string payload,
        string secret,
        string signatureHeader,
        DateTimeOffset utcNow,
        TimeSpan? tolerance = null)
    {
        if (payload is null ||
            string.IsNullOrWhiteSpace(secret) ||
            string.IsNullOrWhiteSpace(signatureHeader))
        {
            return false;
        }

        TimeSpan window = tolerance ?? DefaultTolerance;
        if (window < TimeSpan.Zero)
        {
            return false;
        }

        long? parsedTimestamp = null;
        List<string>? candidateSignatures = null;

        foreach (string rawPart in signatureHeader.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int separatorIndex = rawPart.IndexOf('=');
            if (separatorIndex <= 0 || separatorIndex == rawPart.Length - 1)
            {
                return false;
            }

            string key = rawPart[..separatorIndex].Trim();
            string value = rawPart[(separatorIndex + 1)..].Trim();

            if (string.Equals(key, "t", StringComparison.Ordinal))
            {
                if (parsedTimestamp.HasValue ||
                    !long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long ts))
                {
                    return false;
                }

                parsedTimestamp = ts;
            }
            else if (string.Equals(key, "v1", StringComparison.Ordinal))
            {
                candidateSignatures ??= new List<string>(1);
                candidateSignatures.Add(value);
            }
        }

        if (!parsedTimestamp.HasValue || candidateSignatures is null || candidateSignatures.Count == 0)
        {
            return false;
        }

        decimal elapsedSeconds = Math.Abs((decimal)utcNow.ToUnixTimeSeconds() - parsedTimestamp.Value);
        if (elapsedSeconds > (decimal)window.TotalSeconds)
        {
            return false;
        }

        string expectedHex = ComputeHmacHex(parsedTimestamp.Value, payload, secret);
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedHex);

        bool matched = false;
        foreach (string candidate in candidateSignatures)
        {
            byte[] providedBytes = Encoding.UTF8.GetBytes(candidate.ToLowerInvariant());
            if (expectedBytes.Length == providedBytes.Length &&
                CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
            {
                matched = true;
            }
        }

        return matched;
    }

    private static string ComputeHmacHex(long unixTimestamp, string payload, string secret)
    {
        byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
        string signedContent = string.Create(CultureInfo.InvariantCulture, $"{unixTimestamp}.{payload}");
        byte[] messageBytes = Encoding.UTF8.GetBytes(signedContent);
        byte[] mac = HMACSHA256.HashData(keyBytes, messageBytes);
        return Convert.ToHexStringLower(mac);
    }
}

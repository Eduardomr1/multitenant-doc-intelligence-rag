using System.Security.Cryptography;
using System.Text;

namespace DocIntel.Application.Security;

public static class ApiKeyHasher
{
    public const int PrefixLength = 12;

    public static string ComputeHash(string rawApiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawApiKey);
        byte[] bytes = Encoding.UTF8.GetBytes(rawApiKey.Trim());
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    public static string ExtractPrefix(string rawApiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawApiKey);
        string trimmed = rawApiKey.Trim();
        return trimmed.Length <= PrefixLength ? trimmed : trimmed[..PrefixLength];
    }

    public static bool VerifyConstantTime(string rawApiKey, string expectedHexHash)
    {
        if (string.IsNullOrWhiteSpace(rawApiKey) || string.IsNullOrWhiteSpace(expectedHexHash))
        {
            return false;
        }

        string computed = ComputeHash(rawApiKey);
        byte[] computedBytes = Encoding.ASCII.GetBytes(computed);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(expectedHexHash.Trim().ToLowerInvariant());

        return computedBytes.Length == expectedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(computedBytes, expectedBytes);
    }
}

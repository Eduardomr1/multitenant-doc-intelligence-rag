using System.Security.Cryptography;
using System.Text;

namespace DocIntel.Application.Rag;

public static class ContentHasher
{
    public static string ComputeSha256Hex(string contentType, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        string normalizedType = (contentType ?? "text/plain").Trim().ToLowerInvariant();
        string normalizedBody = content.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        byte[] payload = Encoding.UTF8.GetBytes($"{normalizedType}\n{normalizedBody}");
        byte[] hash = SHA256.HashData(payload);
        return Convert.ToHexStringLower(hash);
    }
}

using DocIntel.Application.Security;
using DocIntel.Domain.Entities;
using DocIntel.Domain.Security;

namespace DocIntel.UnitTests;

public sealed class ApiKeySecurityTests
{
    [Fact]
    public void ComputeHash_IsDeterministic64CharLowerHex()
    {
        const string raw = "di_alpha_full_dev_key_2026";

        string h1 = ApiKeyHasher.ComputeHash(raw);
        string h2 = ApiKeyHasher.ComputeHash($"  {raw}  ");

        Assert.Equal(64, h1.Length);
        Assert.Equal(h1, h2);
        Assert.Equal(h1.ToLowerInvariant(), h1);
    }

    [Fact]
    public void VerifyConstantTime_MatchesExactKeyAndRejectsTamperedKey()
    {
        const string raw = "di_alpha_full_dev_key_2026";
        string hash = ApiKeyHasher.ComputeHash(raw);

        Assert.True(ApiKeyHasher.VerifyConstantTime(raw, hash));
        Assert.False(ApiKeyHasher.VerifyConstantTime("di_alpha_full_dev_key_2027", hash));
        Assert.False(ApiKeyHasher.VerifyConstantTime(raw, "invalid-hash"));
    }

    [Fact]
    public void ExtractPrefix_TruncatesTo12Characters()
    {
        Assert.Equal("di_alpha_ful", ApiKeyHasher.ExtractPrefix("di_alpha_full_dev_key_2026"));
        Assert.Equal("short_key", ApiKeyHasher.ExtractPrefix("short_key"));
    }

    [Fact]
    public void TenantScopes_ParseHandlesCsvWildcardAndCaseInsensitivity()
    {
        var limited = TenantScopes.Parse("Documents:Read, query:run");
        Assert.Equal(2, limited.Count);
        Assert.Contains(TenantScopes.DocumentsRead, limited);
        Assert.Contains(TenantScopes.QueryRun, limited);
        Assert.DoesNotContain(TenantScopes.DocumentsWrite, limited);

        var wildcard = TenantScopes.Parse("*");
        foreach (var scope in TenantScopes.All)
        {
            Assert.Contains(scope, wildcard);
        }
    }

    [Fact]
    public void TenantApiKey_IsExpiredEvaluatesBoundaryCorrectly()
    {
        var now = DateTimeOffset.UtcNow;
        var activeNoExpiry = new TenantApiKey { ExpiresAt = null };
        var futureKey = new TenantApiKey { ExpiresAt = now.AddMinutes(5) };
        var pastKey = new TenantApiKey { ExpiresAt = now.AddMinutes(-1) };

        Assert.False(activeNoExpiry.IsExpired(now));
        Assert.False(futureKey.IsExpired(now));
        Assert.True(pastKey.IsExpired(now));
    }
}

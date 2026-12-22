using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DocIntel.Application.Security;
using DocIntel.Domain.Entities;

namespace DocIntel.UnitTests;

public sealed class WebhookSignerTests
{
    private const string SamplePayload = """{"event":"document.indexed","documentId":"11111111-1111-1111-1111-111111111111"}""";
    private const string SampleSecret = "whsec_docintel_test_secret_9a8b7c6d";

    [Fact]
    public void ComputeSignatureHeader_ProducesExpectedTimestampAndLowercaseHmacSha256Hex()
    {
        var timestamp = new DateTimeOffset(2026, 12, 22, 15, 30, 0, TimeSpan.Zero);
        long unixTs = timestamp.ToUnixTimeSeconds();

        string header = WebhookSigner.ComputeSignatureHeader(SamplePayload, SampleSecret, timestamp);

        string[] parts = header.Split(',');
        Assert.Equal(2, parts.Length);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"t={unixTs}"), parts[0]);
        Assert.StartsWith("v1=", parts[1], StringComparison.Ordinal);

        string sigHex = parts[1]["v1=".Length..];
        Assert.Equal(64, sigHex.Length);
        Assert.Equal(sigHex.ToLowerInvariant(), sigHex);

        byte[] expectedMac = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(SampleSecret),
            Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{unixTs}.{SamplePayload}")));
        Assert.Equal(Convert.ToHexStringLower(expectedMac), sigHex);
    }

    [Fact]
    public void VerifySignatureHeader_AcceptsValidSignatureWithinDefaultReplayWindow()
    {
        var signedAt = new DateTimeOffset(2026, 12, 22, 15, 30, 0, TimeSpan.Zero);
        string header = WebhookSigner.ComputeSignatureHeader(SamplePayload, SampleSecret, signedAt);

        Assert.True(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header, signedAt));
        Assert.True(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header, signedAt.AddMinutes(4)));
        Assert.True(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header, signedAt.AddMinutes(5)));
        Assert.True(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header.ToUpperInvariant().Replace("T=", "t=", StringComparison.Ordinal).Replace("V1=", "v1=", StringComparison.Ordinal), signedAt));
    }

    [Fact]
    public void VerifySignatureHeader_RejectsTamperedPayload()
    {
        var signedAt = new DateTimeOffset(2026, 12, 22, 15, 30, 0, TimeSpan.Zero);
        string header = WebhookSigner.ComputeSignatureHeader(SamplePayload, SampleSecret, signedAt);

        string tamperedPayload = SamplePayload.Replace("document.indexed", "document.deleted", StringComparison.Ordinal);

        Assert.False(WebhookSigner.VerifySignatureHeader(tamperedPayload, SampleSecret, header, signedAt));
    }

    [Fact]
    public void VerifySignatureHeader_RejectsWrongSecret()
    {
        var signedAt = new DateTimeOffset(2026, 12, 22, 15, 30, 0, TimeSpan.Zero);
        string header = WebhookSigner.ComputeSignatureHeader(SamplePayload, SampleSecret, signedAt);

        Assert.False(WebhookSigner.VerifySignatureHeader(SamplePayload, "whsec_wrong_secret", header, signedAt));
    }

    [Fact]
    public void VerifySignatureHeader_RejectsExpiredAndFutureReplayTimestamps()
    {
        var signedAt = new DateTimeOffset(2026, 12, 22, 15, 30, 0, TimeSpan.Zero);
        string header = WebhookSigner.ComputeSignatureHeader(SamplePayload, SampleSecret, signedAt);

        Assert.False(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header, signedAt.AddMinutes(5).AddSeconds(1)));
        Assert.False(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header, signedAt.AddMinutes(-5).AddSeconds(-1)));
        Assert.True(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, header, signedAt.AddMinutes(8), TimeSpan.FromMinutes(10)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("malformed")]
    [InlineData("t=notanumber,v1=deadbeef")]
    [InlineData("t=1797953400")]
    [InlineData("v1=deadbeef")]
    [InlineData("t=1797953400,t=1797953400,v1=deadbeef")]
    [InlineData("t=1797953400,v1=")]
    public void VerifySignatureHeader_RejectsMalformedHeaders(string badHeader)
    {
        var now = new DateTimeOffset(2026, 12, 22, 15, 30, 0, TimeSpan.Zero);

        Assert.False(WebhookSigner.VerifySignatureHeader(SamplePayload, SampleSecret, badHeader, now));
    }

    [Fact]
    public void TenantWebhook_SubscribesTo_SupportsWildcardAndCaseInsensitiveCsv()
    {
        var wildcardWebhook = new TenantWebhook { EventsCsv = "*" };
        Assert.True(wildcardWebhook.SubscribesTo("document.indexed"));
        Assert.True(wildcardWebhook.SubscribesTo("quota.exceeded"));
        Assert.False(wildcardWebhook.SubscribesTo(""));
        Assert.False(wildcardWebhook.SubscribesTo("   "));

        var csvWebhook = new TenantWebhook
        {
            EventsCsv = "document.indexed, quota.exceeded , pii.redacted"
        };
        Assert.True(csvWebhook.SubscribesTo("document.indexed"));
        Assert.True(csvWebhook.SubscribesTo("QUOTA.EXCEEDED"));
        Assert.True(csvWebhook.SubscribesTo("  Pii.Redacted  "));
        Assert.False(csvWebhook.SubscribesTo("document.deleted"));

        var mixedWildcardWebhook = new TenantWebhook { EventsCsv = "document.indexed, *" };
        Assert.True(mixedWildcardWebhook.SubscribesTo("anything.else"));

        var emptyWebhook = new TenantWebhook { EventsCsv = "   " };
        Assert.False(emptyWebhook.SubscribesTo("document.indexed"));
    }
}

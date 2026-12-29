using Crm.Api;
using Xunit;

namespace Crm.SecurityTests;

/// <summary>Xato kuzatuviga (Sentry) ketadigan matnlardan sirlar olib tashlanadi.</summary>
public class ErrorTrackingRedactTests
{
    [Theory]
    [InlineData("POST https://api.telegram.org/bot123456:ABC-def_ghi/sendMessage failed", "123456:ABC-def_ghi")]
    [InlineData("GET /api/v1/auth/verify?token=s3cr3tTok&x=1", "s3cr3tTok")]
    [InlineData("https://x.uz/hook?api_key=K1&Signature=abc", "K1")]
    [InlineData("https://x.uz/hook?api_key=K1&Signature=abcDEF", "abcDEF")]
    [InlineData("password=hunter2 rejected", "hunter2")]
    [InlineData("POST https://crm.uz/public/pbx/hk_9f8e7d6c/3cx/journal failed", "hk_9f8e7d6c")]
    [InlineData("GET /public/telegram/tgHook123?x=1", "tgHook123")]
    [InlineData("POST /api/v1/chat/invites/AbCdEfGhIjKlMnOpQrStUvWxYz0123456789_-abcd/join", "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789_-abcd")]
    [InlineData("GET https://crm.uz/api/v1/chat/invites/Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-abc", "Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-Zz9_-abc")]
    [InlineData("POST /public/forms/formKeyABC", "formKeyABC")]
    public void Secrets_are_redacted(string input, string secret)
    {
        var r = ErrorTracking.Redact(input)!;
        Assert.DoesNotContain(secret, r);
        Assert.Contains("[REDACTED]", r);
    }

    [Fact]
    public void Plain_text_is_kept() =>
        Assert.Equal("Npgsql timeout on /api/v1/customers", ErrorTracking.Redact("Npgsql timeout on /api/v1/customers"));
}

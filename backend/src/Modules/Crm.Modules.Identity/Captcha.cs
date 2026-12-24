using System.Net.Http.Json;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.Extensions.Logging;

namespace Crm.Modules.Identity;

/// <summary>Captcha:* — TurnstileSecret va TurnstileSiteKey ikkalasi berilgandagina yoqiladi (kalitlar foydalanuvchiga bog'liq).</summary>
public sealed class CaptchaOptions
{
    public string? TurnstileSecret { get; set; }
    public string? TurnstileSiteKey { get; set; }
    public string VerifyUrl { get; set; } = "https://challenges.cloudflare.com/turnstile/v0/siteverify";
    public bool Register { get; set; } = true;
    public bool ForgotPassword { get; set; } = true;
    /// <summary>Mijoz saytlaridagi formalar: sayt domeni Turnstile vidjetida ro'yxatda bo'lishi kerak, shuning uchun standart o'chiq.</summary>
    public bool WebForms { get; set; }
    public bool Enabled => !string.IsNullOrWhiteSpace(TurnstileSecret) && !string.IsNullOrWhiteSpace(TurnstileSiteKey);
}

public sealed class TurnstileVerifier(CaptchaOptions o, IHttpClientFactory http, ILogger<TurnstileVerifier> log) : ICaptchaVerifier
{
    public const string HttpClientName = "captcha";
    public string? SiteKey => o.Enabled ? o.TurnstileSiteKey : null;

    public bool Required(string purpose) => o.Enabled && purpose switch
    {
        "register" => o.Register,
        "forgot_password" => o.ForgotPassword,
        "web_form" => o.WebForms,
        _ => false,
    };

    public async Task<bool> Verify(string purpose, string? token, string? remoteIp, CancellationToken ct = default)
    {
        if (!Required(purpose)) return true;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048) return false;
        try
        {
            using var client = http.CreateClient(HttpClientName);
            client.Timeout = TimeSpan.FromSeconds(10);
            var form = new Dictionary<string, string> { ["secret"] = o.TurnstileSecret!, ["response"] = token };
            if (!string.IsNullOrEmpty(remoteIp)) form["remoteip"] = remoteIp;
            using var res = await client.PostAsync(o.VerifyUrl, new FormUrlEncodedContent(form), ct);
            if (!res.IsSuccessStatusCode) { log.LogWarning("Turnstile javobi: {Status}", (int)res.StatusCode); return false; }
            var doc = await res.Content.ReadFromJsonAsync<JsonElement>(ct);
            return doc.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Tekshirib bo'lmasa — rad etiladi (fail-closed): CAPTCHA yoqilgan bo'lsa, u majburiy
            log.LogWarning("Turnstile tekshiruvi bajarilmadi: {Msg}", e.Message);
            return false;
        }
    }
}

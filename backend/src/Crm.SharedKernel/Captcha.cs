namespace Crm.SharedKernel;

/// <summary>Ommaviy formalar uchun CAPTCHA (Cloudflare Turnstile). Kalitlar sozlanmasa — o'chiq (har doim o'tkazadi).</summary>
public interface ICaptchaVerifier
{
    /// <summary>Saytga beriladigan ochiq kalit (sozlanmagan bo'lsa null).</summary>
    string? SiteKey { get; }
    /// <summary>Shu joy uchun CAPTCHA talab qilinadimi: "register", "forgot_password", "web_form".</summary>
    bool Required(string purpose);
    /// <summary>Token Cloudflare'da tekshiriladi. Talab qilinmasa — true.</summary>
    Task<bool> Verify(string purpose, string? token, string? remoteIp, CancellationToken ct = default);
}

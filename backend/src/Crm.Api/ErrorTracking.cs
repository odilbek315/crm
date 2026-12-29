namespace Crm.Api;

/// <summary>
/// Ixtiyoriy xato kuzatuvi (Sentry yoki o'zimiz o'rnatadigan GlitchTip — Sentry protokoli bilan mos).
/// Faqat <c>Sentry:Dsn</c> (muhitda <c>Sentry__Dsn</c>) berilsa yoqiladi; aks holda hech narsa ro'yxatdan o'tmaydi.
/// Shaxsiy ma'lumot yuborilmaydi: foydalanuvchi IP/cookie/sarlavha/so'rov tanasi va query qatori olib tashlanadi.
/// </summary>
public static class ErrorTracking
{
    public static WebApplicationBuilder AddErrorTracking(this WebApplicationBuilder builder)
    {
        var dsn = builder.Configuration["Sentry:Dsn"];
        if (string.IsNullOrWhiteSpace(dsn)) return builder;

        builder.WebHost.UseSentry(o =>
        {
            o.Dsn = dsn;
            o.Environment = builder.Configuration["Sentry:Environment"] ?? builder.Environment.EnvironmentName;
            o.Release = builder.Configuration["Sentry:Release"];   // deploy'da git SHA (CRM_IMAGE_TAG)
            o.SendDefaultPii = false;
            o.MaxRequestBodySize = Sentry.Extensibility.RequestSize.None;
            o.TracesSampleRate = 0;   // faqat xatolar; unumdorlik kuzatuvi kerak bo'lsa alohida yoqiladi
            // Chiquvchi HTTP (Telegram, AI, to'lov, webhook) URL'larida kalit/token bo'ladi: ular kuzatilmaydi
            o.CaptureFailedRequests = false;
            o.DisableSentryHttpMessageHandler = true;
            o.SetBeforeBreadcrumb(b => b.Type == "http" || b.Category == "http" ? null : b);
            o.SetBeforeSend(e =>
            {
                // mijoz xatosi (noto'g'ri so'rov, katta tana) — shovqin, yuborilmaydi
                if (e.Exception is Microsoft.AspNetCore.Http.BadHttpRequestException) return null;
                e.Request.Headers.Clear();
                e.Request.Cookies = null;
                e.Request.QueryString = null;   // tasdiqlash/tiklash tokenlari query'da bo'lishi mumkin
                e.Request.Data = null;
                e.Request.Url = Redact(e.Request.Url);
                if (e.Message is { } m) { m.Message = Redact(m.Message); m.Formatted = Redact(m.Formatted); }
                foreach (var x in e.SentryExceptions ?? []) x.Value = Redact(x.Value);
                e.User = new Sentry.SentryUser();
                e.ServerName = null;
                return e;
            });
        });
        return builder;
    }

    // Sirlar: Telegram bot URL'idagi token (/bot<token>/), ommaviy ilgak yo'lidagi maxfiy segment
    // (/public/pbx|telegram|forms/<hook>) va query ko'rinishidagilar (token=, key=, secret=, password=, signature=)
    private static readonly System.Text.RegularExpressions.Regex Secrets = new(
        @"(/bot|/public/(?:pbx|telegram|forms)/|/chat/invites/)[^/\s?#]+|((?:token|key|secret|password|signature|sig|apikey|api_key|access_token)=)[^&\s#""']+",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    public static string? Redact(string? s) =>
        string.IsNullOrEmpty(s) ? s : Secrets.Replace(s, m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) + "[REDACTED]");
}

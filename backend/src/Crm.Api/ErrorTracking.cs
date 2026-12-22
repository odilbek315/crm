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
            o.SetBeforeSend(e =>
            {
                // mijoz xatosi (noto'g'ri so'rov, katta tana) — shovqin, yuborilmaydi
                if (e.Exception is Microsoft.AspNetCore.Http.BadHttpRequestException) return null;
                e.Request.Headers.Clear();
                e.Request.Cookies = null;
                e.Request.QueryString = null;   // tasdiqlash/tiklash tokenlari query'da bo'lishi mumkin
                e.Request.Data = null;
                e.User = new Sentry.SentryUser();
                e.ServerName = null;
                return e;
            });
        });
        return builder;
    }
}

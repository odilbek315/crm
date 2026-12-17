using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Crm.Modules.Identity;

public static class Cookies
{
    public const string Access = "__Host-at";
    public const string Refresh = "__Secure-rt";
    public const string Csrf = "__Host-csrf";
    public const string RefreshPath = "/api/v1/auth";
}

/// <summary>
/// Cookie bilan ishlaganda CSRF himoyasi: xavfli metodlarda (1) Origin allowlistda bo'lishi va
/// (2) csrf cookie qiymati X-CSRF-Token sarlavhasiga teng bo'lishi shart (double-submit, doimiy vaqtda taqqoslanadi).
/// </summary>
public sealed class CsrfMiddleware(RequestDelegate next, AuthOptions o)
{
    private static readonly HashSet<string> Safe = ["GET", "HEAD", "OPTIONS"];

    public async Task Invoke(HttpContext ctx)
    {
        if (Safe.Contains(ctx.Request.Method) || !ctx.Request.Path.StartsWithSegments("/api")) { await next(ctx); return; }
        // Ommaviy kirish nuqtalari (sayt formasi, Telegram webhook): autentifikatsiyasiz, cookie sessiyasi ishlatilmaydi —
        // tashqi saytlardan kelishi kerak, shuning uchun CSRF tekshiruvi qo'llanmaydi (o'z kaliti/imzosi bilan himoyalangan).
        if (ctx.Request.Path.StartsWithSegments("/api/v1/public")) { await next(ctx); return; }
        // API kalit bilan (cookie'siz) so'rov: brauzer uni o'zi qo'sha olmaydi, CSRF xavfi yo'q. Bunday so'rovda cookie e'tiborsiz
        // (autentifikatsiya faqat kalit orqali), shuning uchun cookie sessiyasini aylanib o'tish ham mumkin emas.
        if (ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer " + Crm.SharedKernel.AuthSchemes.ApiKeyPrefix, StringComparison.Ordinal)) { await next(ctx); return; }

        var origin = ctx.Request.Headers.Origin.ToString();
        var cookie = ctx.Request.Cookies[Cookies.Csrf];
        var header = ctx.Request.Headers["X-CSRF-Token"].ToString();
        var originOk = origin.Length > 0 && o.AllowedOrigins.Contains(origin, StringComparer.Ordinal);
        var tokenOk = !string.IsNullOrEmpty(cookie) && cookie.Length == header.Length &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(header));
        if (!originOk || !tokenOk)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { title = "CSRF tekshiruvi o'tmadi", status = 403 });
            return;
        }
        await next(ctx);
    }
}

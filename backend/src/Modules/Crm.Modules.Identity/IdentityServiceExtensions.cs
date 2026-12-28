using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace Crm.Modules.Identity;

public static class IdentityServiceExtensions
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection s, IConfiguration cfg, IHostEnvironment env)
    {
        var o = cfg.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
        if (o.SigningKey.Length < 32)
        {
            // Zaxira kalit YO'Q: faqat test muhitida tasodifiy kalit yaratiladi
            if (!env.IsEnvironment("Testing")) throw new InvalidOperationException("Auth__SigningKey (kamida 32 belgi) sozlanmagan");
            o.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        }
        if (o.DataKey.Length < 32)
        {
            if (!env.IsEnvironment("Testing")) throw new InvalidOperationException("Auth__DataKey (kamida 32 belgi) sozlanmagan");
            o.DataKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        }
        s.AddSingleton(o);
        s.AddSingleton(cfg.GetSection("Email").Get<SmtpOptions>() ?? new SmtpOptions());
        s.AddSingleton<IEmailSender, SmtpEmailSender>();
        s.AddSingleton<DataProtector>();
        s.AddSingleton<ISecretProtector>(sp => sp.GetRequiredService<DataProtector>());
        s.AddSingleton<PasswordHasher>();
        s.AddSingleton<TokenService>();
        s.AddSingleton<IdentityStore>();
        s.AddSingleton<ProfileStore>();
        s.AddSingleton<IReauthVerifier, IdentityReauthVerifier>();
        s.AddSingleton<ISessionValidator, IdentitySessionValidator>();
        s.AddSingleton<LoginThrottle>();
        s.AddSingleton<AuthMailQueue>();
        s.AddHostedService(sp => sp.GetRequiredService<AuthMailQueue>());
        s.AddSingleton(cfg.GetSection("Captcha").Get<CaptchaOptions>() ?? new CaptchaOptions());
        s.AddSingleton<ICaptchaVerifier, TurnstileVerifier>();
        s.AddHttpClient(TurnstileVerifier.HttpClientName);

        s.AddRateLimiter(rl =>
        {
            rl.RejectionStatusCode = 429;
            rl.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = o.RateLimitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            // Profil rasmi yuklash: IP bo'yicha daqiqasiga 30 ta (cheklovchi autentifikatsiyadan oldin ishlaydi — foydalanuvchi hali noma'lum)
            rl.AddPolicy("upload", http => RateLimitPartition.GetFixedWindowLimiter(
                "up:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            rl.AddPolicy("refresh", http => RateLimitPartition.GetFixedWindowLimiter(
                "rt:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = o.RefreshRateLimitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

        var tokens = new TokenService(o);
        // "Authorization: Bearer crm_..." — API kaliti sxemasiga (Business moduli ro'yxatdan o'tkazadi), qolgani cookie'dagi JWT.
        s.AddAuthentication("smart").AddPolicyScheme("smart", "JWT yoki API kalit", p => p.ForwardDefaultSelector = ctx =>
            ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer " + AuthSchemes.ApiKeyPrefix, StringComparison.Ordinal)
                ? AuthSchemes.ApiKey : JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(j =>
        {
            j.MapInboundClaims = false;
            j.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = o.Issuer,
                ValidateAudience = true,
                ValidAudience = o.Audience,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = tokens.Key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256], // alg=none va boshqa algoritmlar rad etiladi
            };
            j.Events = new JwtBearerEvents
            {
                OnMessageReceived = c => { c.Token = c.Request.Cookies[Cookies.Access]; return Task.CompletedTask; },
                // Sessiya bekor qilingan bo'lsa token muddati tugamasa ham darhol rad etiladi
                OnTokenValidated = async c =>
                {
                    var store = c.HttpContext.RequestServices.GetRequiredService<IdentityStore>();
                    if (!Guid.TryParse(c.Principal?.FindFirst("sid")?.Value, out var sid) ||
                        !await store.SessionActive(sid, c.HttpContext.RequestAborted))
                        c.Fail("session revoked");
                },
            };
        });
        s.AddAuthorization();
        return s;
    }

    public static void UseIdentityModule(this WebApplication app)
    {
        app.UseRateLimiter();
        app.UseMiddleware<CsrfMiddleware>();
        app.UseAuthentication();
        // API kalit faqat [ApiKeyAllowed] belgilangan (ruxsat bilan himoyalangan biznes) endpointlarga kiradi:
        // profil, parol, sessiya, MFA, taklif kabi shaxsiy amallarga emas.
        app.Use(async (ctx, next) =>
        {
            if (ctx.User.HasClaim(c => c.Type == AuthSchemes.KeyClaim) &&
                ctx.GetEndpoint()?.Metadata.GetMetadata<ApiKeyAllowedAttribute>() is null)
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { title = "Bu amal API kalit bilan bajarilmaydi", status = 403, code = "api_key_not_allowed" });
                return;
            }
            await next();
        });
        // Brauzerning boshqa varag'ida boshqa hisobga (yoki korxonaga) o'tilsa cookie umumiy bo'lgani uchun eski varaq
        // yangi foydalanuvchi nomidan ishlab ketardi. Varaq o'zi ko'rsatayotgan foydalanuvchi/korxonani yuboradi
        // (sarlavha; WebSocket'da so'rov parametri) — sessiyadagidan farq qilsa so'rov bajarilmaydi, varaq yangilanadi.
        app.Use(async (ctx, next) =>
        {
            var expUser = ctx.Request.Headers[SessionUserHeader].FirstOrDefault();
            var expOrg = ctx.Request.Headers[SessionOrgHeader].FirstOrDefault();
            if (ctx.WebSockets.IsWebSocketRequest)
            {
                expUser ??= ctx.Request.Query["su"].FirstOrDefault();
                expOrg ??= ctx.Request.Query["so"].FirstOrDefault();
            }
            if (!string.IsNullOrEmpty(expUser) && ctx.User.Identity?.IsAuthenticated == true &&
                !ctx.User.HasClaim(c => c.Type == AuthSchemes.KeyClaim))
            {
                var sub = ctx.User.FindFirst("sub")?.Value;
                var org = ctx.User.FindFirst("org")?.Value ?? "";
                if (!string.Equals(expUser, sub, StringComparison.OrdinalIgnoreCase) ||
                    (expOrg is not null && !string.Equals(expOrg, org, StringComparison.OrdinalIgnoreCase)))
                {
                    ctx.Response.StatusCode = 409;
                    await ctx.Response.WriteAsJsonAsync(new { title = "Bu brauzerda boshqa hisob yoki korxona ochilgan — sahifa yangilanadi", status = 409, code = "session_changed" });
                    return;
                }
            }
            await next();
        });
        app.UseAuthorization();
    }

    /// <summary>Varaq kutayotgan foydalanuvchi id'si (frontend yuboradi).</summary>
    public const string SessionUserHeader = "X-Session-User";
    /// <summary>Varaq kutayotgan faol korxona id'si (bo'lmasa yuborilmaydi).</summary>
    public const string SessionOrgHeader = "X-Session-Org";
}

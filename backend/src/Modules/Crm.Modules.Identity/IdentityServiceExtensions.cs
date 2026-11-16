using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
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
        s.AddSingleton<PasswordHasher>();
        s.AddSingleton<TokenService>();
        s.AddSingleton<IdentityStore>();
        s.AddSingleton<IPasswordVerifier, IdentityPasswordVerifier>();
        s.AddSingleton<ISessionValidator, IdentitySessionValidator>();

        s.AddRateLimiter(rl =>
        {
            rl.RejectionStatusCode = 429;
            rl.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = o.RateLimitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

        var tokens = new TokenService(o);
        s.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(j =>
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
        app.UseAuthorization();
    }
}

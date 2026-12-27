using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;

namespace Crm.Modules.Identity;

public sealed record RegisterRequest(string Email, string Password, string Name, string OrganizationName, string? CaptchaToken = null);
public sealed record LoginRequest(string Email, string Password, string? Code);
public sealed record SwitchOrgRequest(Guid OrgId);
public sealed record TokenRequest(string Token);
public sealed record EmailRequest(string Email, string? CaptchaToken = null);
public sealed record ResetPasswordRequest(string Token, string Password);
public sealed record CodeRequest(string Code);
public sealed record DisableMfaRequest(string Password, string Code);
public sealed record InviteRequest(string Email, Guid RoleId);
public sealed record AcceptInviteRequest(string Token, string? Name, string? Password);
public sealed record DeleteAccountRequest(string? Password, string? Code);
public sealed record CreateOrgRequest(string? Name);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword, string? Code = null);

public sealed record CaptchaView(string Provider, string SiteKey, bool Register, bool ForgotPassword, bool WebForms);
public sealed record AuthConfigView(string Registration, CaptchaView? Captcha);

public static class IdentityEndpoints
{
    public static void MapIdentity(this IEndpointRouteBuilder api)
    {
        var g = api.MapGroup("/auth");

        g.MapGet("/csrf", (HttpContext ctx) =>
        {
            var token = TokenService.Base64Url(RandomNumberGenerator.GetBytes(32));
            ctx.Response.Cookies.Append(Cookies.Csrf, token, new CookieOptions
            { HttpOnly = false, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromDays(1) });
            return Results.Ok(new { token });
        });

        // Ommaviy sozlamalar: ro'yxatdan o'tish rejimi va CAPTCHA ochiq kaliti (interfeys shunga qarab ko'rinadi)
        g.MapGet("/config", (AuthOptions o, ICaptchaVerifier captcha) => Results.Ok(new AuthConfigView(o.RegistrationMode,
            captcha.SiteKey is { } key ? new CaptchaView("turnstile", key, captcha.Required("register"), captcha.Required("forgot_password"), captcha.Required("web_form")) : null)))
            .AllowAnonymous();
        g.MapPost("/register", Register).RequireRateLimiting("auth");
        g.MapPost("/verify-email", VerifyEmail).RequireRateLimiting("auth");
        g.MapPost("/resend-verification", ResendVerification).RequireRateLimiting("auth");
        g.MapPost("/forgot-password", ForgotPassword).RequireRateLimiting("auth");
        g.MapPost("/reset-password", ResetPassword).RequireRateLimiting("auth");
        g.MapPost("/login", Login).RequireRateLimiting("auth");
        g.MapPost("/refresh", Refresh).RequireRateLimiting("refresh");
        g.MapPost("/accept-invite", AcceptInvite).RequireRateLimiting("auth");
        g.MapPost("/invite-preview", InvitePreview).RequireRateLimiting("auth");
        g.MapPost("/change-password", ChangePassword).RequireAuthorization().RequireRateLimiting("auth");
        g.MapPost("/logout", Logout);
        g.MapPost("/logout-all", LogoutAll).RequireAuthorization();
        g.MapGet("/sessions", Sessions).RequireAuthorization();
        g.MapDelete("/sessions/{id:guid}", RevokeSession).RequireAuthorization();
        g.MapGet("/me", Me).RequireAuthorization();
        g.MapPost("/switch-org", SwitchOrg).RequireAuthorization();
        g.MapPost("/mfa/setup", MfaSetup).RequireAuthorization();
        g.MapPost("/mfa/enable", MfaEnable).RequireAuthorization();
        g.MapPost("/mfa/disable", MfaDisable).RequireAuthorization();
        g.MapPost("/delete-account", DeleteAccount).RequireAuthorization().RequireRateLimiting("auth");

        api.MapPost("/orgs/current/invites", CreateInvite).RequireAuthorization();
        api.MapPost("/orgs", CreateOrg).RequireAuthorization().RequireRateLimiting("auth");
        api.MapProfile();
    }

    // ---------- yordamchilar ----------
    private static bool ValidEmail(string e) =>
        e.Length is > 3 and <= 254 && MailAddress.TryCreate(e, out var m) && m.Address == e;

    private static bool ValidPassword(string? p) => p is { Length: >= 10 and <= 128 };

    private static Guid? Claim(ClaimsPrincipal u, string t) => Guid.TryParse(u.FindFirstValue(t), out var g) ? g : null;

    private static IResult Problem(int status, string title, string? code = null) =>
        Results.Json(new { title, status, code }, statusCode: status);

    private static void SetAccessCookie(HttpContext ctx, AuthOptions o, string access) =>
        ctx.Response.Cookies.Append(Cookies.Access, access, new CookieOptions
        { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromMinutes(o.AccessMinutes) });

    /// <summary>
    /// Sessiya + cookie'lar. <paramref name="seen"/> berilsa (login/refresh): parol tekshirilgan paytdagi credentials versiyasi —
    /// o'shandan beri parol almashgan yoki hisob o'chirilgan bo'lsa sessiya berilmaydi (false).
    /// </summary>
    private static async Task<bool> IssueSession(HttpContext ctx, IdentityStore store, TokenService tokens, AuthOptions o,
        Guid userId, Guid? orgId, Guid? family, CancellationToken ct, UserRow? seen = null)
    {
        var (rt, rtHash) = TokenService.NewRefreshToken();
        var created = await store.CreateSession(userId, family ?? Guid.NewGuid(), orgId, rtHash, o.RefreshDays,
            ctx.Connection.RemoteIpAddress?.ToString(), ctx.Request.Headers.UserAgent.ToString(), seen is not null, seen?.CredentialsChangedAt, ct);
        if (created is not { } sid) { ClearCookies(ctx); return false; }
        SetAccessCookie(ctx, o, tokens.CreateAccessToken(userId, sid, orgId));
        ctx.Response.Cookies.Append(Cookies.Refresh, rt, new CookieOptions
        { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = Cookies.RefreshPath, MaxAge = TimeSpan.FromDays(o.RefreshDays) });
        return true;
    }

    private static void ClearCookies(HttpContext ctx)
    {
        ctx.Response.Cookies.Delete(Cookies.Access, new CookieOptions { Secure = true, SameSite = SameSiteMode.Strict, Path = "/" });
        ctx.Response.Cookies.Delete(Cookies.Refresh, new CookieOptions { Secure = true, SameSite = SameSiteMode.Strict, Path = Cookies.RefreshPath });
    }

    /// <summary>Email tokenini yaratib, havola bilan xat yuboradi (cooldown ichida jimgina o'tkazib yuboradi).</summary>
    private static async Task SendToken(IdentityStore store, IEmailSender mail, AuthOptions o, UserRow u,
        string purpose, int minutes, string path, string subject, string intro, CancellationToken ct)
    {
        var raw = TokenService.Base64Url(RandomNumberGenerator.GetBytes(32));
        if (!await store.TakeMailSlot(u.Email, purpose, o.MailCooldownSeconds, ct)) return;
        if (!await store.CreateEmailToken(u.Id, purpose, TokenService.Hash(raw), minutes, ct)) return;
        await mail.Send(u.Email, subject, $"{intro}\n\n{o.AppBaseUrl}{path}?token={raw}\n\nAgar bu so'rovni siz yubormagan bo'lsangiz, xatni e'tiborsiz qoldiring.", ct);
    }

    // ---------- ro'yxatdan o'tish va email ----------
    private static string? Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString();

    /// <summary>Javob har doim bir xil (202) va xat fonda yuboriladi: email mavjudligi javob matnidan ham, vaqtidan ham oshkor bo'lmaydi.</summary>
    private static async Task<IResult> Register(RegisterRequest req, HttpContext ctx, IdentityStore store, PasswordHasher hasher,
        IEmailSender mail, AuthOptions o, AuthMailQueue queue, ICaptchaVerifier captcha, CancellationToken ct)
    {
        if (o.RegistrationMode != "open")
            return Problem(403, o.RegistrationMode == "invite" ? "Ro'yxatdan o'tish faqat taklif orqali" : "Ro'yxatdan o'tish yopiq", "registration_" + o.RegistrationMode);
        var email = (req.Email ?? "").Trim();
        var name = (req.Name ?? "").Trim();
        var org = (req.OrganizationName ?? "").Trim();
        if (!ValidEmail(email) || name.Length is < 1 or > 100 || org.Length is < 1 or > 100 || !ValidPassword(req.Password))
            return Problem(400, "Ma'lumotlar noto'g'ri (parol kamida 10 belgi)", "invalid_input");
        if (!await captcha.Verify("register", req.CaptchaToken, Ip(ctx), ct)) return Problem(400, "CAPTCHA tekshiruvidan o'ting", "captcha_required");

        var created = await store.Register(email, name, hasher.Hash(req.Password), org, ct);
        await queue.Enqueue(async jt =>
        {
            if (created is null)
            {
                // Email band: egasiga xabar beramiz (sovish vaqti bilan), holat o'zgarmaydi
                var existing = await store.FindUserByEmail(email, jt);
                if (existing is not null && await store.TakeMailSlot(existing.Email, "exists", o.MailCooldownSeconds, jt))
                    await mail.Send(existing.Email, "CRM: hisob allaqachon mavjud",
                        $"Bu email bilan ro'yxatdan o'tishga urinish bo'ldi, lekin hisob allaqachon mavjud. Parolni unutgan bo'lsangiz, tiklang: {o.AppBaseUrl}/auth/forgot-password", jt);
            }
            else if (await store.GetUser(created.Value.UserId, jt) is { } u)
                await SendToken(store, mail, o, u, "verify", 24 * 60, "/auth/verify-email", "CRM: emailni tasdiqlang", "Emailingizni tasdiqlash uchun havolani bosing:", jt);
        }, ct);
        return Results.Accepted(value: new { message = "Agar ma'lumotlar to'g'ri bo'lsa, emailingizga xat yuboriladi" });
    }

    private static async Task<IResult> VerifyEmail(TokenRequest req, IdentityStore store, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.Token) || req.Token.Length > 200) return Problem(400, "Havola yaroqsiz", "invalid_link");
        var uid = await store.ConsumeEmailToken(TokenService.Hash(req.Token), "verify", ct);
        if (uid is null) return Problem(400, "Havola yaroqsiz yoki muddati tugagan", "invalid_link");
        await store.MarkEmailVerified(uid.Value, ct);
        return Results.NoContent();
    }

    private static readonly IResult Generic = Results.Accepted(value: new { message = "Agar hisob mavjud bo'lsa, emailingizga xat yuboriladi" });

    private static async Task<IResult> ResendVerification(EmailRequest req, IdentityStore store, IEmailSender mail, AuthOptions o, AuthMailQueue queue, CancellationToken ct)
    {
        var email = (req.Email ?? "").Trim();
        if (email.Length is < 1 or > 254) return Generic;
        await queue.Enqueue(async jt =>
        {
            var u = await store.FindUserByEmail(email, jt);
            if (u is { EmailVerified: false, Status: "active" })
                await SendToken(store, mail, o, u, "verify", 24 * 60, "/auth/verify-email", "CRM: emailni tasdiqlang", "Emailingizni tasdiqlash uchun havolani bosing:", jt);
        }, ct);
        return Generic;
    }

    private static async Task<IResult> ForgotPassword(EmailRequest req, HttpContext ctx, IdentityStore store, IEmailSender mail, AuthOptions o,
        AuthMailQueue queue, ICaptchaVerifier captcha, CancellationToken ct)
    {
        if (!await captcha.Verify("forgot_password", req.CaptchaToken, Ip(ctx), ct)) return Problem(400, "CAPTCHA tekshiruvidan o'ting", "captcha_required");
        var email = (req.Email ?? "").Trim();
        if (email.Length is < 1 or > 254) return Generic;
        await queue.Enqueue(async jt =>
        {
            var u = await store.FindUserByEmail(email, jt);
            if (u is { Status: "active" })
                await SendToken(store, mail, o, u, "reset", 60, "/auth/reset-password", "CRM: parolni tiklash", "Parolni tiklash uchun havolani bosing (1 soat amal qiladi):", jt);
        }, ct);
        return Generic;
    }

    private static async Task<IResult> ResetPassword(ResetPasswordRequest req, IdentityStore store, PasswordHasher hasher, CancellationToken ct)
    {
        if (!ValidPassword(req.Password)) return Problem(400, "Parol kamida 10 belgi bo'lishi kerak", "weak_password");
        if (string.IsNullOrEmpty(req.Token) || req.Token.Length > 200) return Problem(400, "Havola yaroqsiz", "invalid_link");
        var uid = await store.ConsumeEmailToken(TokenService.Hash(req.Token), "reset", ct);
        if (uid is null) return Problem(400, "Havola yaroqsiz yoki muddati tugagan", "invalid_link");
        // Bitta tranzaksiya: yangi xesh + barcha sessiyalar va boshqa tiklash havolalari bekor (barcha qurilmalardan chiqariladi)
        await store.ChangePassword(uid.Value, hasher.Hash(req.Password), null, null);
        await store.MarkEmailVerified(uid.Value, ct); // havola emailga kelgan: egalik isbotlangan
        return Results.NoContent();
    }

    // ---------- login ----------
    private static string? _dummy;

    internal static async Task<bool> CheckSecondFactor(IdentityStore store, DataProtector dp, UserRow user, string code, CancellationToken ct)
    {
        var (enc, _) = await store.GetTotp(user.Id, ct);
        if (enc is not null)
        {
            var step = Totp.Verify(dp.Unprotect(enc), code, DateTimeOffset.UtcNow);
            if (step is { } s && await store.UseTotpStep(user.Id, s, ct)) return true;
        }
        return await store.UseRecoveryCode(user.Id, TokenService.Hash(code.Trim().ToUpperInvariant()), ct);
    }

    private static async Task<IResult> Login(LoginRequest req, HttpContext ctx, IdentityStore store,
        PasswordHasher hasher, TokenService tokens, DataProtector dp, AuthOptions o, LoginThrottle throttle, CancellationToken ct)
    {
        var dummy = _dummy ??= hasher.Hash("dummy-password-for-timing");
        var email = (req.Email ?? "").Trim();
        var ip = Ip(ctx);
        // IP va hisob bo'yicha xato urinishlar chegarasi (mavjud bo'lmagan email uchun ham bir xil javob)
        if (throttle.Blocked(ip, email)) return Problem(429, "Juda ko'p urinish. Birozdan keyin qayta urining", "login_throttled");
        var (result, failed) = await LoginCore(req, email, dummy, ctx, store, hasher, tokens, dp, o, ct);
        if (failed) throttle.Failed(ip, email);
        return result;
    }

    /// <returns>Javob va bu urinish "xato" sifatida sanaladimi (parol/kod noto'g'ri, hisob yo'q yoki bloklangan).</returns>
    private static async Task<(IResult Result, bool Failed)> LoginCore(LoginRequest req, string email, string dummy, HttpContext ctx, IdentityStore store,
        PasswordHasher hasher, TokenService tokens, DataProtector dp, AuthOptions o, CancellationToken ct)
    {
        var user = email.Length is > 0 and <= 254 ? await store.FindUserByEmail(email, ct) : null;
        // Foydalanuvchi bo'lmasa ham hash hisoblanadi: vaqt farqi orqali email aniqlab bo'lmaydi
        var passwordOk = hasher.Verify(req.Password ?? "", user?.PasswordHash ?? dummy);
        var locked = user?.LockedUntil is { } lu && lu > DateTimeOffset.UtcNow;
        if (user is null || user.Status != "active" || locked) return (Problem(401, "Email yoki parol noto'g'ri", "invalid_credentials"), true);
        if (!passwordOk)
        {
            await store.RecordFailure(user.Id, o.MaxFailedLogins, o.LockMinutes, ct);
            return (Problem(401, "Email yoki parol noto'g'ri", "invalid_credentials"), true);
        }
        if (user.TotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(req.Code)) return (Problem(401, "Ikki bosqichli kod kerak", "mfa_required"), false);
            if (!await CheckSecondFactor(store, dp, user, req.Code, ct))
            {
                await store.RecordFailure(user.Id, o.MaxFailedLogins, o.LockMinutes, ct);
                return (Problem(401, "Kod noto'g'ri", "mfa_invalid"), true);
            }
        }
        if (!user.EmailVerified) return (Problem(403, "Email tasdiqlanmagan", "email_not_verified"), false);
        await store.ResetFailures(user.Id, ct);
        var orgs = await store.Memberships(user.Id, ct);
        // MFA majburiy korxonaga MFAsiz foydalanuvchi o'z-o'zidan tushmaydi (siyosat faqat o'sha korxonaga tegishli)
        var first = orgs.FirstOrDefault(m => !m.MfaRequired || user.TotpEnabled);
        if (!await IssueSession(ctx, store, tokens, o, user.Id, first?.OrgId, null, ct, seen: user))
            return (Problem(401, "Email yoki parol noto'g'ri", "invalid_credentials"), false);
        return (Results.Ok(new { userId = user.Id }), false);
    }

    private static async Task<IResult> Refresh(HttpContext ctx, IdentityStore store, TokenService tokens, AuthOptions o, CancellationToken ct)
    {
        var rt = ctx.Request.Cookies[Cookies.Refresh];
        if (string.IsNullOrEmpty(rt) || rt.Length > 200) return Problem(401, "Sessiya yo'q");
        var (status, old) = await store.ConsumeRefresh(TokenService.Hash(rt), ct);
        if (status != RotateStatus.Ok || old is null)
        {
            ClearCookies(ctx);
            return Problem(401, "Sessiya yaroqsiz");
        }
        var user = await store.GetUser(old.UserId, ct);
        if (user is null || user.Status != "active") { await store.RevokeFamily(old.FamilyId, ct); ClearCookies(ctx); return Problem(401, "Sessiya yaroqsiz"); }
        // Parol almashgandan oldin yaratilgan sessiya (revoke'dan oldin iste'mol qilingan bo'lsa ham) yangilanmaydi
        if (user.CredentialsChangedAt is { } cc && old.CreatedAt <= cc) { await store.RevokeFamily(old.FamilyId, ct); ClearCookies(ctx); return Problem(401, "Sessiya yaroqsiz"); }
        // A'zolik va MFA siyosati hali amalda ekanini qayta tekshiramiz
        var orgId = old.OrgId is { } oid && (await store.Memberships(user.Id, ct)).Any(m => m.OrgId == oid && (!m.MfaRequired || user.TotpEnabled)) ? oid : (Guid?)null;
        if (!await IssueSession(ctx, store, tokens, o, user.Id, orgId, old.FamilyId, ct, seen: user)) return Problem(401, "Sessiya yaroqsiz");
        return Results.Ok(new { userId = user.Id });
    }

    private static async Task<IResult> Logout(HttpContext ctx, IdentityStore store, CancellationToken ct)
    {
        var rt = ctx.Request.Cookies[Cookies.Refresh];
        if (!string.IsNullOrEmpty(rt) && rt.Length <= 200) await store.RevokeByHash(TokenService.Hash(rt), ct);
        ClearCookies(ctx);
        return Results.NoContent();
    }

    private static async Task<IResult> LogoutAll(ClaimsPrincipal u, HttpContext ctx, IdentityStore store, CancellationToken ct)
    {
        await store.RevokeAllForUser(Claim(u, "sub")!.Value, ct);
        ClearCookies(ctx);
        return Results.NoContent();
    }

    private static async Task<IResult> Sessions(ClaimsPrincipal u, IdentityStore store, CancellationToken ct)
    {
        var sid = Claim(u, "sid");
        var list = await store.ActiveSessions(Claim(u, "sub")!.Value, ct);
        return Results.Ok(list.Select(s => new { s.Id, s.Ip, device = s.UserAgent, lastActive = s.LastActive, current = s.Id == sid }));
    }

    private static async Task<IResult> RevokeSession(Guid id, ClaimsPrincipal u, IdentityStore store, CancellationToken ct) =>
        await store.RevokeSessionOfUser(id, Claim(u, "sub")!.Value, ct) ? Results.NoContent() : Problem(404, "Sessiya topilmadi");

    private static async Task<IResult> Me(ClaimsPrincipal u, IdentityStore store, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var user = await store.GetUser(uid.Value, ct); if (user is null) return Problem(401, "Autentifikatsiya kerak");
        var orgs = await store.Memberships(user.Id, ct);
        return Results.Ok(new
        {
            user = new { user.Id, user.Email, user.Name, mfaEnabled = user.TotpEnabled, avatarV = ProfileEndpoints.AvatarVersion(user.AvatarUpdatedAt) },
            activeOrgId = Claim(u, "org"),
            organizations = orgs.Select(m => new { id = m.OrgId, name = m.OrgName, role = m.Role, mfaRequired = m.MfaRequired }),
        });
    }

    /// <summary>Korxona almashtirish: a'zolik serverda tekshiriladi, token faqat shu korxona uchun beriladi.</summary>
    private static async Task<IResult> SwitchOrg(SwitchOrgRequest req, ClaimsPrincipal u, HttpContext ctx,
        IdentityStore store, TokenService tokens, AuthOptions o, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); var sid = Claim(u, "sid");
        if (uid is null || sid is null) return Problem(401, "Autentifikatsiya kerak");
        var user = await store.GetUser(uid.Value, ct);
        var target = (await store.Memberships(uid.Value, ct)).FirstOrDefault(m => m.OrgId == req.OrgId);
        if (user is null || target is null) return Problem(403, "Bu korxonaga a'zo emassiz");
        if (target.MfaRequired && !user.TotpEnabled)
            return Problem(403, "Bu korxona ikki bosqichli kirishni talab qiladi", "mfa_enrollment_required");
        await store.SetSessionOrg(sid.Value, req.OrgId, ct);
        SetAccessCookie(ctx, o, tokens.CreateAccessToken(uid.Value, sid.Value, req.OrgId));
        return Results.Ok(new { activeOrgId = req.OrgId });
    }

    // ---------- MFA ----------
    private static async Task<IResult> MfaSetup(ClaimsPrincipal u, IdentityStore store, DataProtector dp, CancellationToken ct)
    {
        var user = await store.GetUser(Claim(u, "sub")!.Value, ct);
        if (user is null) return Problem(401, "Autentifikatsiya kerak");
        if (user.TotpEnabled) return Problem(409, "Ikki bosqichli kirish allaqachon yoqilgan");
        var secret = Totp.NewSecret();
        await store.SetTotpSecret(user.Id, dp.Protect(secret), ct);
        return Results.Ok(new { secret = Totp.Base32(secret), otpauthUri = Totp.OtpAuthUri("CRM", user.Email, secret) });
    }

    private static async Task<IResult> MfaEnable(CodeRequest req, ClaimsPrincipal u, IdentityStore store, DataProtector dp, IAccessService acl, CancellationToken ct)
    {
        var uid = Claim(u, "sub")!.Value;
        var (enc, enabled) = await store.GetTotp(uid, ct);
        if (enc is null || enabled) return Problem(409, "Avval sozlashni boshlang");
        var step = Totp.Verify(dp.Unprotect(enc), req.Code ?? "", DateTimeOffset.UtcNow);
        if (step is null || !await store.UseTotpStep(uid, step.Value, ct)) return Problem(400, "Kod noto'g'ri", "mfa_invalid");
        var codes = Enumerable.Range(0, 10).Select(_ => TokenService.Base64Url(RandomNumberGenerator.GetBytes(8)).ToUpperInvariant()).ToList();
        await store.EnableTotp(uid, codes.Select(c => TokenService.Hash(c)), ct);
        acl.InvalidateUser(uid);
        return Results.Ok(new { recoveryCodes = codes }); // faqat bir marta ko'rsatiladi
    }

    private static async Task<IResult> MfaDisable(DisableMfaRequest req, ClaimsPrincipal u, IdentityStore store,
        PasswordHasher hasher, DataProtector dp, AuthOptions o, IAccessService acl, CancellationToken ct)
    {
        var user = await store.GetUser(Claim(u, "sub")!.Value, ct);
        if (user is null || !user.TotpEnabled) return Problem(409, "Ikki bosqichli kirish yoqilmagan");
        // O'chirish uchun parol ham, kod ham kerak (sessiya o'g'irlangan taqdirda ham himoya)
        if (!hasher.Verify(req.Password ?? "", user.PasswordHash) || !await CheckSecondFactor(store, dp, user, req.Code ?? "", ct))
        {
            await store.RecordFailure(user.Id, o.MaxFailedLogins, o.LockMinutes, ct);
            return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");
        }
        await store.DisableTotp(user.Id, ct);
        acl.InvalidateUser(user.Id); // MFA majburiy korxonalarga kirish darhol to'xtaydi
        return Results.NoContent();
    }

    // ---------- hisobni o'chirish ----------
    /// <summary>
    /// O'z hisobini o'chirish (qayta tasdiqlash bilan). Faol korxonaning Owner'i bo'lsa — avval ownerlikni topshirish yoki korxonani
    /// o'chirish kerak. A'zoliklar o'chadi, shaxsiy ma'lumot anonimlashtiriladi; audit yozuvlari qoladi (ism/email almashtiriladi).
    /// </summary>
    private static async Task<IResult> DeleteAccount(DeleteAccountRequest req, ClaimsPrincipal u, HttpContext ctx, IdentityStore store,
        IReauthVerifier reauth, IAccessService acl, ProfileStore profiles, Crm.Infrastructure.Storage.IFileStorage storage,
        Microsoft.Extensions.Logging.ILoggerFactory lf, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var owned = await store.OwnedActiveOrgs(uid.Value, ct);
        if (owned.Count > 0)
            return Results.Json(new { title = "Siz korxona egasisiz: avval ownerlikni topshiring yoki korxonani o'chiring", status = 409, code = "owner_of_org", organizations = owned }, statusCode: 409);
        if (!await reauth.Verify(uid.Value, req.Password, req.Code, ct)) return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");
        var avatar = await profiles.AvatarKey(uid.Value, ct);
        if (!await store.DeleteAccount(uid.Value, ct))
            return Results.Json(new { title = "Siz korxona egasisiz: avval ownerlikni topshiring yoki korxonani o'chiring", status = 409, code = "owner_of_org" }, statusCode: 409);
        if (avatar is not null) await ProfileEndpoints.TryDelete(storage, avatar, lf.CreateLogger("Crm.Profile"));
        acl.InvalidateUser(uid.Value);
        ClearCookies(ctx);
        return Results.NoContent();
    }

    // ---------- takliflar ----------
    private static async Task<IResult> CreateInvite(InviteRequest req, ClaimsPrincipal u, HttpContext ctx, IdentityStore store,
        IAccessService acl, IEmailSender mail, AuthOptions o, IPlanService plans, CancellationToken ct)
    {
        var uid = Claim(u, "sub")!.Value; var org = Claim(u, "org");
        if (org is null) return Problem(403, "Korxona tanlanmagan");
        var actor = await acl.Get(org.Value, uid, ct);
        if (actor is null || !actor.Can("members.invite")) return Problem(403, "Taklif qilish huquqi yo'q");
        if (actor.MfaBlocked) return Problem(403, "Bu korxona ikki bosqichli kirishni talab qiladi", "mfa_enrollment_required");
        var email = (req.Email ?? "").Trim();
        if (!ValidEmail(email)) return Problem(400, "Email noto'g'ri", "invalid_email");
        // Rol ko'rinadimi, Owner emasmi, ruxsatlari o'zinikidan oshmaydimi, Adminni faqat Owner beradimi
        if (!await acl.CanAssignRole(actor, req.RoleId, ct)) return Problem(403, "Bu rolni berishga huquqingiz yo'q");
        if (await plans.CheckLimit(org.Value, "users", ct: ct) is { } block)
            return Results.Json(new { title = block.Title, status = 402, code = block.Code, limit = block.Limit, requiredPlan = block.RequiredPlan }, statusCode: 402);
        var raw = TokenService.Base64Url(RandomNumberGenerator.GetBytes(32));
        await store.CreateInvite(org.Value, uid, email, req.RoleId, TokenService.Hash(raw), 7, ctx.Connection.RemoteIpAddress?.ToString(), ct);
        await mail.Send(email, "CRM: sizni jamoaga taklif qilishdi",
            $"Taklifni qabul qilish uchun (7 kun amal qiladi): {o.AppBaseUrl}/auth/accept-invite?token={raw}", ct);
        return Results.Accepted(value: new { message = "Taklif yuborildi" });
    }

    /// <summary>Taklif havolasi ochilganda: qaysi korxona va qaysi email uchun (email yarim yashirin). Faqat token egasiga.</summary>
    private static async Task<IResult> InvitePreview(TokenRequest req, IdentityStore store, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.Token) || req.Token.Length > 200) return Problem(400, "Taklif yaroqsiz", "invite_invalid");
        var p = await store.PreviewInvite(TokenService.Hash(req.Token), ct);
        if (p is null) return Problem(400, "Taklif yaroqsiz yoki muddati tugagan", "invite_invalid");
        return Results.Ok(new { orgName = p.OrgName, email = MaskEmail(p.Email), expiresAt = p.ExpiresAt, hasAccount = p.HasAccount });
    }

    /// <summary>
    /// "ali.valiyev@firma.uz" → "al*****@firma.uz": egasi taniydi, begona to'liq manzilni (hatto uzunligini ham) bilmaydi.
    /// </summary>
    public static string MaskEmail(string email)
    {
        var at = email.LastIndexOf('@'); // domen — oxirgi "@" dan keyin (qo'shtirnoqli lokal qismda ham "@" bo'lishi mumkin)
        if (at <= 0) return "*****";
        var keep = at <= 2 ? 1 : 2;
        return email[..keep] + "*****" + email[at..];
    }

    // ---------- o'z korxonasini yaratish ----------
    /// <summary>
    /// Taklif orqali kelgan (yoki allaqachon korxonasi bor) foydalanuvchi o'z biznesini yuritishi uchun yangi korxona yaratadi:
    /// Owner bo'ladi, korxona bepul tarifda boshlanadi, sessiya darhol yangi korxonaga o'tadi. Ro'yxatdan o'tish "closed" bo'lsa —
    /// yopiq (platforma o'z-o'ziga xizmatni butunlay o'chirgan). Limit: platforma sozlamasi (standart 3).
    /// </summary>
    private static async Task<IResult> CreateOrg(CreateOrgRequest req, ClaimsPrincipal u, HttpContext ctx, IdentityStore store,
        TokenService tokens, AuthOptions o, IAccessService acl, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); var sid = Claim(u, "sid");
        if (uid is null || sid is null) return Problem(401, "Autentifikatsiya kerak");
        var user = await store.GetUser(uid.Value, ct);
        if (user is null || user.Status != "active") return Problem(401, "Autentifikatsiya kerak");
        if (o.RegistrationMode == "closed") return Problem(403, "Yangi korxona yaratish yopiq", "registration_closed");
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 1 or > 100) return Problem(400, "Korxona nomi 1–100 belgi bo'lishi kerak", "invalid_input");

        var (status, orgId, limit) = await store.CreateOwnedOrg(user.Id, name, Ip(ctx), ct);
        if (status == CreateOrgStatus.Inactive) return Problem(401, "Autentifikatsiya kerak");
        if (status == CreateOrgStatus.LimitReached)
            return Results.Json(new { title = $"Siz ko'pi bilan {limit} ta korxonaga egalik qila olasiz", status = 409, code = "org_limit", limit }, statusCode: 409);
        acl.InvalidateUser(user.Id);
        await store.SetSessionOrg(sid.Value, orgId, ct);
        SetAccessCookie(ctx, o, tokens.CreateAccessToken(user.Id, sid.Value, orgId));
        return Results.Created($"/api/v1/orgs/{orgId}", new { orgId, name });
    }

    // ---------- parolni o'zgartirish (tizimga kirgan foydalanuvchi) ----------
    /// <summary>
    /// Qayta tasdiqlash: joriy parol (+ 2FA yoqilgan bo'lsa kod) — sessiya o'g'irlangan bo'lsa ham egasini chiqarib yuborib bo'lmaydi.
    /// Bloklangan hisobda urinish blokni uzaytirmaydi (IReauthVerifier). Muvaffaqiyatda: barcha sessiyalar va tiklash havolalari bekor,
    /// shu qurilmaga yangi sessiya (korxona a'zoligi qayta tekshiriladi), emailga xabar, audit.
    /// </summary>
    private static async Task<IResult> ChangePassword(ChangePasswordRequest req, ClaimsPrincipal u, HttpContext ctx, IdentityStore store,
        PasswordHasher hasher, TokenService tokens, AuthOptions o, IReauthVerifier reauth, IEmailSender mail, AuthMailQueue queue, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var user = await store.GetUser(uid.Value, ct); if (user is null || user.Status != "active") return Problem(401, "Autentifikatsiya kerak");
        if (!ValidPassword(req.NewPassword)) return Problem(400, "Parol kamida 10 belgi bo'lishi kerak", "weak_password");
        if (user.TotpEnabled && string.IsNullOrWhiteSpace(req.Code)) return Problem(403, "Ikki bosqichli kod kerak", "mfa_required");
        if (!await reauth.Verify(user.Id, req.CurrentPassword, req.Code, ct)) return Problem(403, "Joriy parol yoki kod noto'g'ri", "reauth_failed");
        if (req.NewPassword == req.CurrentPassword) return Problem(400, "Yangi parol joriy paroldan farq qilishi kerak", "same_password");

        // Korxona: token'dagi emas, hozirgi a'zolik va MFA siyosati bo'yicha (Refresh bilan bir xil qoida)
        var orgId = Claim(u, "org") is { } oid && (await store.Memberships(user.Id, ct)).Any(m => m.OrgId == oid && (!m.MfaRequired || user.TotpEnabled))
            ? oid : (Guid?)null;
        await store.ChangePassword(user.Id, hasher.Hash(req.NewPassword!), orgId, Ip(ctx));
        await IssueSession(ctx, store, tokens, o, user.Id, orgId, null, CancellationToken.None);
        // Egasi bilmagan o'zgarish bo'lsa darhol sezsin
        var to = user.Email;
        await queue.Enqueue(jt => mail.Send(to, "CRM: parolingiz o'zgartirildi",
            "Hisobingiz paroli hozirgina o'zgartirildi va boshqa qurilmalardagi sessiyalar yopildi. "
            + $"Agar buni siz qilmagan bo'lsangiz, darhol parolni tiklang: {o.AppBaseUrl}/auth/forgot-password", jt), CancellationToken.None);
        return Results.NoContent();
    }

    private static async Task<IResult> AcceptInvite(AcceptInviteRequest req, ClaimsPrincipal u, HttpContext ctx,
        IdentityStore store, PasswordHasher hasher, TokenService tokens, AuthOptions o, IAccessService acl, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.Token) || req.Token.Length > 200) return Problem(400, "Taklif yaroqsiz", "invite_invalid");
        Guid? existing = u.Identity?.IsAuthenticated == true ? Claim(u, "sub") : null;
        (string, string)? newUser = null;
        if (existing is null && o.RegistrationMode == "closed")
            return Problem(403, "Yangi hisob yaratish yopiq: mavjud hisobingiz bilan tizimga kirib qabul qiling", "registration_closed");
        if (existing is null)
        {
            var name = (req.Name ?? "").Trim();
            if (name.Length is < 1 or > 100 || !ValidPassword(req.Password)) return Problem(400, "Ism va parol (kamida 10 belgi) kerak", "invalid_input");
            newUser = (name, hasher.Hash(req.Password!));
        }
        var (status, userId, orgId) = await store.AcceptInvite(TokenService.Hash(req.Token), existing, newUser, ct);
        switch (status)
        {
            case AcceptStatus.InvalidInvite: return Problem(400, "Taklif yaroqsiz yoki muddati tugagan", "invite_invalid");
            case AcceptStatus.EmailMismatch: return Problem(403, "Taklif boshqa email uchun yuborilgan", "invite_email_mismatch");
            case AcceptStatus.UserExists: return Problem(409, "Bu email bilan hisob mavjud: avval tizimga kiring", "login_required");
            case AcceptStatus.AlreadyMember: return Problem(409, "Siz allaqachon a'zosiz", "already_member");
            case AcceptStatus.InviterRevoked: return Problem(400, "Taklif bekor qilingan: taklif qilgan xodim endi bu huquqqa ega emas", "invite_revoked");
            case AcceptStatus.PlanLimit: return Results.Json(new { title = "Korxona tarifida foydalanuvchilar soni to'lgan — administratorga murojaat qiling", status = 402, code = "plan_limit", limit = "users" }, statusCode: 402);
        }
        acl.Invalidate(orgId); // yangi a'zolik: keshdagi eski "a'zo emas" natijasi darhol bekor
        if (existing is null)
        {
            // Yangi foydalanuvchida MFA yo'q: korxona MFA talab qilsa, sessiya shu korxonaga bog'lanmaydi
            var m = (await store.Memberships(userId, ct)).FirstOrDefault(x => x.OrgId == orgId);
            Guid? boundOrg = m is not null && !m.MfaRequired ? orgId : null;
            await IssueSession(ctx, store, tokens, o, userId, boundOrg, null, ct);
        }
        return Results.Ok(new { orgId });
    }
}

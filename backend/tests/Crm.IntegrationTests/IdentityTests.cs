using System.Net;
using System.Security.Cryptography;
using System.Text;
using Crm.Modules.Identity;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class IdentityTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    internal const string Pw = "correct-horse-battery";
    internal static string Email() => $"u{Guid.NewGuid():N}@test.uz";

    internal static async Task<ApiClient> Register(DbApiFactory f, string email, string org = "Org")
    {
        var c = await ApiClient.Create(f);
        var r = await c.Post("/api/v1/auth/register", new { email, password = Pw, name = "Test", organizationName = org });
        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        return c;
    }

    /// <summary>Ro'yxatdan o'tish → emailni tasdiqlash → login. Tayyor, tizimga kirgan mijozni qaytaradi.</summary>
    internal static async Task<(ApiClient C, string Email, Guid OrgId)> Onboard(DbApiFactory f, string? email = null, string org = "Org")
    {
        email ??= Email();
        await Register(f, email, org);
        Assert.Equal(HttpStatusCode.NoContent, (await (await ApiClient.Create(f)).Post("/api/v1/auth/verify-email", new { token = f.Mail.Token(email) })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
        var me = await ApiClient.Json(await c.Get("/api/v1/auth/me"));
        return (c, email, me.GetProperty("activeOrgId").GetGuid());
    }

    [Fact]
    public async Task Register_is_generic_for_new_and_existing_email()
    {
        var email = Email();
        var a = await (await ApiClient.Create(f)).Post("/api/v1/auth/register", new { email, password = Pw, name = "T", organizationName = "O" });
        var b = await (await ApiClient.Create(f)).Post("/api/v1/auth/register", new { email, password = Pw, name = "T", organizationName = "O" });
        Assert.Equal(HttpStatusCode.Accepted, a.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, b.StatusCode);
        Assert.Equal(await a.Content.ReadAsStringAsync(), await b.Content.ReadAsStringAsync());
        Assert.Contains(f.Mail.All, m => m.To == email && m.Subject.Contains("tasdiqlang"));
        Assert.Contains(f.Mail.All, m => m.To == email && m.Subject.Contains("allaqachon"));
    }

    [Fact]
    public async Task Cannot_login_until_email_verified_and_token_is_single_use()
    {
        var email = Email();
        await Register(f, email);
        var c = await ApiClient.Create(f);
        var r = await c.Post("/api/v1/auth/login", new { email, password = Pw });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("email_not_verified", await r.Content.ReadAsStringAsync());
        var token = f.Mail.Token(email);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Post("/api/v1/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
    }

    [Fact]
    public async Task Login_sets_hardened_cookies_and_no_token_in_body()
    {
        var email = Email();
        await Register(f, email);
        var c = await ApiClient.Create(f);
        await c.Post("/api/v1/auth/verify-email", new { token = f.Mail.Token(email) });
        var r = await c.Post("/api/v1/auth/login", new { email, password = Pw });
        Assert.DoesNotContain("eyJ", await r.Content.ReadAsStringAsync());
        var cookies = r.Headers.GetValues("Set-Cookie").ToList();
        foreach (var ck in new[] { cookies.Single(x => x.StartsWith("__Host-at=")), cookies.Single(x => x.StartsWith("__Secure-rt=")) })
        {
            Assert.Contains("httponly", ck, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", ck, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", ck, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Post_without_csrf_or_with_foreign_origin_is_forbidden()
    {
        var c = await ApiClient.Create(f);
        var p = new { email = Email(), password = Pw, name = "T", organizationName = "O" };
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/register", p, csrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/register", p, origin: "https://evil.test")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/register", p, origin: null)).StatusCode);
    }

    [Fact]
    public async Task Weak_password_rejected()
    {
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/auth/register", new { email = Email(), password = "short", name = "T", organizationName = "O" })).StatusCode);
    }

    [Fact]
    public async Task Login_me_logout_flow()
    {
        var (c, _, orgId) = await Onboard(f);
        var me = await ApiClient.Json(await c.Get("/api/v1/auth/me"));
        Assert.Equal(orgId, me.GetProperty("activeOrgId").GetGuid());
        Assert.Equal("owner", me.GetProperty("organizations")[0].GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await c.Post("/api/v1/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Post("/api/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_look_identical()
    {
        var (_, email, _) = await Onboard(f);
        var c = await ApiClient.Create(f);
        var a = await c.Post("/api/v1/auth/login", new { email, password = "wrong-password-1" });
        var b = await c.Post("/api/v1/auth/login", new { email = Email(), password = "wrong-password-1" });
        Assert.Equal(HttpStatusCode.Unauthorized, a.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, b.StatusCode);
        Assert.Equal(await a.Content.ReadAsStringAsync(), await b.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Account_locks_after_repeated_failures_even_with_correct_password()
    {
        var (_, email, _) = await Onboard(f);
        var c = await ApiClient.Create(f);
        for (var i = 0; i < 5; i++) await c.Post("/api/v1/auth/login", new { email, password = "wrong-password-1" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_and_reuse_revokes_whole_family()
    {
        var (c, _, _) = await Onboard(f);
        var oldRt = ReadCookie(c, "__Secure-rt", "/api/v1/auth");
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/refresh")).StatusCode);
        Assert.NotEqual(oldRt, ReadCookie(c, "__Secure-rt", "/api/v1/auth"));

        var attacker = await ApiClient.Create(f);
        attacker.Http.DefaultRequestHeaders.Add("Cookie", $"__Secure-rt={oldRt}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.Post("/api/v1/auth/refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Post("/api/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task Cannot_switch_to_foreign_org_but_can_switch_to_own()
    {
        var (a, _, orgA) = await Onboard(f, org: "A");
        var (_, _, orgB) = await Onboard(f, org: "B");
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Post("/api/v1/auth/switch-org", new { orgId = orgB })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/v1/auth/switch-org", new { orgId = orgA })).StatusCode);
    }

    [Fact]
    public async Task Forged_tokens_are_rejected()
    {
        var c = await ApiClient.Create(f);
        string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var none = $"{B64("{\"alg\":\"none\",\"typ\":\"JWT\"}")}.{B64($"{{\"sub\":\"{Guid.NewGuid()}\",\"sid\":\"{Guid.NewGuid()}\",\"iss\":\"crm\",\"aud\":\"crm-api\",\"exp\":{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}}}")}.";
        var wrongKey = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().CreateToken(new Microsoft.IdentityModel.Tokens.SecurityTokenDescriptor
        {
            Issuer = "crm",
            Audience = "crm-api",
            Expires = DateTime.UtcNow.AddHours(1),
            Claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["sid"] = Guid.NewGuid().ToString() },
            SigningCredentials = new(new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(RandomNumberGenerator.GetBytes(48)), "HS256"),
        });
        foreach (var t in new[] { none, wrongKey })
        {
            var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
            req.Headers.Add("Cookie", $"__Host-at={t}");
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.Http.SendAsync(req)).StatusCode);
        }
    }

    // ---------- parol tiklash ----------
    [Fact]
    public async Task Password_reset_works_once_and_signs_out_everywhere()
    {
        var (c, email, _) = await Onboard(f);
        var anon = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.Accepted, (await anon.Post("/api/v1/auth/forgot-password", new { email })).StatusCode);
        var token = f.Mail.Token(email);
        Assert.Equal(HttpStatusCode.NoContent, (await anon.Post("/api/v1/auth/reset-password", new { token, password = "brand-new-password-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/reset-password", new { token, password = "another-password-22" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Get("/api/v1/auth/me")).StatusCode); // eski sessiya bekor
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.Post("/api/v1/auth/login", new { email, password = "brand-new-password-1" })).StatusCode);
    }

    [Fact]
    public async Task Forgot_password_does_not_reveal_accounts_and_throttles_mail()
    {
        var anon = await ApiClient.Create(f);
        var unknown = Email();
        var a = await anon.Post("/api/v1/auth/forgot-password", new { email = unknown });
        Assert.Equal(HttpStatusCode.Accepted, a.StatusCode);
        Assert.Equal(0, f.Mail.Count(unknown));

        var (_, email, _) = await Onboard(f);
        var before = f.Mail.Count(email);
        await anon.Post("/api/v1/auth/forgot-password", new { email });
        await anon.Post("/api/v1/auth/forgot-password", new { email });
        await anon.Post("/api/v1/auth/forgot-password", new { email });
        Assert.Equal(before + 1, f.Mail.Count(email)); // 60 soniya ichida faqat bitta xat
    }

    // ---------- sessiyalar ----------
    [Fact]
    public async Task Sessions_list_revoke_and_logout_all()
    {
        var (c1, email, _) = await Onboard(f);
        var c2 = await ApiClient.Create(f);
        await c2.Post("/api/v1/auth/login", new { email, password = Pw });
        var list = await ApiClient.Json(await c1.Get("/api/v1/auth/sessions"));
        Assert.Equal(2, list.GetArrayLength());
        var other = list.EnumerateArray().Single(x => !x.GetProperty("current").GetBoolean()).GetProperty("id").GetGuid();

        var req = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/auth/sessions/{other}");
        req.Headers.Add("Origin", ApiClient.Origin); req.Headers.Add("X-CSRF-Token", c1.Csrf!);
        Assert.Equal(HttpStatusCode.NoContent, (await c1.Http.SendAsync(req)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c2.Get("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c1.Get("/api/v1/auth/me")).StatusCode);

        // begona sessiyani bekor qilib bo'lmaydi
        var (stranger, _, _) = await Onboard(f);
        var req2 = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/auth/sessions/{other}");
        req2.Headers.Add("Origin", ApiClient.Origin); req2.Headers.Add("X-CSRF-Token", stranger.Csrf!);
        // o'z sessiyasi emas: 404 (mavjudligi oshkor bo'lmaydi)
        var live = (await ApiClient.Json(await c1.Get("/api/v1/auth/sessions"))).EnumerateArray().Single().GetProperty("id").GetGuid();
        var req3 = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/auth/sessions/{live}");
        req3.Headers.Add("Origin", ApiClient.Origin); req3.Headers.Add("X-CSRF-Token", stranger.Csrf!);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.SendAsync(req3)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await c1.Post("/api/v1/auth/logout-all")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c1.Get("/api/v1/auth/me")).StatusCode);
    }

    // ---------- MFA ----------
    static byte[] FromBase32(string s)
    {
        const string A = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>(); int buf = 0, bits = 0;
        foreach (var ch in s) { buf = (buf << 5) | A.IndexOf(ch); bits += 5; if (bits >= 8) { bytes.Add((byte)((buf >> (bits - 8)) & 0xff)); bits -= 8; } }
        return [.. bytes];
    }

    [Fact]
    public async Task Mfa_setup_enable_login_replay_and_recovery()
    {
        var (c, email, _) = await Onboard(f);
        var setup = await ApiClient.Json(await c.Post("/api/v1/auth/mfa/setup"));
        var secret = FromBase32(setup.GetProperty("secret").GetString()!);
        var step = Totp.CurrentStep(DateTimeOffset.UtcNow);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/auth/mfa/enable", new { code = "000000" })).StatusCode);
        var enr = await c.Post("/api/v1/auth/mfa/enable", new { code = Totp.Code(secret, step) });
        Assert.True(enr.IsSuccessStatusCode, await enr.Content.ReadAsStringAsync());
        var en = await ApiClient.Json(enr);
        var recovery = en.GetProperty("recoveryCodes").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(10, recovery.Count);

        var c2 = await ApiClient.Create(f);
        var noCode = await c2.Post("/api/v1/auth/login", new { email, password = Pw });
        Assert.Equal(HttpStatusCode.Unauthorized, noCode.StatusCode);
        Assert.Contains("mfa_required", await noCode.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await c2.Post("/api/v1/auth/login", new { email, password = Pw, code = "123456" })).StatusCode);

        var good = Totp.Code(secret, step + 1); // keyingi qadam: oyna ichida, oldingi ishlatilganidan yangi
        Assert.Equal(HttpStatusCode.OK, (await c2.Post("/api/v1/auth/login", new { email, password = Pw, code = good })).StatusCode);
        var c3 = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c3.Post("/api/v1/auth/login", new { email, password = Pw, code = good })).StatusCode); // replay

        var c4 = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c4.Post("/api/v1/auth/login", new { email, password = Pw, code = recovery[0] })).StatusCode);
        var c5 = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c5.Post("/api/v1/auth/login", new { email, password = Pw, code = recovery[0] })).StatusCode); // bir martalik
    }

    [Fact]
    public async Task Org_mfa_policy_applies_only_to_that_org()
    {
        var (c, email, orgId) = await Onboard(f);
        await f.Sql($"update organizations set settings = settings || '{{\"mfa_required\": true}}' where id = '{orgId}'");
        var c2 = await ApiClient.Create(f);
        await c2.Post("/api/v1/auth/login", new { email, password = Pw });
        var me = await ApiClient.Json(await c2.Get("/api/v1/auth/me"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, me.GetProperty("activeOrgId").ValueKind); // MFAsiz o'sha korxonaga tushmaydi
        var sw = await c2.Post("/api/v1/auth/switch-org", new { orgId });
        Assert.Equal(HttpStatusCode.Forbidden, sw.StatusCode);
        Assert.Contains("mfa_enrollment_required", await sw.Content.ReadAsStringAsync());
    }

    // ---------- takliflar ----------
    [Fact]
    public async Task Invite_flow_new_user_existing_user_and_rules()
    {
        var (owner, _, orgId) = await Onboard(f, org: "Team");
        var invitee = Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email = invitee, roleId = SystemRoles.Sales })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/v1/orgs/current/invites", new { email = Email(), roleId = SystemRoles.Owner })).StatusCode);

        var anon = await ApiClient.Create(f);
        var token = f.Mail.Token(invitee);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/accept-invite", new { token })).StatusCode); // ism va parol kerak
        var ok = await anon.Post("/api/v1/auth/accept-invite", new { token, name = "Sotuvchi", password = Pw });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var me = await ApiClient.Json(await anon.Get("/api/v1/auth/me"));
        Assert.Equal(orgId, me.GetProperty("activeOrgId").GetGuid());
        Assert.Equal("sales", me.GetProperty("organizations")[0].GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await (await ApiClient.Create(f)).Post("/api/v1/auth/accept-invite", new { token, name = "X", password = Pw })).StatusCode); // bir martalik

        // oddiy a'zo taklif qila olmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.Post("/api/v1/orgs/current/invites", new { email = Email(), roleId = SystemRoles.Viewer })).StatusCode);

        // mavjud foydalanuvchi: tizimga kirgan va email mos
        var (other, otherEmail, _) = await Onboard(f, org: "Other");
        await owner.Post("/api/v1/orgs/current/invites", new { email = otherEmail, roleId = SystemRoles.Manager });
        var t2 = f.Mail.Token(otherEmail);
        var wrong = (await Onboard(f)).C;
        Assert.Equal(HttpStatusCode.Forbidden, (await wrong.Post("/api/v1/auth/accept-invite", new { token = t2 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.Post("/api/v1/auth/accept-invite", new { token = t2 })).StatusCode);
        var orgs = (await ApiClient.Json(await other.Get("/api/v1/auth/me"))).GetProperty("organizations");
        Assert.Equal(2, orgs.GetArrayLength());
    }

    [Fact]
    public async Task Only_owner_can_invite_admins()
    {
        var (owner, _, _) = await Onboard(f, org: "Adm");
        var adminEmail = Email();
        await owner.Post("/api/v1/orgs/current/invites", new { email = adminEmail, roleId = SystemRoles.Admin });
        var admin = await ApiClient.Create(f);
        await admin.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(adminEmail), name = "Admin", password = Pw });
        Assert.Equal(HttpStatusCode.Accepted, (await admin.Post("/api/v1/orgs/current/invites", new { email = Email(), roleId = SystemRoles.Sales })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Post("/api/v1/orgs/current/invites", new { email = Email(), roleId = SystemRoles.Admin })).StatusCode);
    }

    [Fact]
    public async Task Invite_preview_shows_org_and_masked_email_only_for_valid_token()
    {
        var (owner, _, _) = await Onboard(f, org: "Preview Savdo");
        var invitee = $"ali{Guid.NewGuid():N}@firma.uz";
        await owner.Post("/api/v1/orgs/current/invites", new { email = invitee, roleId = SystemRoles.Sales });
        var token = f.Mail.Token(invitee);
        var anon = await ApiClient.Create(f);

        var r = await anon.Post("/api/v1/auth/invite-preview", new { token });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await ApiClient.Json(r);
        Assert.Equal("Preview Savdo", j.GetProperty("orgName").GetString());
        var masked = j.GetProperty("email").GetString()!;
        Assert.StartsWith("al", masked);
        Assert.EndsWith("@firma.uz", masked);
        Assert.DoesNotContain(invitee[..^"@firma.uz".Length], masked); // to'liq manzil oshkor emas
        Assert.False(j.GetProperty("hasAccount").GetBoolean());

        // preview taklifni ishlatib yubormaydi
        Assert.Equal(HttpStatusCode.OK, (await anon.Post("/api/v1/auth/invite-preview", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.Post("/api/v1/auth/accept-invite", new { token, name = "Ali", password = Pw })).StatusCode);

        // qabul qilingan, soxta, bo'sh va juda uzun token — bir xil javob
        foreach (var bad in new[] { token, "nope", "", new string('a', 300) })
        {
            var b = await (await ApiClient.Create(f)).Post("/api/v1/auth/invite-preview", new { token = bad });
            Assert.Equal(HttpStatusCode.BadRequest, b.StatusCode);
            Assert.Contains("invite_invalid", await b.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Invite_preview_reports_existing_account()
    {
        var (owner, _, _) = await Onboard(f, org: "Has Acc");
        var (_, otherEmail, _) = await Onboard(f, org: "Other Acc");
        await owner.Post("/api/v1/orgs/current/invites", new { email = otherEmail, roleId = SystemRoles.Viewer });
        var j = await ApiClient.Json(await (await ApiClient.Create(f)).Post("/api/v1/auth/invite-preview", new { token = f.Mail.Token(otherEmail) }));
        Assert.True(j.GetProperty("hasAccount").GetBoolean());
    }

    [Theory]
    [InlineData("ali.valiyev@firma.uz", "al*****@firma.uz")]
    [InlineData("abc@x.uz", "ab*****@x.uz")]
    [InlineData("ab@x.uz", "a*****@x.uz")]
    [InlineData("a@x.uz", "a*****@x.uz")]
    [InlineData("bad", "*****")]
    public void Mask_email(string input, string expected) => Assert.Equal(expected, IdentityEndpoints.MaskEmail(input));

    [Fact]
    public async Task Change_password_requires_current_password_and_signs_out_other_devices()
    {
        var (c, email, orgId) = await Onboard(f);
        var other = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await other.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);

        // anonim — mumkin emas
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "brand-new-password-1" })).StatusCode);
        // noto'g'ri joriy parol
        var wrong = await c.Post("/api/v1/auth/change-password", new { currentPassword = "wrong-password-xx", newPassword = "brand-new-password-1" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Contains("reauth_failed", await wrong.Content.ReadAsStringAsync());
        // kuchsiz va bir xil parol
        Assert.Contains("weak_password", await (await c.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "short" })).Content.ReadAsStringAsync());
        Assert.Contains("same_password", await (await c.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = Pw })).Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await c.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "brand-new-password-1" })).StatusCode);
        // shu qurilma ishlashda davom etadi (shu korxona bilan), boshqasi chiqarildi
        var me = await c.Get("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(orgId, (await ApiClient.Json(me)).GetProperty("activeOrgId").GetGuid());
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.Get("/api/v1/auth/me")).StatusCode);
        // eski parol ishlamaydi, yangisi ishlaydi; xabar xati yuborildi
        var fresh = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fresh.Post("/api/v1/auth/login", new { email, password = "brand-new-password-1" })).StatusCode);
        Assert.Contains(f.Mail.All, m => m.To == email && m.Subject.Contains("parolingiz o'zgartirildi"));
    }

    [Fact]
    public async Task Change_password_wrong_attempts_lock_the_account_and_locked_attempts_do_not_extend_it()
    {
        var (c, email, _) = await Onboard(f);
        for (var i = 0; i < 5; i++)
            await c.Post("/api/v1/auth/change-password", new { currentPassword = "wrong-password-xx", newPassword = "brand-new-password-1" });
        // to'g'ri parol bilan ham — bloklangan
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "brand-new-password-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);

        // blok paytidagi urinishlar blok muddatini uzaytirmaydi (o'g'irlangan sessiya bilan egasini abadiy bloklab bo'lmaydi)
        var lockedUntil = (DateTime)(await f.Scalar($"select locked_until from users where email='{email}'"))!;
        await Task.Delay(1100);
        for (var i = 0; i < 3; i++)
            await c.Post("/api/v1/auth/change-password", new { currentPassword = "wrong-password-xx", newPassword = "brand-new-password-1" });
        Assert.Equal(lockedUntil, (DateTime)(await f.Scalar($"select locked_until from users where email='{email}'"))!);
    }

    [Fact]
    public async Task Change_password_kills_other_refresh_tokens_and_pending_reset_links()
    {
        var (c, email, _) = await Onboard(f);
        var other = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await other.Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
        // hujumchi oldinroq tiklash havolasini qo'lga kiritgan
        Assert.Equal(HttpStatusCode.Accepted, (await (await ApiClient.Create(f)).Post("/api/v1/auth/forgot-password", new { email })).StatusCode);
        var resetToken = f.Mail.Token(email);

        Assert.Equal(HttpStatusCode.NoContent, (await c.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "brand-new-password-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.Post("/api/v1/auth/refresh")).StatusCode);
        var reset = await (await ApiClient.Create(f)).Post("/api/v1/auth/reset-password", new { token = resetToken, password = "attacker-password-1" });
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Contains("invalid_link", await reset.Content.ReadAsStringAsync());
        // shu qurilmaning yangi refresh'i ishlaydi
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/refresh")).StatusCode);
        // audit: faol korxonada yozuv bor
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log a join users u on u.id::text=a.entity_id where u.email='{email}' and a.action='user.password_changed'"));
    }

    [Fact]
    public async Task Login_and_refresh_racing_an_uncommitted_password_change_get_no_session()
    {
        var (c, email, _) = await Onboard(f);
        // Parol almashtirish tranzaksiyasi: users yangilangan, lekin hali commit qilinmagan (sessiyalar ham hali bekor qilinmagan)
        await using var tx = f.AdminConnection();
        await tx.OpenAsync();
        await using (var b = new Npgsql.NpgsqlCommand("begin; update users set credentials_changed_at=clock_timestamp() where email=@e", tx))
        { b.Parameters.AddWithValue("e", email); await b.ExecuteNonQueryAsync(); }

        var login = (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email, password = Pw }); // eski parol bilan
        var refresh = c.Post("/api/v1/auth/refresh");                                                   // eski refresh token bilan
        await Task.Delay(1500); // ikkalasi ham users qatorini kutib turibdi
        Assert.False(login.IsCompleted); Assert.False(refresh.IsCompleted);
        await using (var cm = new Npgsql.NpgsqlCommand("commit", tx)) await cm.ExecuteNonQueryAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await login).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await refresh).StatusCode);
        Assert.Equal(0L, await f.Scalar($"select count(*) from sessions s join users u on u.id=s.user_id where u.email='{email}' and s.created_at > u.credentials_changed_at"));
        // keyin oddiy kirish ishlaydi
        Assert.Equal(HttpStatusCode.OK, (await (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email, password = Pw })).StatusCode);
    }

    [Fact]
    public async Task Refresh_token_issued_before_a_committed_password_change_is_rejected()
    {
        // Sessiya parol almashgandan oldin yaratilgan, revoke esa (poyga natijasida) uni chetlab o'tgan holat
        var (c, email, _) = await Onboard(f);
        await f.Sql($"update users set credentials_changed_at = clock_timestamp() where email='{email}'");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Post("/api/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task Change_password_requires_csrf_and_second_factor_when_enabled()
    {
        var (c, _, _) = await Onboard(f);
        var body = new { currentPassword = Pw, newPassword = "brand-new-password-1" };
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/change-password", body, csrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/change-password", body, origin: "https://evil.test")).StatusCode);

        var setup = await ApiClient.Json(await c.Post("/api/v1/auth/mfa/setup"));
        var secret = FromBase32(setup.GetProperty("secret").GetString()!);
        Assert.True((await c.Post("/api/v1/auth/mfa/enable", new { code = Totp.Code(secret, Totp.CurrentStep(DateTimeOffset.UtcNow)) })).IsSuccessStatusCode);
        var noCode = await c.Post("/api/v1/auth/change-password", body);
        Assert.Equal(HttpStatusCode.Forbidden, noCode.StatusCode);
        Assert.Contains("mfa_required", await noCode.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "brand-new-password-1", code = "000000" })).StatusCode);
    }

    [Fact]
    public async Task Removed_member_gets_no_org_bound_session_after_password_change()
    {
        var (owner, _, _) = await Onboard(f, org: "Rm Org");
        var memberEmail = Email();
        await owner.Post("/api/v1/orgs/current/invites", new { email = memberEmail, roleId = SystemRoles.Sales });
        var m = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await m.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(memberEmail), name = "M", password = Pw })).StatusCode);
        await f.Sql($"update memberships set status='suspended' where user_id=(select id from users where email='{memberEmail}')");
        Assert.Equal(HttpStatusCode.NoContent, (await m.Post("/api/v1/auth/change-password", new { currentPassword = Pw, newPassword = "brand-new-password-1" })).StatusCode);
        var me = await ApiClient.Json(await m.Get("/api/v1/auth/me"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, me.GetProperty("activeOrgId").ValueKind);
    }

    [Fact]
    public async Task Invites_of_orgs_being_deleted_cannot_be_previewed_or_accepted()
    {
        var (owner, _, orgId) = await Onboard(f, org: "Susp Org");
        var invitee = Email();
        await owner.Post("/api/v1/orgs/current/invites", new { email = invitee, roleId = SystemRoles.Sales });
        var token = f.Mail.Token(invitee);
        await f.Sql($"update organizations set status='deleting', purge_after=now()+interval '30 days' where id='{orgId}'");
        var anon = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/invite-preview", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/accept-invite", new { token, name = "X", password = Pw })).StatusCode);
    }

    static string ReadCookie(ApiClient c, string name, string path) =>
        c.Jar.GetCookies(new Uri("https://localhost" + path)).Cast<System.Net.Cookie>().Single(x => x.Name == name).Value;
}

public class RateLimitTests(RateLimitTests.LowLimitFactory f) : IClassFixture<RateLimitTests.LowLimitFactory>
{
    public sealed class LowLimitFactory : DbApiFactory { public override int RateLimit => 3; }

    [Fact]
    public async Task Login_is_rate_limited_per_ip()
    {
        var c = await ApiClient.Create(f);
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++) codes.Add((await c.Post("/api/v1/auth/login", new { email = "x@y.uz", password = "wrong-password-1" })).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }

    [Fact]
    public async Task Refresh_has_its_own_limit_so_offices_behind_one_ip_are_not_signed_out()
    {
        // Umumiy auth chegarasi 3/daq; refresh unga qo'shilmaydi va undan to'smaydi
        var c = await ApiClient.Create(f);
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 8; i++) codes.Add((await c.Post("/api/v1/auth/refresh")).StatusCode);
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, codes);
        Assert.All(codes, x => Assert.Equal(HttpStatusCode.Unauthorized, x)); // cookie yo'q — 401, lekin 429 emas
    }

    [Fact]
    public async Task New_auth_endpoints_are_rate_limited()
    {
        var c = await ApiClient.Create(f);
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++) codes.Add((await c.Post("/api/v1/auth/invite-preview", new { token = "x" })).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }
}

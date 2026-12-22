using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Crm.Modules.Business;
using Crm.Modules.Identity;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Xavfsizlik auditi (2026-12-22, 1-bo'lim) tuzatishlari.</summary>
public class SecurityHardeningTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }
    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();
    static async Task<string?> Code(HttpResponseMessage r) =>
        (await ApiClient.Json(r)).TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;

    async Task<(ApiClient C, Guid Id)> Member(ApiClient owner, Guid role, string? email = null)
    {
        email ??= IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = role })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "A'zo", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    WebApplicationFactory<Program> With(params (string Key, string Value)[] settings) =>
        f.WithWebHostBuilder(b => { foreach (var (k, v) in settings) b.UseSetting(k, v); });

    // ---------- 1. Telegram tokeni loglarga tushmaydi ----------
    [Fact]
    public async Task Telegram_bot_token_never_reaches_logs()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        const string token = "987654:LEAK-CHECK-SECRET-TOKEN";
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/telegram_bot", new { enabled = true, secrets = new { botToken = token } })).StatusCode);
        await J(await o.Post("/api/v1/integrations/telegram_bot/connect"));
        Assert.Contains(f.AiHttp.All, x => x.Url.Contains("LEAK-CHECK-SECRET-TOKEN")); // so'rov haqiqatan yuborildi
        Assert.DoesNotContain(f.Logs.All, l => l.Contains("LEAK-CHECK-SECRET-TOKEN"));
    }

    // ---------- 2. MFA siyosati /me/tasks va taklif yaratishda ----------
    [Fact]
    public async Task Mfa_policy_hides_my_tasks_and_blocks_invites()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var me = await UserId(o);
        await J(await o.Post("/api/v1/tasks", new { title = "MFA-yashirin-vazifa", assigneeUserId = me }));
        Assert.Contains("MFA-yashirin-vazifa", await (await o.Get("/api/v1/me/tasks")).Content.ReadAsStringAsync());

        await f.Sql($"update organizations set settings = settings || '{{\"mfa_required\": true}}'::jsonb where id = '{org}'");
        f.Services.GetRequiredService<IAccessService>().Invalidate(org);

        var tasks = await o.Get("/api/v1/me/tasks");
        Assert.Equal(HttpStatusCode.OK, tasks.StatusCode);
        Assert.DoesNotContain("MFA-yashirin-vazifa", await tasks.Content.ReadAsStringAsync());
        var inv = await o.Post("/api/v1/orgs/current/invites", new { email = IdentityTests.Email(), roleId = SystemRoles.Sales });
        Assert.Equal(HttpStatusCode.Forbidden, inv.StatusCode);
        Assert.Equal("mfa_enrollment_required", await Code(inv));
    }

    // ---------- 3. Takliflar: ro'yxat, bekor qilish, taklif qilgan odam chiqarilsa ----------
    [Fact]
    public async Task Invites_can_be_listed_revoked_and_die_with_their_inviter()
    {
        var (owner, _, org) = await IdentityTests.Onboard(f);
        var (admin, adminId) = await Member(owner, SystemRoles.Admin);
        var (sales, _) = await Member(owner, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Get("/api/v1/orgs/current/invites")).StatusCode);

        string e1 = IdentityTests.Email(), e2 = IdentityTests.Email(), e3 = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await admin.Post("/api/v1/orgs/current/invites", new { email = e1, roleId = SystemRoles.Sales })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await admin.Post("/api/v1/orgs/current/invites", new { email = e2, roleId = SystemRoles.Sales })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email = e3, roleId = SystemRoles.Admin })).StatusCode);
        var list = await J(await owner.Get("/api/v1/orgs/current/invites"));
        var i1 = list.EnumerateArray().Single(x => x.GetProperty("email").GetString() == e1);
        Assert.Equal(adminId, i1.GetProperty("invitedBy").GetGuid());
        var i3 = list.EnumerateArray().Single(x => x.GetProperty("email").GetString() == e3).GetProperty("id").GetGuid();

        // Admin, Owner yuborgan Admin taklifini bekor qila olmaydi (huquqdan oshirib bo'lmaydi); o'zinikini — ha
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Delete($"/api/v1/orgs/current/invites/{i3}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Delete($"/api/v1/orgs/current/invites/{i1.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Delete($"/api/v1/orgs/current/invites/{i1.GetProperty("id").GetGuid()}")).StatusCode);
        var fresh = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await fresh.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(e1), name = "X", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where org_id = '{org}' and action = 'member.invite_revoked'"));

        // Taklif qilgan Admin Kuzatuvchiga tushirildi — uning takliflari qabul qilinmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/members/{adminId}", new { roleId = SystemRoles.Viewer })).StatusCode);
        var r2 = await (await ApiClient.Create(f)).Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(e2), name = "X", password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.Equal("invite_revoked", await Code(r2));

        // Qayta Admin → yangi taklif → a'zolikdan chiqarildi: kutayotgan takliflari o'chadi
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/members/{adminId}", new { roleId = SystemRoles.Admin })).StatusCode);
        var e4 = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await admin.Post("/api/v1/orgs/current/invites", new { email = e4, roleId = SystemRoles.Sales })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/members/{adminId}")).StatusCode);
        Assert.Equal(0L, await f.Scalar($"select count(*) from invites where org_id = '{org}' and invited_by = '{adminId}' and accepted_at is null"));
        Assert.Equal(HttpStatusCode.BadRequest, (await (await ApiClient.Create(f)).Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(e4), name = "X", password = IdentityTests.Pw })).StatusCode);
        // Owner'ning taklifi esa amal qiladi
        Assert.Equal(HttpStatusCode.OK, (await (await ApiClient.Create(f)).Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(e3), name = "Yangi admin", password = IdentityTests.Pw })).StatusCode);
    }

    // ---------- 4. SMS-pumping ----------
    async Task<(ApiClient O, Guid Org)> SmsOrg()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/sms_eskiz", new { enabled = true, config = new { email = "a@b.uz", from = "4546" }, secrets = new { password = "good" } })).StatusCode);
        await J(await o.Post("/api/v1/automation/rules", new
        {
            name = "Lidga SMS",
            trigger = "lead.created",
            actions = new object[] { new { type = "send_sms", text = "Salom {name}! Holat: {status}" } },
        }));
        return (o, org);
    }
    List<FakeAiHttp.Req> Sms() => f.AiHttp.All.Where(x => x.Url.EndsWith("/message/sms/send")).ToList();
    Task<int> RunAutomation() => f.Services.GetRequiredService<AutomationWorker>().RunOnce();

    [Fact]
    public async Task Public_lead_text_is_not_put_into_sms()
    {
        var (o, _) = await SmsOrg();
        var key = (await J(await o.Post("/api/v1/web-forms", new { name = "Sayt", fields = new[] { "name", "phone" } }))).GetProperty("publicKey").GetString()!;
        var anon = f.CreateClient();
        Assert.True((await anon.PostAsJsonAsync($"/api/v1/public/forms/{key}", new { name = "YUTUQ! http://evil.example/win", phone = "+998 90 700 00 01" })).IsSuccessStatusCode);
        var before = Sms().Count;
        await RunAutomation();
        var sms = Sms().Skip(before).ToList();
        Assert.Single(sms);
        Assert.Contains("998907000001", sms[0].Body);
        Assert.Contains("Salom ! Holat: New", sms[0].Body); // "strip" (standart): ism qo'yilmadi, xavfsiz maydon — qo'yildi
        Assert.DoesNotContain("evil", sms[0].Body);

        // "sanitize": faqat harf/raqam/bo'shliq, qisqartirilgan
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch("/api/v1/org/settings", new { smsPublicPlaceholders = "sanitize" })).StatusCode);
        Assert.True((await anon.PostAsJsonAsync($"/api/v1/public/forms/{key}", new { name = "Ali http://evil.example/win", phone = "+998 90 700 00 02" })).IsSuccessStatusCode);
        before = Sms().Count;
        await RunAutomation();
        var s2 = Sms().Skip(before).Single();
        Assert.Contains("Salom Ali httpevilexamplewin", s2.Body);
        Assert.DoesNotContain("://", s2.Body);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch("/api/v1/org/settings", new { smsPublicPlaceholders = "everything" })).StatusCode);

        // Ichki (xodim kiritgan) lid — matn o'zgarishsiz
        await J(await o.Post("/api/v1/leads", new { name = "Dilnoza", phone = "+998 90 700 00 03", source = "phone" }));
        before = Sms().Count;
        await RunAutomation();
        Assert.Contains("Salom Dilnoza!", Sms().Skip(before).Single().Body);
    }

    [Fact]
    public async Task Sms_daily_caps_per_number_and_per_org()
    {
        var (o, org) = await SmsOrg();
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch("/api/v1/org/settings", new { smsDailyLimitPerNumber = 1, smsDailyLimit = 3 })).StatusCode);
        var settings = await J(await o.Get("/api/v1/org/settings"));
        Assert.Equal(1, settings.GetProperty("smsDailyLimitPerNumber").GetInt32());
        var before = Sms().Count;
        await J(await o.Post("/api/v1/leads", new { name = "A", phone = "+998 91 000 00 01" }));
        await J(await o.Post("/api/v1/leads", new { name = "B", phone = "91 000 00 01" })); // o'sha raqam
        await RunAutomation();
        Assert.Equal(1, Sms().Count - before);
        Assert.Equal(1L, await f.Scalar($"select count(*) from sms_sends where org_id = '{org}'"));

        foreach (var n in new[] { "02", "03", "04" }) await J(await o.Post("/api/v1/leads", new { name = "C" + n, phone = "+998 91 000 00 " + n }));
        await RunAutomation();
        Assert.Equal(3, Sms().Count - before); // korxona chegarasi: kuniga 3
        Assert.Equal(1L, await f.Scalar($"select count(*) from automation_runs where org_id = '{org}' and status = 'error' and message like '%chegarasi%'"));
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch("/api/v1/org/settings", new { smsDailyLimit = -1 })).StatusCode);
    }

    // ---------- 5. Telegram webhooklari — har bir hook alohida chegarada ----------
    [Fact]
    public async Task Telegram_webhooks_are_rate_limited_per_hook()
    {
        using var app = With(("PublicWebhooks:RateLimitPerMinute", "2"), ("PublicForms:RateLimitPerMinute", "1"));
        var http = app.CreateClient();
        async Task<HttpStatusCode> Hit(string hook) => (await http.PostAsJsonAsync($"/api/v1/public/telegram/{hook}", new { update_id = 1 })).StatusCode;
        var a = new string('a', 32); var b = new string('b', 32);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await Hit(a));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await Hit(a));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Hit(a));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await Hit(b)); // boshqa bot — ta'sir qilmaydi
        // Sayt formalari chegarasi (1/daq) webhooklar chegarasiga ta'sir qilmaydi va aksincha
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await http.PostAsJsonAsync($"/api/v1/public/forms/{new string('x', 32)}", new { email = "a@b.uz" })).StatusCode);
    }

    // ---------- 6. Payme/Click: hisob holati qulf ostida ----------
    HttpClient Payme()
    {
        var http = f.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("Paycom:payme-test-key")));
        return http;
    }
    static async Task<JsonElement> Rpc(HttpClient http, string method, object prms)
    {
        var r = await http.PostAsJsonAsync("/api/v1/public/payments/payme", new { jsonrpc = "2.0", id = 1, method, @params = prms });
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return d.RootElement.Clone();
    }
    static int Err(JsonElement r) => r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e.GetProperty("code").GetInt32() : 0;

    async Task<(ApiClient O, Guid Org, long Number)> Checkout()
    {
        await f.Sql("update plans set price_monthly_uzs = 150000 where code = 'standard'");
        f.Services.GetRequiredService<IPlanService>().InvalidateAll();
        var (o, _, org) = await IdentityTests.Onboard(f);
        var co = await J(await o.Post("/api/v1/billing/checkout", new { plan = "standard", months = 1, provider = "payme" }));
        return (o, org, co.GetProperty("number").GetInt64());
    }

    [Fact]
    public async Task Payme_perform_refuses_invoice_that_is_no_longer_pending()
    {
        var (o, org, number) = await Checkout();
        var pm = Payme();
        var t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var ext = "sec-tx-" + Guid.NewGuid().ToString("N");
        Assert.Equal(1, (await Rpc(pm, "CreateTransaction", new { id = ext, time = t0, amount = 15000000, account = new { invoice_id = number.ToString() } })).GetProperty("result").GetProperty("state").GetInt32());
        await f.Sql($"update billing_invoices set status = 'cancelled' where number = {number}");
        Assert.Equal(-31008, Err(await Rpc(pm, "PerformTransaction", new { id = ext })));
        Assert.Equal(1, (await Rpc(pm, "CheckTransaction", new { id = ext })).GetProperty("result").GetProperty("state").GetInt32()); // o'zgarmadi
        Assert.Equal("cancelled", await f.Scalar($"select status from billing_invoices where number = {number}"));
        Assert.NotEqual("standard", (await J(await o.Get("/api/v1/billing"))).GetProperty("plan").GetProperty("code").GetString());
        _ = org;
    }

    [Fact]
    public async Task Checkout_does_not_cancel_old_invoices_with_active_transaction()
    {
        var (o, org, number) = await Checkout();
        var t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.Equal(0, Err(await Rpc(Payme(), "CreateTransaction", new { id = "keep-" + number, time = t0, amount = 15000000, account = new { invoice_id = number.ToString() } })));
        var other = (await J(await o.Post("/api/v1/billing/checkout", new { plan = "standard", months = 2, provider = "click" }))).GetProperty("number").GetInt64();
        await f.Sql($"update billing_invoices set created_at = now() - interval '2 days' where number in ({number}, {other})");
        await J(await o.Post("/api/v1/billing/checkout", new { plan = "standard", months = 1, provider = "payme" }));
        Assert.Equal("pending", await f.Scalar($"select status from billing_invoices where number = {number}"));   // to'lanmoqda — tegilmadi
        Assert.Equal("cancelled", await f.Scalar($"select status from billing_invoices where number = {other}")); // tranzaksiyasiz eski — bekor
        // Endi to'lov yakunlanadi
        Assert.Equal(2, (await Rpc(Payme(), "PerformTransaction", new { id = "keep-" + number })).GetProperty("result").GetProperty("state").GetInt32());
        _ = org;
    }

    [Fact]
    public void Payment_ip_allowlist_fails_closed_in_production()
    {
        IConfiguration Cfg(params (string, string)[] kv) => new ConfigurationBuilder().AddInMemoryCollection(kv.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build();
        Assert.True(BillingPayments.FailClosed(Cfg(), production: true));
        Assert.False(BillingPayments.FailClosed(Cfg(), production: false));
        Assert.False(BillingPayments.FailClosed(Cfg(("Payments:AllowAnyIp", "true")), production: true));
    }

    // ---------- 7. Bloklash muddati o'tgach hisoblagich noldan; kirish chegarasi ----------
    [Fact]
    public async Task Lockout_counter_resets_after_lock_expires()
    {
        var (_, email, _) = await IdentityTests.Onboard(f);
        await f.Sql($"update users set failed_logins = 5, locked_until = now() - interval '1 minute' where email = '{email}'");
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Post("/api/v1/auth/login", new { email, password = "noto'g'ri-parol-123" })).StatusCode);
        Assert.Equal(1, await f.Scalar($"select failed_logins from users where email = '{email}'"));
        Assert.Equal(true, await f.Scalar($"select locked_until is null from users where email = '{email}'"));
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/login", new { email, password = IdentityTests.Pw })).StatusCode);
    }

    [Fact]
    public async Task Login_failures_are_throttled_per_account_and_per_ip()
    {
        var (_, a, _) = await IdentityTests.Onboard(f);
        var (_, b, _) = await IdentityTests.Onboard(f);
        var (_, z, _) = await IdentityTests.Onboard(f);
        using var app = With(("Auth:LoginFailuresPerAccount", "3"), ("Auth:LoginFailuresPerIp", "5"));
        var c = await ApiClient.Create(app);
        Task<HttpResponseMessage> Login(string email, string pw) => c.Post("/api/v1/auth/login", new { email, password = pw });
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(a, "xato-parol-0000")).StatusCode);
        var blocked = await Login(a, IdentityTests.Pw); // to'g'ri parol ham — hisob chegarasi tugagan
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("login_throttled", await Code(blocked));
        Assert.Equal(HttpStatusCode.OK, (await Login(b, IdentityTests.Pw)).StatusCode); // boshqa hisob hali ochiq
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(b, "xato-parol-0000")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(z, IdentityTests.Pw)).StatusCode); // IP chegarasi (5) tugadi
    }

    // ---------- 8. Past darajadagilar ----------
    [Fact]
    public async Task ThreeCx_requires_token_and_hook_can_be_rotated()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/pbx", new { enabled = true, config = new { }, secrets = new { } })).StatusCode);
        var path = new Uri((await J(await o.Post("/api/v1/integrations/pbx/connect"))).GetProperty("webhookUrl").GetString()!).AbsolutePath;
        var http = f.CreateClient();
        var noToken = await http.GetAsync($"{path}/3cx/lookup?number=998901112233");
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal("token_required", await Code(noToken));

        // Shablon tokenni o'zi yaratadi va manzillarga qo'shadi
        var xml = await (await o.Get("/api/v1/integrations/pbx/3cx-template")).Content.ReadAsStringAsync();
        var token = System.Text.RegularExpressions.Regex.Match(xml, @"lookup\?token=([A-Za-z0-9_\-%]+)&").Groups[1].Value;
        Assert.NotEmpty(token);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"{path}/3cx/lookup?token={token}&number=998901112233")).StatusCode);
        var viaHeader = new HttpRequestMessage(HttpMethod.Get, $"{path}/3cx/lookup?number=998901112233");
        viaHeader.Headers.Add("X-Crm-Token", Uri.UnescapeDataString(token));
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(viaHeader)).StatusCode);

        var rot = await J(await o.Post("/api/v1/integrations/pbx/rotate"));
        var newPath = new Uri(rot.GetProperty("webhookUrl").GetString()!).AbsolutePath;
        var newToken = rot.GetProperty("token").GetString()!;
        Assert.NotEqual(path, newPath);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{path}/3cx/lookup?token={token}&number=998901112233")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"{newPath}/3cx/lookup?token={token}&number=998901112233")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"{newPath}/3cx/lookup?token={Uri.EscapeDataString(newToken)}&number=998901112233")).StatusCode);
    }

    [Fact]
    public async Task Failed_api_key_attempts_are_throttled_per_ip()
    {
        using var app = With(("ApiKeys:FailedPerMinutePerIp", "3"));
        HttpClient Key(string k)
        {
            var h = app.CreateDefaultClient(new Uri("https://localhost"));
            h.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", k);
            return h;
        }
        // Har safar boshqa prefiks: prefiks bo'yicha chegara buni ushlamas edi
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Key($"crm_{i:D12}_noto-gri-kalit-qiymati").GetAsync("/api/v1/customers")).StatusCode);
        var r = await Key("crm_999999999999_noto-gri-kalit-qiymati").GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
        Assert.Equal("api_key_throttled", await Code(r));
    }

    [Fact]
    public async Task Platform_ai_quota_is_also_per_org()
    {
        using var app = With(("Ai:PlatformHourlyLimitPerOrg", "2"), ("Ai:PlatformHourlyLimitPerUser", "100"));
        var (o, email, _) = await IdentityTests.Onboard(f);
        var cust = await Id(await o.Post("/api/v1/customers", new { name = "AI mijoz", email = IdentityTests.Email() }));
        var c = await ApiClient.Create(app);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/login", new { email, password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Post($"/api/v1/ai/customers/{cust}/insight", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Post($"/api/v1/ai/customers/{cust}/insight", new { })).StatusCode);
        var third = await c.Post($"/api/v1/ai/customers/{cust}/insight", new { });
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("ai_org_rate_limited", await Code(third));
    }

    [Theory]
    [InlineData("64:ff9b::a00:1", true)]       // NAT64 → 10.0.0.1
    [InlineData("64:ff9b:1::1", true)]
    [InlineData("2002:a00:1::1", true)]        // 6to4
    [InlineData("2001:0:4136:e378::1", true)]  // Teredo
    [InlineData("::ffff:10.0.0.1", true)]      // IPv4-mapped
    [InlineData("::10.0.0.1", true)]           // IPv4-compatible
    [InlineData("100.64.0.1", true)]           // CGNAT
    [InlineData("1.1.1.1", false)]
    [InlineData("2606:4700:4700::1111", false)]
    public void Ssrf_blocklist_covers_translation_ranges(string ip, bool blocked) =>
        Assert.Equal(blocked, WebhookNetwork.IsPrivate(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("https://pbx.example.uz/rec/1.mp3", true)]
    [InlineData("http://10.0.0.5/rec.wav", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,<script>", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("ftp://pbx/rec.mp3", false)]
    [InlineData("/relative/rec.mp3", false)]
    public void Recording_url_only_http_or_https(string url, bool ok) =>
        Assert.Equal(ok, TelephonyStore.SafeRecordingUrl(url) is not null);

    [Fact]
    public async Task Auth_mails_have_per_email_cooldown_and_can_be_sent_in_background()
    {
        var (_, email, _) = await IdentityTests.Onboard(f);
        var anon = await ApiClient.Create(f);
        var before = f.Mail.Count(email);
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Accepted, (await anon.Post("/api/v1/auth/register", new { email, password = IdentityTests.Pw, name = "T", organizationName = "O" })).StatusCode);
        Assert.Equal(1, f.Mail.All.Count(m => m.To == email && m.Subject.Contains("allaqachon")));
        Assert.Equal(before + 1, f.Mail.Count(email));

        // Fon rejimi: javob darhol 202, xat navbatdan yuboriladi
        using var app = With(("Auth:BackgroundMail", "true"));
        var (_, e2, _) = await IdentityTests.Onboard(f);
        var c = await ApiClient.Create(app);
        var n = f.Mail.Count(e2);
        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/forgot-password", new { email = e2 })).StatusCode);
        for (var i = 0; i < 50 && f.Mail.Count(e2) == n; i++) await Task.Delay(100);
        Assert.Equal(n + 1, f.Mail.Count(e2));
    }

    [Fact]
    public async Task Deal_and_invoice_customer_must_be_in_users_scope()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var foreign = await Id(await owner.Post("/api/v1/customers", new { name = "Boshqaning mijozi", email = IdentityTests.Email() }));
        var (sales, _) = await Member(owner, SystemRoles.Manager); // jamoa ko'lami, jamoasiz — faqat o'ziniki
        var mine = await Id(await sales.Post("/api/v1/customers", new { name = "O'z mijozim", email = IdentityTests.Email() }));

        var bad = await sales.Post("/api/v1/deals", new { title = "Ko'lamdan tashqari", customerId = foreign });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("bad_reference", await Code(bad));
        Assert.Equal(HttpStatusCode.Created, (await sales.Post("/api/v1/deals", new { title = "O'zimniki", customerId = mine })).StatusCode);
        var item = new[] { new { description = "Xizmat", quantity = 1, unitPrice = 100 } };
        Assert.Equal(HttpStatusCode.BadRequest, (await sales.Post("/api/v1/invoices", new { customerId = foreign, dueDate = "2027-01-31", items = item })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await sales.Post("/api/v1/invoices", new { customerId = mine, dueDate = "2027-01-31", items = item })).StatusCode);
        // Korxona ko'lamidagi Owner uchun hammasi ochiq
        Assert.Equal(HttpStatusCode.Created, (await owner.Post("/api/v1/deals", new { title = "Owner", customerId = mine })).StatusCode);
    }

    // ---------- 9. Ro'yxatdan o'tish rejimi va CAPTCHA ----------
    [Fact]
    public async Task Registration_mode_is_enforced_and_exposed()
    {
        var o = f.Services.GetRequiredService<AuthOptions>();
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var anon = await ApiClient.Create(f);
        try
        {
            Assert.Equal("open", (await J(await anon.Get("/api/v1/auth/config"))).GetProperty("registration").GetString());

            o.Registration = "invite";
            Assert.Equal("invite", (await J(await anon.Get("/api/v1/auth/config"))).GetProperty("registration").GetString());
            var r = await anon.Post("/api/v1/auth/register", new { email = IdentityTests.Email(), password = IdentityTests.Pw, name = "T", organizationName = "O" });
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Equal("registration_invite", await Code(r));
            var e1 = IdentityTests.Email();
            Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email = e1, roleId = SystemRoles.Sales })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await (await ApiClient.Create(f)).Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(e1), name = "Taklif", password = IdentityTests.Pw })).StatusCode);

            o.Registration = "closed";
            Assert.Equal("registration_closed", await Code(await anon.Post("/api/v1/auth/register", new { email = IdentityTests.Email(), password = IdentityTests.Pw, name = "T", organizationName = "O" })));
            var e2 = IdentityTests.Email();
            Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email = e2, roleId = SystemRoles.Sales })).StatusCode);
            var closed = await (await ApiClient.Create(f)).Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(e2), name = "Taklif", password = IdentityTests.Pw });
            Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
            Assert.Equal("registration_closed", await Code(closed));
        }
        finally { o.Registration = "open"; }
    }

    [Fact]
    public async Task Turnstile_captcha_is_optional_and_enforced_when_configured()
    {
        var o = f.Services.GetRequiredService<CaptchaOptions>();
        var anon = await ApiClient.Create(f);
        Assert.Equal(JsonValueKind.Null, (await J(await anon.Get("/api/v1/auth/config"))).GetProperty("captcha").ValueKind); // kalitsiz — o'chiq
        var (owner, _, _) = await IdentityTests.Onboard(f); // CAPTCHA o'chiq: odatdagi oqim
        var key = (await J(await owner.Post("/api/v1/web-forms", new { name = "F", fields = new[] { "name", "email" } }))).GetProperty("publicKey").GetString()!;
        try
        {
            o.TurnstileSecret = "test-secret"; o.TurnstileSiteKey = "test-site-key";
            var cfg = (await J(await anon.Get("/api/v1/auth/config"))).GetProperty("captcha");
            Assert.Equal("test-site-key", cfg.GetProperty("siteKey").GetString());
            Assert.DoesNotContain("test-secret", cfg.GetRawText());
            Assert.False(cfg.GetProperty("webForms").GetBoolean());

            var body = new { email = IdentityTests.Email(), password = IdentityTests.Pw, name = "T", organizationName = "O" };
            var noCaptcha = await anon.Post("/api/v1/auth/register", body);
            Assert.Equal(HttpStatusCode.BadRequest, noCaptcha.StatusCode);
            Assert.Equal("captcha_required", await Code(noCaptcha));
            Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/register", new { body.email, body.password, body.name, body.organizationName, captchaToken = "bad-token" })).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await anon.Post("/api/v1/auth/register", new { body.email, body.password, body.name, body.organizationName, captchaToken = "ok-token" })).StatusCode);
            Assert.Contains(f.AiHttp.All, x => x.Url.Contains("challenges.cloudflare.com") && x.Body.Contains("secret=test-secret"));
            Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/forgot-password", new { email = body.email })).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await anon.Post("/api/v1/auth/forgot-password", new { email = body.email, captchaToken = "ok-token" })).StatusCode);

            var http = f.CreateClient();
            Assert.True((await http.PostAsJsonAsync($"/api/v1/public/forms/{key}", new { name = "A", email = "a1@b.uz" })).IsSuccessStatusCode); // formalar uchun o'chiq
            o.WebForms = true;
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync($"/api/v1/public/forms/{key}", new { name = "A", email = "a2@b.uz" })).StatusCode);
            Assert.True((await http.PostAsJsonAsync($"/api/v1/public/forms/{key}", new Dictionary<string, string> { ["name"] = "A", ["email"] = "a3@b.uz", ["cf-turnstile-response"] = "ok-token" })).IsSuccessStatusCode);
        }
        finally { o.TurnstileSecret = null; o.TurnstileSiteKey = null; o.WebForms = false; }
    }
}

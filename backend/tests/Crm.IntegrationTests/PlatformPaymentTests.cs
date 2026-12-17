using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Platforma admini (2FA majburiy, tariflar, korxonalar) va obuna to'lovi: Payme Merchant API, Click SHOP API.</summary>
public class PlatformPaymentTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }

    // Har bir test yangi klass nusxasida ishlaydi — admin sessiyasi fabrika bo'yicha bir marta yaratiladi
    static readonly Dictionary<DbApiFactory, (ApiClient Client, bool Mfa)> Admins = [];
    static readonly SemaphoreSlim AdminLock = new(1, 1);

    async Task<ApiClient> Admin(bool mfa = true)
    {
        await AdminLock.WaitAsync();
        try
        {
            if (!Admins.TryGetValue(f, out var a))
            {
                var (c, _, _) = await IdentityTests.Onboard(f, f.PlatformAdminEmail, "Platforma");
                a = (c, false);
            }
            if (mfa && !a.Mfa)
            {
                var setup = await J(await a.Client.Post("/api/v1/auth/mfa/setup"));
                var secret = AccessTests.FromBase32(setup.GetProperty("secret").GetString()!);
                var step = Crm.Modules.Identity.Totp.CurrentStep(DateTimeOffset.UtcNow);
                Assert.Equal(HttpStatusCode.OK, (await a.Client.Post("/api/v1/auth/mfa/enable", new { code = Crm.Modules.Identity.Totp.Code(secret, step) })).StatusCode);
                a = (a.Client, true);
            }
            Admins[f] = a;
            return a.Client;
        }
        finally { AdminLock.Release(); }
    }

    async Task SetPrice(string plan, decimal? price)
    {
        var admin = await Admin();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Patch($"/api/v1/platform/plans/{plan}", new { priceMonthlyUzs = price })).StatusCode);
    }

    [Fact]
    public async Task Platform_admin_requires_listed_email_and_2fa()
    {
        var (user, _, _) = await IdentityTests.Onboard(f);
        Assert.False((await J(await user.Get("/api/v1/platform/me"))).GetProperty("admin").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Get("/api/v1/platform/orgs")).StatusCode);

        // 2FA yoqilmagan admin (alohida fabrika holati bo'lsa) — mfa_required
        var admin = await Admin(mfa: false);
        if ((await J(await admin.Get("/api/v1/platform/me"))).GetProperty("mfaRequired").GetBoolean())
        {
            var r = await admin.Get("/api/v1/platform/orgs");
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Contains("mfa_required", await r.Content.ReadAsStringAsync());
        }
        admin = await Admin();
        var orgs = await J(await admin.Get("/api/v1/platform/orgs?limit=200"));
        Assert.True(orgs.GetProperty("total").GetInt32() >= 2);

        // Korxona tarifini o'zgartirish → darhol kuchga kiradi, platforma jurnaliga yoziladi
        var (o, _, org) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Put($"/api/v1/platform/orgs/{org}/subscription", new { plan = "free", status = "active", note = "test" })).StatusCode);
        Assert.Equal("free", (await J(await o.Get("/api/v1/billing"))).GetProperty("plan").GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Put($"/api/v1/platform/orgs/{org}/subscription", new { plan = "gold", status = "active" })).StatusCode);
        var members = await J(await admin.Get($"/api/v1/platform/orgs/{org}/members"));
        Assert.True(members[0].GetProperty("isOwner").GetBoolean());

        // Tarif jadvali: limit va imkoniyatlar tekshiriladi
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Patch("/api/v1/platform/plans/free", new { features = new[] { "teleport" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Patch("/api/v1/platform/plans/free", new { limits = new { users = -1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Patch("/api/v1/platform/plans/gold", new { name = "Oltin" })).StatusCode);
        var plans = await J(await admin.Get("/api/v1/platform/plans"));
        Assert.Contains("business", plans.EnumerateArray().Select(p => p.GetProperty("code").GetString()));

        var health = await J(await admin.Get("/api/v1/platform/health"));
        Assert.True(health.GetProperty("db").GetProperty("orgs").GetInt64() >= 2);
        Assert.True(health.GetProperty("providers").GetProperty("payme").GetBoolean());
        var audit = await J(await admin.Get("/api/v1/platform/audit"));
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("action").GetString() == "subscription.set" && a.GetProperty("orgId").GetGuid() == org);
    }

    // ---------------- Payme ----------------
    HttpClient PaymeClient(string key = "payme-test-key")
    {
        var http = f.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("Paycom:" + key)));
        return http;
    }
    static async Task<JsonElement> Rpc(HttpClient http, string method, object prms)
    {
        var r = await http.PostAsJsonAsync("/api/v1/public/payments/payme", new { jsonrpc = "2.0", id = 7, method, @params = prms });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return d.RootElement.Clone();
    }
    static int Err(JsonElement r) => r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e.GetProperty("code").GetInt32() : 0;

    /// <summary>Provayder IP ro'yxati: ruxsat etilgan tarmoqdan — odatiy javob, begona manzildan — rad (Payme -32504, Click -8).</summary>
    [Fact]
    public async Task Payment_callbacks_accept_only_allowed_source_ips()
    {
        using var guarded = f.WithWebHostBuilder(b =>
        {
            b.UseSetting("Payments:Payme:AllowedIps", "203.0.113.0/24, 198.51.100.7");
            b.UseSetting("Payments:Click:AllowedIps", "198.51.100.7");
            b.ConfigureServices(s => s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, TestRemoteIp>());
        });
        HttpClient From(string ip, bool payme)
        {
            var http = guarded.CreateClient();
            http.DefaultRequestHeaders.Add("X-Test-Ip", ip);
            if (payme) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("Paycom:payme-test-key")));
            return http;
        }
        var prm = new { amount = 100, account = new { invoice_id = "999999999" } };
        Assert.Equal(-31050, Err(await Rpc(From("203.0.113.44", true), "CheckPerformTransaction", prm))); // ruxsat: hisob topilmadi
        Assert.Equal(-31050, Err(await Rpc(From("198.51.100.7", true), "CheckPerformTransaction", prm)));
        Assert.Equal(-32504, Err(await Rpc(From("192.0.2.10", true), "CheckPerformTransaction", prm)));  // begona manzil

        FormUrlEncodedContent Form() => new(new Dictionary<string, string> { ["service_id"] = "111", ["action"] = "0", ["click_trans_id"] = "1", ["merchant_trans_id"] = "1", ["amount"] = "1", ["sign_time"] = "x", ["sign_string"] = "x" });
        var bad = await (await From("192.0.2.10", false).PostAsync("/api/v1/public/payments/click/prepare", Form())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(-8, bad.GetProperty("error").GetInt32());
        var ok = await (await From("198.51.100.7", false).PostAsync("/api/v1/public/payments/click/prepare", Form())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(-1, ok.GetProperty("error").GetInt32()); // manzil o'tdi, imzo noto'g'ri
    }

    sealed class TestRemoteIp : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            app.Use(nxt => ctx =>
            {
                if (IPAddress.TryParse(ctx.Request.Headers["X-Test-Ip"].ToString(), out var ip)) ctx.Connection.RemoteIpAddress = ip;
                return nxt(ctx);
            });
            next(app);
        };
    }

    [Fact]
    public async Task Payme_full_cycle_extends_subscription_and_refund_reverts()
    {
        await SetPrice("standard", 150000);
        var (o, _, org) = await IdentityTests.Onboard(f);
        var prov = await J(await o.Get("/api/v1/billing/providers"));
        Assert.True(prov.GetProperty("payme").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/billing/checkout", new { plan = "free", months = 1, provider = "payme" })).StatusCode);
        var co = await J(await o.Post("/api/v1/billing/checkout", new { plan = "standard", months = 3, provider = "payme" }));
        Assert.Equal(450000m, co.GetProperty("amount").GetDecimal());
        var number = co.GetProperty("number").GetInt64();
        var url = co.GetProperty("url").GetString()!;
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(url[(url.LastIndexOf('/') + 1)..]));
        Assert.Contains($"m=test-merchant;ac.invoice_id={number};a=45000000", decoded);

        var bad = PaymeClient("wrong");
        Assert.Equal(-32504, Err(await Rpc(bad, "CheckPerformTransaction", new { amount = 45000000, account = new { invoice_id = number.ToString() } })));
        var pm = PaymeClient();
        Assert.Equal(-31050, Err(await Rpc(pm, "CheckPerformTransaction", new { amount = 45000000, account = new { invoice_id = "999999999" } })));
        Assert.Equal(-31001, Err(await Rpc(pm, "CheckPerformTransaction", new { amount = 100, account = new { invoice_id = number.ToString() } })));
        Assert.True((await Rpc(pm, "CheckPerformTransaction", new { amount = 45000000, account = new { invoice_id = number.ToString() } })).GetProperty("result").GetProperty("allow").GetBoolean());

        var t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var created = await Rpc(pm, "CreateTransaction", new { id = "pm-tx-1", time = t0, amount = 45000000, account = new { invoice_id = number.ToString() } });
        Assert.Equal(1, created.GetProperty("result").GetProperty("state").GetInt32());
        // Takroriy Create — o'sha javob; boshqa tranzaksiya — hisob band
        Assert.Equal(created.GetProperty("result").GetProperty("transaction").GetString(),
            (await Rpc(pm, "CreateTransaction", new { id = "pm-tx-1", time = t0, amount = 45000000, account = new { invoice_id = number.ToString() } })).GetProperty("result").GetProperty("transaction").GetString());
        Assert.Equal(-31099, Err(await Rpc(pm, "CreateTransaction", new { id = "pm-tx-2", time = t0, amount = 45000000, account = new { invoice_id = number.ToString() } })));

        var performed = await Rpc(pm, "PerformTransaction", new { id = "pm-tx-1" });
        Assert.Equal(2, performed.GetProperty("result").GetProperty("state").GetInt32());
        Assert.Equal(2, (await Rpc(pm, "PerformTransaction", new { id = "pm-tx-1" })).GetProperty("result").GetProperty("state").GetInt32()); // idempotent
        Assert.Equal(-31003, Err(await Rpc(pm, "PerformTransaction", new { id = "nope" })));

        var billing = await J(await o.Get("/api/v1/billing"));
        Assert.Equal("standard", billing.GetProperty("plan").GetProperty("code").GetString());
        Assert.Equal("active", billing.GetProperty("plan").GetProperty("status").GetString());
        var paidUntil = billing.GetProperty("plan").GetProperty("paidUntil").GetDateTimeOffset();
        Assert.InRange(paidUntil, DateTimeOffset.UtcNow.AddMonths(3).AddDays(-1), DateTimeOffset.UtcNow.AddMonths(3).AddDays(1));
        var inv = (await J(await o.Get("/api/v1/billing/invoices")))[0];
        Assert.Equal("paid", inv.GetProperty("status").GetString());
        Assert.Equal(-31051, Err(await Rpc(pm, "CheckPerformTransaction", new { amount = 45000000, account = new { invoice_id = number.ToString() } })));

        var check = (await Rpc(pm, "CheckTransaction", new { id = "pm-tx-1" })).GetProperty("result");
        Assert.Equal(2, check.GetProperty("state").GetInt32());
        Assert.True(check.GetProperty("perform_time").GetInt64() > 0);
        var stmt = (await Rpc(pm, "GetStatement", new { from = t0 - 1000, to = t0 + 1000 })).GetProperty("result").GetProperty("transactions");
        Assert.Contains(stmt.EnumerateArray(), x => x.GetProperty("id").GetString() == "pm-tx-1" && x.GetProperty("account").GetProperty("invoice_id").GetString() == number.ToString());

        // Qaytarish: holat -2, muddat olib tashlanadi
        var cancel = await Rpc(pm, "CancelTransaction", new { id = "pm-tx-1", reason = 5 });
        Assert.Equal(-2, cancel.GetProperty("result").GetProperty("state").GetInt32());
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        var after = (await J(await o.Get("/api/v1/billing"))).GetProperty("plan");
        Assert.True(after.GetProperty("paidUntil").GetDateTimeOffset() < DateTimeOffset.UtcNow.AddDays(1));
        Assert.Equal("refunded", (await J(await o.Get("/api/v1/billing/invoices")))[0].GetProperty("status").GetString());

        // Bajarilmagan tranzaksiyani bekor qilish: -1, hisob yana to'lanishi mumkin bo'ladi
        var co2 = await J(await o.Post("/api/v1/billing/checkout", new { plan = "standard", months = 1, provider = "payme" }));
        var n2 = co2.GetProperty("number").GetInt64().ToString();
        await Rpc(pm, "CreateTransaction", new { id = "pm-tx-3", time = t0, amount = 15000000, account = new { invoice_id = n2 } });
        Assert.Equal(-1, (await Rpc(pm, "CancelTransaction", new { id = "pm-tx-3", reason = 3 })).GetProperty("result").GetProperty("state").GetInt32());
        Assert.Equal(-31008, Err(await Rpc(pm, "PerformTransaction", new { id = "pm-tx-3" })));
        Assert.True((await Rpc(pm, "CheckPerformTransaction", new { amount = 15000000, account = new { invoice_id = n2 } })).GetProperty("result").GetProperty("allow").GetBoolean());
    }

    // ---------------- Click ----------------
    static string Md5(string s) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(s)));

    async Task<JsonElement> Click(string path, Dictionary<string, string> form)
    {
        var r = await f.CreateClient().PostAsync($"/api/v1/public/payments/click/{path}", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return d.RootElement.Clone();
    }

    [Fact]
    public async Task Click_prepare_complete_with_signature()
    {
        await SetPrice("business", 300000);
        var (o, _, org) = await IdentityTests.Onboard(f);
        var co = await J(await o.Post("/api/v1/billing/checkout", new { plan = "business", months = 1, provider = "click" }));
        Assert.StartsWith("https://my.click.uz/services/pay?service_id=111&merchant_id=222&amount=300000.00&transaction_param=", co.GetProperty("url").GetString());
        var number = co.GetProperty("number").GetInt64().ToString();
        const string clickTx = "9001"; const string amount = "300000.00"; const string time = "2026-12-17 10:00:00";
        Dictionary<string, string> Prepare(string sign) => new()
        {
            ["click_trans_id"] = clickTx,
            ["service_id"] = "111",
            ["click_paydoc_id"] = "5",
            ["merchant_trans_id"] = number,
            ["amount"] = amount,
            ["action"] = "0",
            ["error"] = "0",
            ["error_note"] = "Success",
            ["sign_time"] = time,
            ["sign_string"] = sign,
        };
        Assert.Equal(-1, (await Click("prepare", Prepare("deadbeef"))).GetProperty("error").GetInt32());
        var prep = await Click("prepare", Prepare(Md5(clickTx + "111" + "click-secret" + number + amount + "0" + time)));
        Assert.Equal(0, prep.GetProperty("error").GetInt32());
        var prepareId = prep.GetProperty("merchant_prepare_id").GetInt64().ToString();

        var wrongAmount = Prepare(Md5(clickTx + "111" + "click-secret" + number + "1.00" + "0" + time)); wrongAmount["amount"] = "1.00";
        Assert.Equal(-2, (await Click("prepare", wrongAmount)).GetProperty("error").GetInt32());

        Dictionary<string, string> Complete(string pid) => new()
        {
            ["click_trans_id"] = clickTx,
            ["service_id"] = "111",
            ["click_paydoc_id"] = "5",
            ["merchant_trans_id"] = number,
            ["merchant_prepare_id"] = pid,
            ["amount"] = amount,
            ["action"] = "1",
            ["error"] = "0",
            ["error_note"] = "Success",
            ["sign_time"] = time,
            ["sign_string"] = Md5(clickTx + "111" + "click-secret" + number + pid + amount + "1" + time),
        };
        Assert.Equal(-6, (await Click("complete", Complete("123456789"))).GetProperty("error").GetInt32());
        var done = await Click("complete", Complete(prepareId));
        Assert.Equal(0, done.GetProperty("error").GetInt32());
        Assert.Equal(-4, (await Click("complete", Complete(prepareId))).GetProperty("error").GetInt32()); // takror — allaqachon to'langan

        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        var plan = (await J(await o.Get("/api/v1/billing"))).GetProperty("plan");
        Assert.Equal("business", plan.GetProperty("code").GetString());
        Assert.Equal("active", plan.GetProperty("status").GetString());

        // Seller (egasi emas) to'lov qila olmaydi
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Admin })).StatusCode);
        var adm = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await adm.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Admin", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adm.Post("/api/v1/billing/checkout", new { plan = "business", months = 1, provider = "click" })).StatusCode);
    }

    [Fact]
    public async Task Paid_period_expiry_falls_back_to_free()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        await f.Scalar($"update org_subscriptions set status = 'active', plan_code = 'business', trial_ends_at = null, paid_until = now() - interval '1 minute' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        var plan = (await J(await o.Get("/api/v1/billing"))).GetProperty("plan");
        Assert.Equal("free", plan.GetProperty("code").GetString());
        Assert.Equal("expired", plan.GetProperty("status").GetString());
    }
}

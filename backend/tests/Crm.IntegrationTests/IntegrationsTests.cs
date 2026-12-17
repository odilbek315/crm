using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Crm.Modules.Business;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

public class IntegrationsTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }

    /// <summary>Cookie'siz, faqat API kalit bilan ishlaydigan mijoz (tashqi dastur kabi).</summary>
    HttpClient KeyClient(string key)
    {
        var h = f.CreateDefaultClient(new Uri("https://localhost"));
        h.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return h;
    }

    async Task<(ApiClient C, Guid UserId)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Member", password = IdentityTests.Pw })).StatusCode);
        var me = await ApiClient.Json(await c.Get("/api/v1/auth/me"));
        return (c, me.GetProperty("user").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Api_key_is_limited_to_its_scopes_its_org_and_business_endpoints_and_can_be_revoked()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (o2, _, _) = await IdentityTests.Onboard(f);
        var mine = (await J(await o.Post("/api/v1/customers", new { name = "Mening mijozim", email = IdentityTests.Email() }))).GetProperty("id").GetGuid();
        var other = (await J(await o2.Post("/api/v1/customers", new { name = "Begona", email = IdentityTests.Email() }))).GetProperty("id").GetGuid();

        // doira katalogda yo'q bo'lsa (masalan, a'zolarni boshqarish) — rad
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/developer/api-keys", new { name = "x", scopes = new[] { "members.manage" } })).StatusCode);

        var created = await J(await o.Post("/api/v1/developer/api-keys", new { name = "ERP", scopes = new[] { "customers.read" } }));
        var key = created.GetProperty("key").GetString()!;
        Assert.StartsWith("crm_", key);
        var list = await J(await o.Get("/api/v1/developer/api-keys"));
        Assert.DoesNotContain(key, list.GetRawText()); // kalit qayta ko'rsatilmaydi
        Assert.Equal((long)0, (long)(await f.Scalar($"select count(*) from api_keys where key_hash::text like '%{key}%'"))!);

        var http = KeyClient(key);
        var page = await J(await http.GetAsync("/api/v1/customers"));
        var ids = page.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(mine, ids);
        Assert.DoesNotContain(other, ids);                                                                  // boshqa korxona ko'rinmaydi
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/customers/{other}")).StatusCode);
        // doiradan tashqari: yozish, boshqa bo'lim, boshqaruv, shaxsiy endpointlar
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("/api/v1/customers", new { name = "Y", email = IdentityTests.Email() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/v1/deals")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/v1/developer/api-keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/v1/members")).StatusCode);

        // bekor qilingach — 401
        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/developer/api-keys/{created.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/v1/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await KeyClient("crm_aaaaaaaaaaaa_noto-gri-kalit-qiymati").GetAsync("/api/v1/customers")).StatusCode);
    }

    [Fact]
    public async Task Api_key_write_works_and_follows_creator_access()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (admin, adminId) = await AddMember(o, SystemRoles.Admin);
        var key = (await J(await admin.Post("/api/v1/developer/api-keys", new { name = "Sayt", scopes = new[] { "leads.read", "leads.write" } }))).GetProperty("key").GetString()!;
        var http = KeyClient(key);
        var r = await http.PostAsJsonAsync("/api/v1/leads", new { name = "Saytdan lid", email = IdentityTests.Email(), source = "web" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        // yaratuvchi korxonadan chiqarilsa kalit ishlamaydi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/members/{adminId}")).StatusCode);
        await Task.Delay(TimeSpan.FromSeconds(11)); // huquqlar keshi (10 s)
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/v1/leads")).StatusCode);
    }

    [Fact]
    public async Task Only_integration_managers_see_keys_and_secrets_are_never_returned()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (sales, _) = await AddMember(o, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Get("/api/v1/developer/api-keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Put("/api/v1/integrations/ai_gemini", new { secrets = new { apiKey = "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.Get("/api/v1/integrations/catalog")).StatusCode); // katalog hammaga

        Assert.Equal(HttpStatusCode.NotFound, (await o.Put("/api/v1/integrations/yoq_provayder", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Put("/api/v1/integrations/didox", new { })).StatusCode); // rejada
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/integrations/ai_gemini", new { config = new { boshqa = "1" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/integrations/ai_gemini", new { })).StatusCode); // kalit majburiy

        const string secret = "AIzaSy-maxfiy-kalit-1234";
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/ai_gemini", new { config = new { model = "gemini-2.5-flash" }, secrets = new { apiKey = secret } })).StatusCode);
        var list = await J(await o.Get("/api/v1/integrations"));
        Assert.DoesNotContain(secret, list.GetRawText());
        var g = list.EnumerateArray().Single(x => x.GetProperty("provider").GetString() == "ai_gemini");
        Assert.Equal("…1234", g.GetProperty("secretHint").GetString());
        Assert.True(g.GetProperty("hasSecret").GetBoolean());
        // bazada ham ochiq holda yo'q; audit va jurnalda ham
        Assert.Equal((long)0, (long)(await f.Scalar($"select count(*) from integrations where position(convert_to('maxfiy', 'UTF8') in secret_enc) > 0"))!);
        Assert.Equal((long)0, (long)(await f.Scalar($"select count(*) from audit_log where data::text like '%maxfiy%'"))!);

        // maxfiy maydon bo'sh qoldirilsa eski kalit saqlanadi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/ai_gemini", new { config = new { model = "gemini-2.5-pro" } })).StatusCode);
        var store = f.Services.GetRequiredService<IntegrationStore>();
        var orgId = Guid.Parse((await J(await o.Get("/api/v1/org/access"))).GetProperty("orgId").GetString()!);
        var uid = Guid.Parse((await J(await o.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetString()!);
        var loaded = await store.Load(orgId, uid, "ai_gemini", default);
        Assert.Equal(secret, loaded!.Value.Secrets["apiKey"]);
        Assert.Equal("gemini-2.5-pro", loaded.Value.Config["model"]);

        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete("/api/v1/integrations/ai_gemini")).StatusCode);
        Assert.Null(await store.Load(orgId, uid, "ai_gemini", default));
        var log = await J(await o.Get("/api/v1/integrations/log"));
        Assert.True(log.GetArrayLength() >= 2);
    }

    [Fact]
    public async Task Webhook_rejects_internal_urls_and_delivers_signed_events()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        foreach (var bad in new[] { "http://hooks.example.test/x", "https://127.0.0.1/x", "https://10.1.2.3/x", "https://localhost/x", "https://user:pw@hooks.example.test/x", "ftp://x" })
            Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/developer/webhooks", new { url = bad, events = new[] { "lead.created" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/developer/webhooks", new { url = "https://hooks.example.test/x", events = new[] { "yoq.hodisa" } })).StatusCode);

        var url = $"https://hooks.example.test/{Guid.NewGuid():N}";
        var wh = await J(await o.Post("/api/v1/developer/webhooks", new { url, events = new[] { "lead.created", "invoice.created", "deal.won" } }));
        var secret = wh.GetProperty("secret").GetString()!;
        Assert.DoesNotContain(secret, (await J(await o.Get("/api/v1/developer/webhooks"))).GetRawText());

        await J(await o.Post("/api/v1/leads", new { name = "Webhook lid", email = IdentityTests.Email() }));
        await J(await o.Post("/api/v1/customers", new { name = "Obuna qilinmagan hodisa", email = IdentityTests.Email() })); // customer.created tanlanmagan
        var dispatcher = f.Services.GetRequiredService<WebhookDispatcher>();
        await dispatcher.RunOnce();
        var got = f.Hooks.All.Where(x => x.Url == url).ToList();
        var one = Assert.Single(got);
        Assert.Equal("lead.created", one.Headers["X-CRM-Event"]);
        var doc = JsonDocument.Parse(one.Body).RootElement;
        Assert.Equal("Webhook lid", doc.GetProperty("data").GetProperty("name").GetString());
        // imzoni qabul qiluvchi tomondagi kabi tekshiramiz
        var sig = one.Headers["X-CRM-Signature"].Split(',').ToDictionary(p => p.Split('=')[0], p => p.Split('=')[1]);
        var expect = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{sig["t"]}.{one.Body}")));
        Assert.Equal(expect, sig["v1"]);

        // xato javob: qayta urinish rejalashtiriladi, muvaffaqiyatda "delivered"
        f.Hooks.Status = HttpStatusCode.InternalServerError;
        try
        {
            Assert.Equal(HttpStatusCode.Accepted, (await o.Post($"/api/v1/developer/webhooks/{wh.GetProperty("id").GetGuid()}/ping", new { })).StatusCode);
            await dispatcher.RunOnce();
        }
        finally { f.Hooks.Status = HttpStatusCode.OK; }
        var del = await J(await o.Get($"/api/v1/developer/webhooks/{wh.GetProperty("id").GetGuid()}/deliveries"));
        var ping = del.EnumerateArray().Single(x => x.GetProperty("event").GetString() == "ping");
        Assert.Equal("pending", ping.GetProperty("status").GetString());
        Assert.Equal(500, ping.GetProperty("lastStatus").GetInt32());
        Assert.Contains(del.EnumerateArray(), x => x.GetProperty("status").GetString() == "delivered");

        // boshqa korxona bu webhookni ko'rmaydi/ping qila olmaydi
        var (o2, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NotFound, (await o2.Post($"/api/v1/developer/webhooks/{wh.GetProperty("id").GetGuid()}/ping", new { })).StatusCode);
        Assert.Equal(0, (await J(await o2.Get($"/api/v1/developer/webhooks/{wh.GetProperty("id").GetGuid()}/deliveries"))).GetArrayLength());
    }

    [Fact]
    public async Task Webhooks_stop_on_downgrade_and_resume_on_upgrade()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var url = $"https://hooks.example.test/{Guid.NewGuid():N}";
        var wh = (await J(await o.Post("/api/v1/developer/webhooks", new { url, events = new[] { "lead.created" } }))).GetProperty("id").GetGuid();
        var dispatcher = f.Services.GetRequiredService<WebhookDispatcher>();

        await J(await o.Post("/api/v1/leads", new { name = "Navbatda qolgan", email = IdentityTests.Email() })); // navbatga tushdi
        // Sinov tugadi — Bepul tarifda "api" yo'q
        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        await J(await o.Post("/api/v1/leads", new { name = "Tarif tushgandan keyin", email = IdentityTests.Email() }));
        await dispatcher.RunOnce();
        Assert.DoesNotContain(f.Hooks.All, x => x.Url == url);
        Assert.Equal(1L, await f.Scalar($"select count(*) from webhook_deliveries where webhook_id = '{wh}'")); // yangi hodisa navbatga tushmadi
        Assert.Equal("failed", await f.Scalar($"select status from webhook_deliveries where webhook_id = '{wh}'"));

        // Tarif qayta ko'tarildi — sozlama saqlangan, yangi hodisalar yana yuboriladi
        await f.Scalar($"update org_subscriptions set status = 'active', plan_code = 'business', trial_ends_at = null, paid_until = now() + interval '30 days' where org_id = '{org}' returning 1");
        await J(await o.Post("/api/v1/leads", new { name = "Qayta yoqildi", email = IdentityTests.Email() }));
        await dispatcher.RunOnce();
        var got = Assert.Single(f.Hooks.All, x => x.Url == url);
        Assert.Contains("Qayta yoqildi", got.Body);
    }

    [Fact]
    public void Private_network_check()
    {
        foreach (var ip in new[] { "127.0.0.1", "10.0.0.5", "172.16.3.4", "192.168.1.226", "169.254.169.254", "100.118.11.15", "::1", "fe80::1", "fd00::1", "::ffff:10.0.0.1", "0.0.0.0" })
            Assert.True(WebhookNetwork.IsPrivate(System.Net.IPAddress.Parse(ip)), ip);
        foreach (var ip in new[] { "8.8.8.8", "195.158.1.1", "2a00:1450:4001::1" })
            Assert.False(WebhookNetwork.IsPrivate(System.Net.IPAddress.Parse(ip)), ip);
    }
}

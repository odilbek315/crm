using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Lid manbalari: kanallar, telefon bilan lid, sayt formasi (UTM, spam, ruxsat etilgan saytlar), hisobot (lid narxi), Telegram bot.</summary>
public class LeadSourceTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }
    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();

    /// <summary>Tashqi sayt: cookie yo'q, CSRF yo'q, boshqa Origin.</summary>
    Task<HttpResponseMessage> Public(string url, object body, string? origin = "https://shop.example.uz")
    {
        var http = f.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (origin is not null) req.Headers.Add("Origin", origin);
        return http.SendAsync(req);
    }

    static async Task<bool> HasNote(ApiClient o, Guid lead, string body) =>
        (await J(await o.Get($"/api/v1/timeline/leads/{lead}"))).EnumerateArray().Any(a =>
            a.GetProperty("type").GetString() == "activity" && a.TryGetProperty("body", out var b) && b.GetString() == body);

    static async Task<JsonElement> Leads(ApiClient o, string q = "") => (await J(await o.Get("/api/v1/leads?limit=100" + q))).GetProperty("items");

    [Fact]
    public async Task Sources_are_seeded_and_leads_accept_phone_without_email()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var src = await J(await o.Get("/api/v1/lead-sources"));
        var codes = src.EnumerateArray().Select(x => x.GetProperty("code").GetString()).ToHashSet();
        Assert.Superset(new HashSet<string?> { "website", "web_form", "telegram", "instagram", "phone", "referral", "other" }, codes);

        var created = await J(await o.Post("/api/v1/lead-sources", new { name = "Ko'rgazma 2026", kind = "event" }));
        Assert.Equal("ko_rgazma_2026", created.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post("/api/v1/lead-sources", new { name = "X", code = "ko_rgazma_2026" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/lead-sources", new { name = "X", code = "Bad Code" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/lead-sources/{created.GetProperty("id").GetGuid()}", new { isActive = false })).StatusCode);

        // Telefon bilan (emailsiz) lid; ikkalasi ham bo'lmasa — 400
        var lead = await Id(await o.Post("/api/v1/leads", new { name = "Qo'ng'iroq qilgan", phone = "+998 90 123 45 67", source = "phone" }));
        var bad = await o.Post("/api/v1/leads", new { name = "Hech narsa" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("Email yoki telefon", (await ApiClient.Json(bad)).GetProperty("title").GetString());
        Assert.Equal("+998 90 123 45 67", (await J(await o.Get($"/api/v1/leads/{lead}"))).GetProperty("phone").GetString());

        // Emailsiz lidni mijozga aylantirib bo'lmaydi (mijozda email majburiy) — tushunarli xato
        var conv = await o.Post($"/api/v1/leads/{lead}/convert", new { });
        Assert.Equal(HttpStatusCode.BadRequest, conv.StatusCode);
        Assert.Equal("email_required", (await ApiClient.Json(conv)).GetProperty("code").GetString());
        // Email qo'shilgach — aylanadi, telefon mijozga o'tadi va lid mijozga bog'lanadi
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/leads/{lead}", new { email = IdentityTests.Email() })).StatusCode);
        var res = await J(await o.Post($"/api/v1/leads/{lead}/convert", new { }));
        var cust = res.GetProperty("customerId").GetGuid();
        Assert.Equal("+998 90 123 45 67", (await J(await o.Get($"/api/v1/customers/{cust}"))).GetProperty("phone").GetString());
        Assert.Equal(cust, (await J(await o.Get($"/api/v1/leads/{lead}"))).GetProperty("convertedCustomerId").GetGuid());
    }

    [Fact]
    public async Task Web_form_creates_leads_with_utm_from_any_site_and_blocks_spam()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var form = await J(await o.Post("/api/v1/web-forms", new { name = "Bosh sahifa", fields = new[] { "name", "email", "phone", "message" } }));
        var key = form.GetProperty("publicKey").GetString()!;
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/web-forms", new { name = "X", fields = new[] { "name" } })).StatusCode); // aloqa maydonisiz

        var url = $"/api/v1/public/forms/{key}";
        var r = await Public(url, new
        {
            name = "Sayt mijozi",
            email = "sayt@example.uz",
            phone = "+998901112233",
            message = "Narxlar kerak",
            utm_source = "google",
            utm_medium = "cpc",
            utm_campaign = "qish_aksiya",
            page = "https://shop.example.uz/narx",
        });
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        Assert.Equal("https://shop.example.uz", r.Headers.GetValues("Access-Control-Allow-Origin").Single());

        var leads = await Leads(o, "&source=web_form");
        Assert.Equal(1, leads.GetArrayLength());
        var l = leads[0];
        Assert.Equal("Sayt mijozi", l.GetProperty("name").GetString());
        Assert.Equal("google", l.GetProperty("utmSource").GetString());
        Assert.Equal("qish_aksiya", l.GetProperty("utmCampaign").GetString());
        Assert.Equal("https://shop.example.uz/narx", l.GetProperty("landingPage").GetString());
        Assert.True(await HasNote(o, l.GetProperty("id").GetGuid(), "Narxlar kerak"));

        // Qayta yuborish (10 daqiqa ichida shu email) — yangi lid yaratilmaydi, xabar izoh bo'lib qo'shiladi
        Assert.Equal(HttpStatusCode.OK, (await Public(url, new { name = "Sayt mijozi", email = "sayt@example.uz", message = "Yana savol" })).StatusCode);
        Assert.Equal(1, (await Leads(o, "&source=web_form")).GetArrayLength());

        // Spam tuzog'i: jim qabul, lid yo'q; aloqasiz — 400; noto'g'ri kalit — 404
        Assert.Equal(HttpStatusCode.OK, (await Public(url, new { name = "Bot", email = "bot@spam.uz", website = "http://spam" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Public(url, new { name = "Faqat ism" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Public("/api/v1/public/forms/" + new string('x', 32), new { email = "a@b.uz" })).StatusCode);
        Assert.Equal(1, (await Leads(o, "&source=web_form")).GetArrayLength());

        // Faqat ruxsat etilgan sayt; o'chirilgan forma — 404
        var id = form.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/web-forms/{id}", new { allowedOrigins = new[] { "https://mysite.uz" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Public(url, new { email = "x@y.uz" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Public(url, new { email = "x@y.uz" }, "https://mysite.uz")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/web-forms/{id}", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Public(url, new { email = "z@y.uz" }, "https://mysite.uz")).StatusCode);

        var forms = await J(await o.Get("/api/v1/web-forms"));
        Assert.Equal(3, forms[0].GetProperty("submissions").GetInt32()); // spam va xatolar hisoblanmaydi
    }

    [Fact]
    public async Task Report_counts_leads_conversions_spend_and_cost_per_lead()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        for (var i = 0; i < 4; i++) await Id(await o.Post("/api/v1/leads", new { name = $"Insta {i}", email = IdentityTests.Email(), source = "instagram" }));
        var conv = await Id(await o.Post("/api/v1/leads", new { name = "Insta yutuq", email = IdentityTests.Email(), source = "instagram" }));
        await Id(await o.Post("/api/v1/leads", new { name = "Tavsiya", email = IdentityTests.Email(), source = "referral" }));

        // Aylantirib, bitimni yutamiz — daromad manbaga yoziladi
        var deal = (await J(await o.Post($"/api/v1/leads/{conv}/convert", new { dealTitle = "Insta bitim", value = 2000 }))).GetProperty("dealId").GetGuid();
        var pipes = await J(await o.Get("/api/v1/pipelines"));
        var won = pipes.EnumerateArray().Single(p => p.GetProperty("isDefault").GetBoolean()).GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("kind").GetString() == "won").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = won })).StatusCode);

        var month = DateTime.UtcNow.ToString("yyyy-MM");
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/lead-sources/spend", new { source = "instagram", month, amount = 1000 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/lead-sources/spend", new { source = "instagram", month = "2026-13", amount = 1 })).StatusCode);

        var rep = await J(await o.Get("/api/v1/lead-sources/report"));
        var insta = rep.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("source").GetString() == "instagram");
        Assert.Equal("Instagram", insta.GetProperty("name").GetString());
        Assert.Equal(5, insta.GetProperty("leads").GetInt32());
        Assert.Equal(1, insta.GetProperty("converted").GetInt32());
        Assert.Equal(20.0m, insta.GetProperty("conversionRate").GetDecimal());
        Assert.Equal(1000m, insta.GetProperty("spend").GetDecimal());
        Assert.Equal(200m, insta.GetProperty("costPerLead").GetDecimal());
        Assert.Equal(1000m, insta.GetProperty("costPerConversion").GetDecimal());
        Assert.Equal(1, insta.GetProperty("wonDeals").GetInt32());
        Assert.Equal(2000m, insta.GetProperty("wonValue").GetDecimal());
        Assert.Equal(100.0m, insta.GetProperty("roi").GetDecimal());
        var refr = rep.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("source").GetString() == "referral");
        Assert.Equal(JsonValueKind.Null, refr.GetProperty("costPerLead").ValueKind); // xarajat kiritilmagan
        Assert.Equal(6, rep.GetProperty("totals").GetProperty("leads").GetInt32());

        var spend = await J(await o.Get($"/api/v1/lead-sources/spend?year={DateTime.UtcNow.Year}"));
        Assert.Equal(1000m, spend[0].GetProperty("amount").GetDecimal());
        // 0 kiritish — o'chiradi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/lead-sources/spend", new { source = "instagram", month, amount = 0 })).StatusCode);
        Assert.Equal(0, (await J(await o.Get("/api/v1/lead-sources/spend"))).GetArrayLength());
    }

    [Fact]
    public async Task Telegram_bot_webhook_creates_lead_and_attaches_contact_and_messages()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NotFound, (await o.Post("/api/v1/integrations/telegram_bot/connect")).StatusCode); // token yo'q
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/telegram_bot", new { enabled = true, secrets = new { botToken = "123456:TEST-token" } })).StatusCode);
        var con = await J(await o.Post("/api/v1/integrations/telegram_bot/connect"));
        Assert.Equal("test_crm_bot", con.GetProperty("username").GetString());

        var setHook = f.AiHttp.All.Last(x => x.Url.Contains("/setWebhook"));
        Assert.Contains("bot123456:TEST-token/setWebhook", setHook.Url);
        using var hookDoc = JsonDocument.Parse(setHook.Body);
        var hookUrl = hookDoc.RootElement.GetProperty("url").GetString()!;
        var secret = hookDoc.RootElement.GetProperty("secret_token").GetString()!;
        Assert.StartsWith("https://crm.example.test/api/v1/public/telegram/", hookUrl);
        var path = new Uri(hookUrl).AbsolutePath;

        async Task<HttpResponseMessage> Update(object message, string? sec)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new { update_id = 1, message }) };
            if (sec is not null) req.Headers.Add("X-Telegram-Bot-Api-Secret-Token", sec);
            return await f.CreateClient().SendAsync(req);
        }
        var chat = new { id = 777001, type = "private" };
        var from = new { id = 777001, first_name = "Aziz", last_name = "Karimov", username = "aziz_k" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await Update(new { message_id = 1, chat, from, text = "/start" }, "wrong")).StatusCode);
        Assert.Equal(0, (await Leads(o, "&source=telegram")).GetArrayLength());

        var before = f.AiHttp.All.Count(x => x.Url.Contains("/sendMessage"));
        Assert.Equal(HttpStatusCode.OK, (await Update(new { message_id = 1, chat, from, text = "/start promo_dec" }, secret)).StatusCode);
        var leads = await Leads(o, "&source=telegram");
        Assert.Equal(1, leads.GetArrayLength());
        Assert.Equal("Aziz Karimov", leads[0].GetProperty("name").GetString());
        Assert.Equal("tg:777001", leads[0].GetProperty("externalRef").GetString());
        Assert.Equal("promo_dec", leads[0].GetProperty("utmCampaign").GetString());
        var greet = f.AiHttp.All.Where(x => x.Url.Contains("/sendMessage")).Skip(before).Single();
        Assert.Contains("request_contact", greet.Body);

        // Kontakt — telefon lidga yoziladi (yangi lid emas); boshqa odamning kontakti qabul qilinmaydi
        Assert.Equal(HttpStatusCode.OK, (await Update(new { message_id = 2, chat, from, contact = new { phone_number = "998935556677", user_id = 999 } }, secret)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Leads(o, "&source=telegram"))[0].GetProperty("phone").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await Update(new { message_id = 3, chat, from, contact = new { phone_number = "998935556677", user_id = 777001 } }, secret)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Update(new { message_id = 4, chat, from, text = "Yetkazib berish bormi?" }, secret)).StatusCode);
        leads = await Leads(o, "&source=telegram");
        Assert.Equal(1, leads.GetArrayLength());
        Assert.Equal("+998935556677", leads[0].GetProperty("phone").GetString());
        Assert.True(await HasNote(o, leads[0].GetProperty("id").GetGuid(), "@aziz_k: Yetkazib berish bormi?"));

        // Guruh xabarlari e'tiborsiz; noma'lum hook — 404
        Assert.Equal(HttpStatusCode.OK, (await Update(new { message_id = 5, chat = new { id = -100, type = "group" }, from, text = "salom" }, secret)).StatusCode);
        Assert.Equal(1, (await Leads(o, "&source=telegram")).GetArrayLength());
        var other = new HttpRequestMessage(HttpMethod.Post, "/api/v1/public/telegram/" + new string('a', 32)) { Content = JsonContent.Create(new { update_id = 1 }) };
        Assert.Equal(HttpStatusCode.NotFound, (await f.CreateClient().SendAsync(other)).StatusCode);

        // Ulanish o'chirilsa — webhook qabul qilinmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/telegram_bot", new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Update(new { message_id = 6, chat, from, text = "hey" }, secret)).StatusCode);
        _ = org;
    }

    [Fact]
    public async Task Free_plan_blocks_forms_report_and_spend()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var key = (await J(await o.Post("/api/v1/web-forms", new { name = "F" }))).GetProperty("publicKey").GetString()!;
        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);

        Assert.Equal(HttpStatusCode.PaymentRequired, (await o.Post("/api/v1/web-forms", new { name = "G" })).StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await o.Get("/api/v1/lead-sources/report")).StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await o.Put("/api/v1/lead-sources/spend", new { source = "x", month = "2026-01", amount = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await Public($"/api/v1/public/forms/{key}", new { email = "a@b.uz" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Get("/api/v1/lead-sources")).StatusCode); // ro'yxat va qo'lda manba tanlash ochiq
    }
}

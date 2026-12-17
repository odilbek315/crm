using System.Net;
using System.Text.Json;
using Crm.Modules.Access;
using Crm.Modules.Business;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Avtomatlashtirish qoidalari, SMS (Eskiz) va xodimning Telegram bildirishnomalari.</summary>
public class AutomationTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }
    Task<int> Run() => f.Services.GetRequiredService<AutomationWorker>().RunOnce();

    async Task<(ApiClient Client, Guid Id)> Seller(ApiClient o, string name)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales })).StatusCode);
        var s = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await s.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name, password = IdentityTests.Pw })).StatusCode);
        return (s, (await J(await s.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Rule_validation_and_permissions()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var meta = await J(await o.Get("/api/v1/automation/meta"));
        Assert.Contains("lead.created", meta.GetProperty("triggers").EnumerateArray().Select(x => x.GetString()));

        async Task<HttpStatusCode> Bad(object body) => (await o.Post("/api/v1/automation/rules", body)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { name = "x", trigger = "lead.exploded", actions = new[] { new { type = "notify", text = "a", to = "owner" } } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { name = "x", trigger = "lead.created", actions = Array.Empty<object>() }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { name = "x", trigger = "lead.created", conditions = new[] { new { field = "password", op = "eq", value = "1" } }, actions = new[] { new { type = "notify", text = "a", to = "owner" } } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { name = "x", trigger = "invoice.paid", actions = new[] { new { type = "set_status", value = "Won" } } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { name = "x", trigger = "lead.created", actions = new[] { new { type = "set_status", value = "Hacked" } } }));

        var id = (await J(await o.Post("/api/v1/automation/rules", new { name = "Ok", trigger = "lead.created", actions = new[] { new { type = "notify", text = "Yangi lid: {name}", to = "owner" } } }))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/automation/rules/{id}", new { enabled = false })).StatusCode);
        var rules = await J(await o.Get("/api/v1/automation/rules"));
        Assert.False(rules[0].GetProperty("enabled").GetBoolean());

        var (seller, _) = await Seller(o, "Sotuvchi");
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.Get("/api/v1/automation/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/automation/rules/{id}")).StatusCode);
    }

    [Fact]
    public async Task Lead_rule_assigns_round_robin_creates_task_and_notifies_only_when_condition_matches()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var (_, a) = await Seller(o, "Alisher");
        var (_, b) = await Seller(o, "Barno");
        var rule = (await J(await o.Post("/api/v1/automation/rules", new
        {
            name = "Telegram lidlari",
            trigger = "lead.created",
            conditions = new[] { new { field = "source", op = "eq", value = "telegram" } },
            actions = new object[]
            {
                new { type = "assign", userIds = new[] { a, b } },
                new { type = "create_task", title = "Qo'ng'iroq qiling: {name}", dueInHours = 2, priority = "HIGH", assignee = "owner" },
                new { type = "notify", text = "Sizga lid: {name}" },
            },
        }))).GetProperty("id").GetGuid();

        var l1 = (await J(await o.Post("/api/v1/leads", new { name = "TG bir", phone = "+998901112233", source = "telegram" }))).GetProperty("id").GetGuid();
        var l2 = (await J(await o.Post("/api/v1/leads", new { name = "TG ikki", phone = "+998901112234", source = "telegram" }))).GetProperty("id").GetGuid();
        var other = (await J(await o.Post("/api/v1/leads", new { name = "Sayt", email = IdentityTests.Email(), source = "website" }))).GetProperty("id").GetGuid();
        Assert.True(await Run() >= 2);

        Assert.Equal(a, await f.Scalar($"select owner_user_id from leads where id = '{l1}'"));
        Assert.Equal(b, await f.Scalar($"select owner_user_id from leads where id = '{l2}'"));
        Assert.NotEqual(a, await f.Scalar($"select owner_user_id from leads where id = '{other}'"));
        // "owner" = yozuv mas'uli (taqsimlangandan keyingi)
        Assert.Equal(a, await f.Scalar($"select assignee_user_id from tasks where org_id = '{org}' and title = 'Qo''ng''iroq qiling: TG bir' and priority = 'HIGH'"));
        Assert.Equal(1L, await f.Scalar($"select count(*) from notifications where user_id = '{b}' and kind = 'automation' and title = 'Sizga lid: TG ikki'"));

        var runs = await J(await o.Get($"/api/v1/automation/runs?ruleId={rule}"));
        Assert.Equal(2, runs.EnumerateArray().Count(x => x.GetProperty("status").GetString() == "ok"));
        Assert.Equal(2, (await J(await o.Get("/api/v1/automation/rules")))[0].GetProperty("runCount").GetInt32());
        // takror ishlatish — navbat bo'sh, ikkinchi marta bajarilmaydi
        await Run();
        Assert.Equal(2L, await f.Scalar($"select count(*) from tasks where org_id = '{org}' and title like 'Qo''ng''iroq qiling:%'"));

        // Tarif tugasa — qoida o'tkaziladi (yozuv yaratiladi, amal bajarilmaydi)
        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await o.Post("/api/v1/automation/rules", new { name = "Y", trigger = "lead.created", actions = new[] { new { type = "notify", text = "a", to = "owner" } } })).StatusCode);
    }

    [Fact]
    public async Task Deal_won_rule_and_status_change_on_customer_do_not_loop()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        await J(await o.Post("/api/v1/automation/rules", new
        {
            name = "Yangi mijoz faol",
            trigger = "customer.created",
            conditions = new[] { new { field = "value", op = "gte", value = "1000" } },
            actions = new object[] { new { type = "set_status", value = "Active" }, new { type = "create_task", title = "Xush kelibsiz qo'ng'irog'i: {name}", assignee = "owner" } },
        }));
        var big = (await J(await o.Post("/api/v1/customers", new { name = "Katta", email = IdentityTests.Email(), status = "Lead", value = 5000 }))).GetProperty("id").GetGuid();
        var small = (await J(await o.Post("/api/v1/customers", new { name = "Kichik", email = IdentityTests.Email(), status = "Lead", value = 10 }))).GetProperty("id").GetGuid();
        await Run();
        Assert.Equal("Active", await f.Scalar($"select status from customers where id = '{big}'"));
        Assert.Equal("Lead", await f.Scalar($"select status from customers where id = '{small}'"));
        Assert.Equal(1L, await f.Scalar($"select count(*) from tasks where org_id = '{org}' and customer_id = '{big}'"));
        // avtomatika qilgan o'zgarish yangi hodisa tug'dirmaydi
        Assert.Equal(0L, await f.Scalar($"select count(*) from automation_events where org_id = '{org}' and processed_at is null"));
    }

    [Fact]
    public async Task Sms_via_eskiz_on_customer_created()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/sms_eskiz", new { enabled = true, config = new { email = "a@b.uz" }, secrets = new { password = "bad-pass" } })).StatusCode);
        var t = await J(await o.Post("/api/v1/integrations/sms_eskiz/test"));
        Assert.False(t.GetProperty("ok").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/sms_eskiz", new { enabled = true, config = new { email = "a@b.uz", from = "4546" }, secrets = new { password = "good" } })).StatusCode);
        Assert.True((await J(await o.Post("/api/v1/integrations/sms_eskiz/test"))).GetProperty("ok").GetBoolean());

        await J(await o.Post("/api/v1/automation/rules", new
        {
            name = "Salom SMS",
            trigger = "customer.created",
            actions = new object[] { new { type = "send_sms", text = "Hurmatli {name}, xaridingiz uchun rahmat!" } },
        }));
        var before = f.AiHttp.All.Count(x => x.Url.EndsWith("/message/sms/send"));
        await J(await o.Post("/api/v1/customers", new { name = "Dilnoza", email = IdentityTests.Email(), phone = "90 123 45 67" }));
        await J(await o.Post("/api/v1/customers", new { name = "Raqamsiz", email = IdentityTests.Email() }));
        await Run();
        var sms = f.AiHttp.All.Where(x => x.Url.EndsWith("/message/sms/send")).Skip(before).ToList();
        Assert.Single(sms);
        Assert.Contains("998901234567", sms[0].Body);
        Assert.Contains("Hurmatli Dilnoza", sms[0].Body);
        Assert.Equal("Bearer eskiz-jwt", sms[0].Headers["authorization"]);
        Assert.Equal(2L, await f.Scalar($"select count(*) from automation_runs where org_id = '{org}' and status = 'ok'"));
    }

    [Fact]
    public async Task User_links_telegram_and_receives_notifications()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        Assert.False((await J(await o.Get("/api/v1/me/telegram"))).GetProperty("botEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post("/api/v1/me/telegram/link")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/telegram_bot", new { enabled = true, secrets = new { botToken = "555:TEST" } })).StatusCode);
        var con = await J(await o.Post("/api/v1/integrations/telegram_bot/connect"));
        var setHook = f.AiHttp.All.Last(x => x.Url.Contains("bot555:TEST/setWebhook"));
        using var hookDoc = JsonDocument.Parse(setHook.Body);
        var path = new Uri(hookDoc.RootElement.GetProperty("url").GetString()!).AbsolutePath;
        var secret = hookDoc.RootElement.GetProperty("secret_token").GetString()!;
        _ = con;

        var (seller, sellerId) = await Seller(o, "Bildirishnoma oluvchi");
        var link = await J(await seller.Post("/api/v1/me/telegram/link"));
        var url = link.GetProperty("url").GetString()!;
        Assert.StartsWith("https://t.me/test_crm_bot?start=link_", url);
        var code = url[(url.IndexOf("start=", StringComparison.Ordinal) + 6)..];

        async Task Send(string text)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, path)
            { Content = System.Net.Http.Json.JsonContent.Create(new { update_id = 1, message = new { message_id = 1, chat = new { id = 880011, type = "private" }, from = new { id = 880011, first_name = "Sotuvchi", username = "sot" }, text } }) };
            req.Headers.Add("X-Telegram-Bot-Api-Secret-Token", secret);
            Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().SendAsync(req)).StatusCode);
        }
        await Send("/start link_" + new string('x', 20)); // noto'g'ri kod
        Assert.False((await J(await seller.Get("/api/v1/me/telegram"))).GetProperty("linked").GetBoolean());
        await Send("/start " + code);
        var st = await J(await seller.Get("/api/v1/me/telegram"));
        Assert.True(st.GetProperty("linked").GetBoolean());
        Assert.Equal("sot", st.GetProperty("username").GetString());
        Assert.Equal(0L, await f.Scalar($"select count(*) from leads where org_id = '{org}' and external_ref = 'tg:880011'")); // bog'lash lid yaratmaydi
        // Kod bir martalik
        await Send("/start " + code);

        // Vazifa tayinlash → Telegram
        await J(await o.Post("/api/v1/tasks", new { title = "Shartnomani tekshiring", assigneeUserId = sellerId, priority = "HIGH" }));
        var before = f.AiHttp.All.Count(x => x.Url.Contains("bot555:TEST/sendMessage"));
        Assert.Equal(1, await f.Services.GetRequiredService<TelegramNotifier>().RunOnce());
        var msg = f.AiHttp.All.Where(x => x.Url.Contains("bot555:TEST/sendMessage")).Skip(before).Single();
        Assert.Contains("880011", msg.Body);
        Assert.Contains("Shartnomani tekshiring", msg.Body);
        Assert.Equal(0, await f.Services.GetRequiredService<TelegramNotifier>().RunOnce()); // qayta yuborilmaydi

        Assert.Equal(HttpStatusCode.NoContent, (await seller.Delete("/api/v1/me/telegram")).StatusCode);
        Assert.False((await J(await seller.Get("/api/v1/me/telegram"))).GetProperty("linked").GetBoolean());
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>IP telefoniya: ATS webhooki → jurnal, raqam bo'yicha moslash, avto-lid, javobsiz → vazifa, tarix, popup, statistika.</summary>
public class TelephonyTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }
    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();

    async Task<(ApiClient O, Guid Org, Guid Me, string Path)> Setup(object? config = null, object? secrets = null)
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/pbx", new { enabled = true, config = config ?? new { }, secrets = secrets ?? new { } })).StatusCode);
        var url = (await J(await o.Post("/api/v1/integrations/pbx/connect"))).GetProperty("webhookUrl").GetString()!;
        Assert.Contains("/api/v1/public/pbx/", url);
        var me = (await J(await o.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put($"/api/v1/telephony/extensions/{me}", new { ext = "101" })).StatusCode);
        return (o, org, me, new Uri(url).AbsolutePath);
    }

    Task<HttpResponseMessage> Hook(string path, object body, string? token = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (token is not null) req.Headers.Add("X-Crm-Token", token);
        return f.CreateClient().SendAsync(req);
    }

    static async Task<JsonElement> Calls(ApiClient o, string q = "") => await J(await o.Get("/api/v1/calls" + (q.Length > 0 ? "?" + q : "")));

    [Fact]
    public async Task Inbound_call_matches_customer_logs_history_and_shows_popup()
    {
        var (o, _, me, path) = await Setup();
        var cust = await Id(await o.Post("/api/v1/customers", new { name = "Doimiy mijoz", email = IdentityTests.Email(), phone = "+998 (90) 123-45-67" }));

        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ringing", callId = "c-1", direction = "in", from = "998901234567", to = "712000000", ext = "101" })).StatusCode);
        var active = await J(await o.Get("/api/v1/calls/active"));
        Assert.Equal(1, active.GetArrayLength());
        Assert.Equal(cust, active[0].GetProperty("customerId").GetGuid());
        Assert.Equal("Doimiy mijoz", active[0].GetProperty("customerName").GetString());

        // takroriy hodisa — yangi yozuv emas
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "call.ringing", callId = "c-1", direction = "inbound", from = "998901234567", ext = "101" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "answered", callId = "c-1", direction = "in", ext = "101" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "hangup", callId = "c-1", direction = "in", duration = 95, talk = 80, recordingUrl = "https://pbx.example.uz/rec/c-1.mp3" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ended", callId = "c-1", direction = "in", duration = 95, talk = 80 })).StatusCode); // qayta "tugadi"

        Assert.Equal(0, (await J(await o.Get("/api/v1/calls/active"))).GetArrayLength());
        var calls = await Calls(o);
        Assert.Equal(1, calls.GetArrayLength());
        var c = calls[0];
        Assert.Equal("completed", c.GetProperty("status").GetString());
        Assert.Equal(80, c.GetProperty("talkSec").GetInt32());
        Assert.Equal(me, c.GetProperty("userId").GetGuid());
        Assert.Equal("https://pbx.example.uz/rec/c-1.mp3", c.GetProperty("recordingUrl").GetString());
        Assert.Equal(JsonValueKind.Null, c.GetProperty("taskId").ValueKind);

        var tl = await J(await o.Get($"/api/v1/timeline/customers/{cust}"));
        var acts = tl.EnumerateArray().Where(x => x.GetProperty("type").GetString() == "activity").ToList();
        Assert.Single(acts); // bir marta
        Assert.Equal("Kiruvchi qo'ng'iroq", acts[0].GetProperty("title").GetString());
        Assert.Contains("1:20", acts[0].GetProperty("body").GetString());
    }

    [Fact]
    public async Task ThreeCx_template_lookup_and_call_journal()
    {
        var (o, _, _, path) = await Setup(secrets: new { webhookToken = "tok-3cx-secret" });
        var cust = await Id(await o.Post("/api/v1/customers", new { name = "3CX mijoz", email = IdentityTests.Email(), phone = "+998 90 555 44 33", company = "Sinov MChJ" }));

        // Shablon: korxonaning maxfiy manzili va tokeni bilan, ikkala ssenariy
        var tpl = await o.Get("/api/v1/integrations/pbx/3cx-template");
        Assert.Equal(HttpStatusCode.OK, tpl.StatusCode);
        var xml = System.Xml.Linq.XDocument.Parse(await tpl.Content.ReadAsStringAsync());
        var scen = xml.Root!.Element("Scenarios")!.Elements("Scenario").ToList();
        var lookupUrl = scen.Single(x => (string?)x.Attribute("Id") == "").Element("Request")!.Attribute("Url")!.Value;
        Assert.Contains($"{path}/3cx/lookup?token=tok-3cx-secret&number=", lookupUrl);
        Assert.Contains(scen.Single(x => (string?)x.Attribute("Id") == "ReportCall").Descendants("Value"), v => v.Value == "[CallType]");
        Assert.Contains(xml.Descendants("Output"), x => (string?)x.Attribute("Type") == "ContactUrl");
        // Token o'rnatilgan: webhook manzili bilan birga ko'rsatiladi (oddiy webhook ham uni talab qiladi)
        Assert.Equal("tok-3cx-secret", (await J(await o.Post("/api/v1/integrations/pbx/connect"))).GetProperty("token").GetString());

        var http = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"{path}/3cx/lookup?number=%2B998905554433")).StatusCode);
        var found = await J(await http.GetAsync($"{path}/3cx/lookup?token=tok-3cx-secret&number=%2B998905554433"));
        var ct = Assert.Single(found.GetProperty("contacts").EnumerateArray());
        Assert.Equal(cust, ct.GetProperty("id").GetGuid());
        Assert.Equal("+998905554433", ct.GetProperty("phone").GetString()); // 3CX qidirilgan raqamni kutadi
        Assert.EndsWith($"/customers/{cust}", ct.GetProperty("url").GetString());
        Assert.Equal("Sinov MChJ", ct.GetProperty("company").GetString());
        Assert.Equal(0, (await J(await http.GetAsync($"{path}/3cx/lookup?token=tok-3cx-secret&number=777"))).GetProperty("contacts").GetArrayLength());

        // Jurnal: javob berilgan kiruvchi (qayta yuborilsa takrorlanmaydi) va javobsiz
        var end = DateTimeOffset.UtcNow.AddMinutes(-1);
        object Report(string type, string number, DateTimeOffset start, int talk) => new
        {
            callType = type,
            number,
            callDirection = "Inbound",
            agent = "101",
            duration = TimeSpan.FromSeconds(talk).ToString(@"hh\:mm\:ss"),
            startUtcMs = start.ToUnixTimeMilliseconds().ToString(),
            establishedUtcMs = talk > 0 ? start.AddSeconds(10).ToUnixTimeMilliseconds().ToString() : "",
            endUtcMs = start.AddSeconds(10 + talk).ToUnixTimeMilliseconds().ToString(),
            summary = talk > 0 ? "Mijoz narx so'radi" : "",
            recordingUrl = "",
        };
        var start = end.AddSeconds(-80);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"{path}/3cx/journal?token=tok-3cx-secret", Report("Inbound", "+998905554433", start, 70))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"{path}/3cx/journal?token=tok-3cx-secret", Report("Missed", "+998935550011", start.AddSeconds(5), 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync($"{path}/3cx/journal?token=tok-3cx-secret", new { callType = "Boshqa", number = "1" })).StatusCode);

        var calls = (await Calls(o)).EnumerateArray().ToList();
        Assert.Equal(2, calls.Count);
        var done = calls.Single(x => x.GetProperty("customerId").ValueKind == JsonValueKind.String);
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.Equal(70, done.GetProperty("talkSec").GetInt32());
        Assert.Equal(80, done.GetProperty("durationSec").GetInt32());
        var missed = calls.Single(x => x.GetProperty("status").GetString() == "missed");
        Assert.True(missed.GetProperty("leadCreated").GetBoolean());
        Assert.Equal(JsonValueKind.String, missed.GetProperty("taskId").ValueKind);
        Assert.Contains("Mijoz narx so'radi", (string)(await f.Scalar($"select body from activities where entity_id = '{cust}' and kind = 'call'"))!);
    }

    [Fact]
    public async Task Operator_gets_realtime_signal_for_call_changes()
    {
        var (o, _, _, path) = await Setup();
        var wsc = f.Server.CreateWebSocketClient();
        wsc.ConfigureRequest = r => { r.Headers["Origin"] = ApiClient.Origin; r.Headers["Cookie"] = o.Jar.GetCookieHeader(new Uri("https://localhost/")); };
        using var ws = await wsc.ConnectAsync(new Uri("wss://localhost/api/v1/chat/ws"), CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ringing", callId = "rt-1", direction = "in", from = "998901112233", ext = "101" })).StatusCode);
        var ev = await NextOfType(ws, "call.changed");
        Assert.NotNull(ev);
        Assert.Equal("ringing", ev!.Value.GetProperty("data").GetProperty("status").GetString());
        var id = ev.Value.GetProperty("data").GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ended", callId = "rt-1", direction = "in", talk = 5 })).StatusCode);
        var end = await NextOfType(ws, "call.changed");
        Assert.Equal(id, end!.Value.GetProperty("data").GetProperty("id").GetGuid());
        // Signal faqat identifikator — ma'lumot ruxsat tekshiriladigan API dan olinadi
        Assert.False(end.Value.GetProperty("data").TryGetProperty("clientNumber", out _));
    }

    static async Task<JsonElement?> NextOfType(System.Net.WebSockets.WebSocket ws, string type, int ms = 5000)
    {
        using var cts = new CancellationTokenSource(ms);
        var buf = new byte[8192];
        try
        {
            while (true)
            {
                var r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) return null;
                var e = JsonSerializer.Deserialize<JsonElement>(System.Text.Encoding.UTF8.GetString(buf, 0, r.Count));
                if (e.GetProperty("type").GetString() == type) return e;
            }
        }
        catch (OperationCanceledException) { return null; }
    }

    [Fact]
    public async Task Unknown_number_becomes_lead_and_missed_call_becomes_callback_task()
    {
        var (o, _, me, path) = await Setup();
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ringing", callId = "m-1", direction = "in", from = "+998 93 777 88 99", ext = "101" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "missed", callId = "m-1", direction = "in" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "missed", callId = "m-1", direction = "in" })).StatusCode); // takror — bitta vazifa

        var leads = (await J(await o.Get("/api/v1/leads?source=phone"))).GetProperty("items");
        Assert.Equal(1, leads.GetArrayLength());
        Assert.Equal("+998 93 777 88 99", leads[0].GetProperty("phone").GetString());

        var call = (await Calls(o))[0];
        Assert.Equal("missed", call.GetProperty("status").GetString());
        Assert.True(call.GetProperty("leadCreated").GetBoolean());
        var task = await J(await o.Get($"/api/v1/tasks/{call.GetProperty("taskId").GetGuid()}"));
        Assert.StartsWith("Qayta qo'ng'iroq qiling: +998 93 777 88 99", task.GetProperty("title").GetString());
        Assert.Equal("HIGH", task.GetProperty("priority").GetString());
        Assert.Equal(me, task.GetProperty("assigneeUserId").GetGuid());
        Assert.Equal(1, (await J(await o.Get("/api/v1/tasks?limit=100"))).GetProperty("items").EnumerateArray().Count(t => t.GetProperty("title").GetString()!.StartsWith("Qayta qo'ng'iroq")));

        // Shu raqamdan ikkinchi qo'ng'iroq — o'sha lidga bog'lanadi (yangi lid yo'q)
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ringing", callId = "m-2", direction = "in", from = "0937778899", ext = "101" })).StatusCode);
        Assert.Equal(1, (await J(await o.Get("/api/v1/leads?source=phone"))).GetProperty("items").GetArrayLength());
        Assert.Equal(leads[0].GetProperty("id").GetGuid(), (await J(await o.Get("/api/v1/calls/active")))[0].GetProperty("leadId").GetGuid());

        // Chiquvchi qo'ng'iroq notanish raqamga — lid yaratilmaydi; javobsiz chiquvchi — "failed", vazifa yo'q
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ringing", callId = "o-1", direction = "out", from = "101", to = "+998 99 000 00 01", ext = "101" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ended", callId = "o-1", direction = "out", duration = 20 })).StatusCode);
        var o1 = (await Calls(o, "direction=out"))[0];
        Assert.Equal("failed", o1.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, o1.GetProperty("taskId").ValueKind);
        Assert.Equal(1, (await J(await o.Get("/api/v1/leads?source=phone"))).GetProperty("items").GetArrayLength());

        // Statistika: operator bo'yicha; javobsiz va qayta qo'ng'iroq qilinmagan
        var st = await J(await o.Get("/api/v1/calls/stats"));
        Assert.Equal(3, st.GetProperty("totals").GetProperty("total").GetInt32());
        Assert.Equal(1, st.GetProperty("totals").GetProperty("missed").GetInt32());
        Assert.Equal(1, st.GetProperty("totals").GetProperty("leadsCreated").GetInt32());
        Assert.Equal(1, st.GetProperty("unreturned").GetInt32());
        var op = st.GetProperty("operators").EnumerateArray().Single(x => x.GetProperty("userId").GetGuid() == me);
        Assert.Equal("101", op.GetProperty("ext").GetString());
        Assert.Equal(1, op.GetProperty("outbound").GetInt32());

        // Shu raqamga qayta qo'ng'iroq qilingach — "qaytarilmagan" 0
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, new { @event = "ringing", callId = "o-2", direction = "out", from = "101", to = "+998937778899", ext = "101" })).StatusCode);
        Assert.Equal(0, (await J(await o.Get("/api/v1/calls/stats"))).GetProperty("unreturned").GetInt32());
    }

    [Fact]
    public async Task Webhook_protection_settings_and_plan()
    {
        var (o, org, me, path) = await Setup(new { autoLead = "false", missedTask = "false" }, new { webhookToken = "pbx-secret-123" });
        var ev = new { @event = "missed", callId = "x-1", direction = "in", from = "+998901110000", ext = "101" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await Hook(path, ev)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Hook(path, ev, "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hook(path, ev, "pbx-secret-123")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().PostAsJsonAsync(path + "?token=pbx-secret-123", new { @event = "ringing", callId = "x-2", direction = "in", from = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Hook(path, new { @event = "nonsense", callId = "x", direction = "in" }, "pbx-secret-123")).StatusCode);
        // Sozlama: avto-lid va vazifa o'chirilgan
        Assert.Equal(0, (await J(await o.Get("/api/v1/leads?source=phone"))).GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, (await Calls(o, "status=missed"))[0].GetProperty("taskId").ValueKind);

        // Ichki raqam boshqa xodimda band; noto'g'ri format
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put($"/api/v1/telephony/extensions/{me}", new { ext = "10 1" })).StatusCode);
        var ex = await J(await o.Get("/api/v1/telephony/extensions"));
        Assert.Equal("101", ex.EnumerateArray().Single(x => x.GetProperty("userId").GetGuid() == me).GetProperty("ext").GetString());

        // Holat: popup/click-to-call uchun
        var s = await J(await o.Get("/api/v1/telephony/status"));
        Assert.True(s.GetProperty("enabled").GetBoolean());
        Assert.Equal("101", s.GetProperty("ext").GetString());
        Assert.False(s.GetProperty("clickToCall").GetBoolean());
        var orig = await o.Post("/api/v1/calls/originate", new { number = "+998901234567" });
        Assert.Equal(HttpStatusCode.Conflict, orig.StatusCode);
        Assert.Equal("no_originate", (await ApiClient.Json(orig)).GetProperty("code").GetString());

        // Ulanish o'chirilsa — 404; tarif tugasa — 402
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/pbx", new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Hook(path, ev, "pbx-secret-123")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/integrations/pbx", new { enabled = true })).StatusCode);
        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await Hook(path, ev, "pbx-secret-123")).StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await o.Get("/api/v1/calls/stats")).StatusCode);
        Assert.False((await J(await o.Get("/api/v1/telephony/status"))).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Click_to_call_sends_command_to_pbx()
    {
        var (o, _, _, _) = await Setup(new { originateUrl = "https://pbx.example.uz/originate" }, new { originateToken = "orig-tok" });
        Assert.True((await J(await o.Get("/api/v1/telephony/status"))).GetProperty("clickToCall").GetBoolean());
        var before = f.Hooks.All.Count;
        var r = await o.Post("/api/v1/calls/originate", new { number = "+998 90 555 44 33" });
        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        var sent = f.Hooks.All.Skip(before).Single();
        Assert.Equal("https://pbx.example.uz/originate", sent.Url);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("101", body.RootElement.GetProperty("ext").GetString());
        Assert.Equal("+998 90 555 44 33", body.RootElement.GetProperty("number").GetString());
        Assert.Equal("orig-tok", sent.Headers["X-Crm-Token"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/calls/originate", new { number = "abc" })).StatusCode);
    }

    [Fact]
    public async Task Seller_sees_only_own_calls()
    {
        var (o, _, _, path) = await Setup();
        var sellerEmail = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email = sellerEmail, roleId = SystemRoles.Sales })).StatusCode);
        var seller = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await seller.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(sellerEmail), name = "Sotuvchi", password = IdentityTests.Pw })).StatusCode);
        var sellerId = (await J(await seller.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put($"/api/v1/telephony/extensions/{sellerId}", new { ext = "102" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Put($"/api/v1/telephony/extensions/{sellerId}", new { ext = "101" })).StatusCode);

        await Hook(path, new { @event = "ringing", callId = "s-1", direction = "in", from = "+998900000001", ext = "101" });
        await Hook(path, new { @event = "ringing", callId = "s-2", direction = "in", from = "+998900000002", ext = "102" });
        Assert.Equal(2, (await Calls(o)).GetArrayLength());
        var mine = await Calls(seller);
        Assert.Equal(1, mine.GetArrayLength());
        Assert.Equal("102", mine[0].GetProperty("ext").GetString());
        Assert.Equal(1, (await J(await seller.Get("/api/v1/calls/active"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.Get("/api/v1/telephony/extensions")).StatusCode);
    }
}

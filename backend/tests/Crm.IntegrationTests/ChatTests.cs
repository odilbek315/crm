using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class ChatTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static string Email() => IdentityTests.Email();
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    async Task<(ApiClient C, Guid Id)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Chatchi", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    async Task<Guid> Direct(ApiClient from, Guid to)
    {
        var r = await from.Post("/api/v1/chat/conversations", new { kind = "direct", userId = to });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }

    async Task<WebSocket> Connect(ApiClient c, string? origin = ApiClient.Origin, bool cookies = true)
    {
        var wsc = f.Server.CreateWebSocketClient();
        wsc.ConfigureRequest = r =>
        {
            if (origin is not null) r.Headers["Origin"] = origin;
            if (cookies) r.Headers["Cookie"] = c.Jar.GetCookieHeader(new Uri("https://localhost/"));
        };
        return await wsc.ConnectAsync(new Uri("wss://localhost/api/v1/chat/ws"), CancellationToken.None);
    }

    static async Task<JsonElement?> Next(WebSocket ws, int ms = 3000)
    {
        using var cts = new CancellationTokenSource(ms);
        var buf = new byte[8192];
        try
        {
            var r = await ws.ReceiveAsync(buf, cts.Token);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            return JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(buf, 0, r.Count));
        }
        catch (OperationCanceledException) { return null; }
    }

    static async Task<JsonElement?> NextOfType(WebSocket ws, string type, int ms = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            var m = await Next(ws, (int)(end - DateTime.UtcNow).TotalMilliseconds);
            if (m is null) return null;
            if (m.Value.GetProperty("type").GetString() == type) return m;
        }
        return null;
    }

    static Task Send(WebSocket ws, string json) => ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    // ---------- suhbatlar ----------
    [Fact]
    public async Task Direct_conversation_is_idempotent_and_bound_to_the_org()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var c1 = await Direct(a, bId);
        Assert.Equal(c1, await Direct(a, bId));
        Assert.Equal(c1, await Direct(b, aId)); // tomon almashsa ham bir xil suhbat

        var (outsider, outsiderId, _) = (await IdentityTests.Onboard(f, org: "Begona"));
        var other = await UserId(outsider);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/api/v1/chat/conversations", new { kind = "direct", userId = other })).StatusCode); // boshqa korxona a'zosi bilan suhbat yo'q
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/api/v1/chat/conversations", new { kind = "direct", userId = aId })).StatusCode);       // o'zi bilan
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/api/v1/chat/conversations", new { kind = "direct", userId = Guid.NewGuid() })).StatusCode);
        _ = outsiderId;
    }

    // ---------- xabar almashish ----------
    [Fact]
    public async Task Message_flows_over_rest_and_arrives_on_websocket_in_order()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        using var wsB = await Connect(b);
        using var wsA2 = await Connect(a); // yuboruvchining boshqa qurilmasi ham oladi

        for (var i = 1; i <= 3; i++) Assert.Equal(HttpStatusCode.Created, (await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = $"Salom {i}" })).StatusCode);
        for (var i = 1; i <= 3; i++)
        {
            var m = await NextOfType(wsB, "message.new");
            Assert.NotNull(m);
            Assert.Equal($"Salom {i}", m!.Value.GetProperty("data").GetProperty("body").GetString());
            Assert.Equal(aId, m.Value.GetProperty("data").GetProperty("senderId").GetGuid());
        }
        Assert.NotNull(await NextOfType(wsA2, "message.new"));

        var history = await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages"));
        Assert.Equal(new[] { "Salom 1", "Salom 2", "Salom 3" }, history.EnumerateArray().Select(x => x.GetProperty("body").GetString()).ToArray());
    }

    [Fact]
    public async Task Typing_and_ping_work_over_websocket()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        using var wsA = await Connect(a); using var wsB = await Connect(b);
        await Send(wsA, "{\"type\":\"ping\"}");
        Assert.Equal("pong", (await NextOfType(wsA, "pong"))!.Value.GetProperty("type").GetString());
        await Send(wsA, $"{{\"type\":\"typing\",\"conversationId\":\"{conv}\"}}");
        Assert.NotNull(await NextOfType(wsB, "typing"));
    }

    // ---------- maxfiylik ----------
    [Fact]
    public async Task Non_members_including_owner_and_admin_cannot_read_or_write_private_conversations()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (admin, _) = await AddMember(owner, SystemRoles.Admin);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "faqat ikkimizga" });

        foreach (var outsider in new[] { owner, admin })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/v1/chat/conversations/{conv}/messages")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "kirish" })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.Post($"/api/v1/chat/conversations/{conv}/read", new { messageId = 1 })).StatusCode);
            Assert.DoesNotContain("faqat ikkimizga", await (await outsider.Get("/api/v1/chat/conversations")).Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Other_orgs_cannot_reach_conversations()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        var (stranger, _, _) = await IdentityTests.Onboard(f, org: "Chet");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/chat/conversations/{conv}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "x" })).StatusCode);
        Assert.Equal(0, (await J(await stranger.Get("/api/v1/chat/conversations"))).GetArrayLength());
    }

    [Fact]
    public async Task Messages_are_encrypted_at_rest()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        var marker = "maxfiy-" + Guid.NewGuid().ToString("N");
        await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = marker });
        Assert.Equal(1L, await f.Scalar($"select count(*) from chat_messages where conversation_id = '{conv}'"));
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_messages where position(convert_to('{marker}','UTF8') in body_enc) > 0"));
        Assert.Equal(marker, (await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages")))[0].GetProperty("body").GetString());
    }

    // ---------- WebSocket himoyasi ----------
    [Fact]
    public async Task Websocket_handshake_rules()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var noChat = await Id(await owner.Post("/api/v1/roles", new { name = "Chatsiz", permissions = new Dictionary<string, string> { ["members.read"] = "org" } }));
        var (nochat, _) = await AddMember(owner, noChat);

        async Task<string> Fails(Func<Task<WebSocket>> connect)
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(connect);
            return ex.Message;
        }
        Assert.Contains("403", await Fails(() => Connect(a, origin: "https://evil.test")));      // begona Origin (CSWSH)
        Assert.Contains("403", await Fails(() => Connect(a, origin: null)));                      // Origin'siz
        Assert.Contains("401", await Fails(() => Connect(a, cookies: false)));                    // autentifikatsiyasiz
        Assert.Contains("403", await Fails(() => Connect(nochat)));                               // chat.use yo'q
        using var ok = await Connect(a);
        Assert.Equal(WebSocketState.Open, ok.State);
    }

    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();

    [Fact]
    public async Task Websocket_closes_when_session_is_revoked_and_limits_connections()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var sockets = new List<WebSocket>();
        for (var i = 0; i < 5; i++) sockets.Add(await Connect(a));
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Connect(a));
        Assert.Contains("429", ex.Message);

        Assert.Equal(HttpStatusCode.NoContent, (await a.Post("/api/v1/auth/logout-all")).StatusCode);
        var closed = await Next(sockets[0], 6000); // sessiya bekor: ~1 s ichida server uzadi
        Assert.Null(closed);
        Assert.True(sockets[0].State is WebSocketState.CloseReceived or WebSocketState.Closed or WebSocketState.Aborted, sockets[0].State.ToString());
        sockets.ForEach(s => s.Dispose());
    }

    [Fact]
    public async Task Oversized_websocket_frame_is_rejected()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        using var ws = await Connect(a);
        await ws.SendAsync(new byte[10_000], WebSocketMessageType.Text, true, CancellationToken.None);
        using var cts = new CancellationTokenSource(4000);
        var r = await ws.ReceiveAsync(new byte[1024], cts.Token);
        Assert.Equal(WebSocketMessageType.Close, r.MessageType);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, r.CloseStatus);
    }

    // ---------- xabar qoidalari ----------
    [Fact]
    public async Task Older_messages_are_paged_with_before_cursor()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        for (var i = 1; i <= 7; i++) Assert.Equal(HttpStatusCode.Created, (await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = $"m{i}" })).StatusCode);

        static string[] Bodies(JsonElement e) => e.EnumerateArray().Select(x => x.GetProperty("body").GetString()!).ToArray();
        var latest = await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages?limit=3"));
        Assert.Equal(new[] { "m5", "m6", "m7" }, Bodies(latest)); // eng yangilari, vaqt tartibida
        var oldest = latest[0].GetProperty("id").GetInt64();
        var older = await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages?limit=3&before={oldest}"));
        Assert.Equal(new[] { "m2", "m3", "m4" }, Bodies(older));
        var rest = await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages?limit=3&before={older[0].GetProperty("id").GetInt64()}"));
        Assert.Equal(new[] { "m1" }, Bodies(rest)); // limitdan kam: boshqa eski xabar yo'q
    }

    [Fact]
    public async Task Message_validation_edit_delete_and_rate_limit()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = new string('x', 4001) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "a\0b" })).StatusCode);

        var id = (await J(await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "<img src=x onerror=alert(1)>" }))).GetProperty("id").GetInt64();
        var got = (await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages")))[0].GetProperty("body").GetString();
        Assert.Equal("<img src=x onerror=alert(1)>", got); // saqlanadi, interfeys matn sifatida ko'rsatadi

        Assert.Equal(HttpStatusCode.NotFound, (await b.Patch($"/api/v1/chat/messages/{id}", new { body = "buzish" })).StatusCode);   // begonaning xabari
        Assert.Equal(HttpStatusCode.NotFound, (await b.Delete($"/api/v1/chat/messages/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Patch($"/api/v1/chat/messages/{id}", new { body = "tahrirlandi" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/messages/{id}")).StatusCode);
        var after = (await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages")))[0];
        Assert.True(after.GetProperty("deleted").GetBoolean());
        Assert.Equal("", after.GetProperty("body").GetString());

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 35; i++) codes.Add((await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = $"t{i}" })).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }

    [Fact]
    public async Task Unread_counts_and_read_receipts()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        long last = 0;
        for (var i = 0; i < 3; i++) last = (await J(await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = $"m{i}" }))).GetProperty("id").GetInt64();
        var list = (await J(await b.Get("/api/v1/chat/conversations"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == conv);
        Assert.Equal(3, list.GetProperty("unread").GetInt32());
        Assert.Equal("m2", list.GetProperty("last").GetProperty("body").GetString());
        Assert.Equal(0, (await J(await a.Get("/api/v1/chat/conversations"))).EnumerateArray().Single().GetProperty("unread").GetInt32()); // o'z xabari o'qilmagan hisoblanmaydi

        using var wsA = await Connect(a);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Post($"/api/v1/chat/conversations/{conv}/read", new { messageId = last })).StatusCode);
        Assert.NotNull(await NextOfType(wsA, "read"));
        Assert.Equal(0, (await J(await b.Get("/api/v1/chat/conversations"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == conv).GetProperty("unread").GetInt32());
        _ = aId;
    }

    // ---------- guruhlar ----------
    [Fact]
    public async Task Group_admin_rules_and_removed_member_loses_access_immediately()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var (c, cId) = await AddMember(owner, SystemRoles.Sales);

        var created = await a.Post("/api/v1/chat/conversations", new { kind = "group", title = "Sotuv jamoasi", memberIds = new[] { bId } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var g = (await J(created)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"/api/v1/chat/conversations/{g}/members", new { userId = cId })).StatusCode); // admin emas
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"/api/v1/chat/conversations/{g}/members", new { userId = cId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Post($"/api/v1/chat/conversations/{g}/members", new { userId = Guid.NewGuid() })).StatusCode);

        using var wsC = await Connect(c);
        await a.Post($"/api/v1/chat/conversations/{g}/messages", new { body = "hammaga salom" });
        Assert.Equal("hammaga salom", (await NextOfType(wsC, "message.new"))!.Value.GetProperty("data").GetProperty("body").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await b.Delete($"/api/v1/chat/conversations/{g}/members/{cId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/conversations/{g}/members/{cId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"/api/v1/chat/conversations/{g}/messages")).StatusCode); // darhol
        await a.Post($"/api/v1/chat/conversations/{g}/messages", new { body = "C ko'rmasligi kerak" });
        Assert.Null(await NextOfType(wsC, "message.new", 1500)); // WS orqali ham kelmaydi

        Assert.Equal(HttpStatusCode.NoContent, (await b.Delete($"/api/v1/chat/conversations/{g}/members/{bId}")).StatusCode); // o'zi chiqadi
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/conversations/{g}/messages")).StatusCode);
        _ = aId;
    }

    [Fact]
    public async Task Member_removed_from_org_loses_chat_access()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var conv = await Direct(a, bId);
        var mine = (await J(await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "eski xabar" }))).GetProperty("id").GetInt64();
        var mine2 = (await J(await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "o'chiriladi" }))).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/members/{bId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Get("/api/v1/chat/conversations")).StatusCode);

        // Sobiq suhbat — faqat tarix (UAT AB kuzatuvi): yozish, tahrir, reaksiya, fayl, so'rovnoma rad etiladi; o'z xabarini o'chirish mumkin
        await AssertFormer(a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "yangi" }));
        await AssertFormer(a.Patch($"/api/v1/chat/messages/{mine}", new { body = "tahrir" }));
        await AssertFormer(a.Post($"/api/v1/chat/messages/{mine}/reactions", new { emoji = "👍", active = true }));
        await AssertFormer(ChatAttachmentTests.UploadTo(a, conv, "x.txt", "salom"u8.ToArray()));
        await AssertFormer(a.Post($"/api/v1/chat/messages/{mine}/pin", new { pinned = true }));
        await AssertFormer(a.Post($"/api/v1/chat/conversations/{conv}/polls", new { question = "Q?", options = new[] { "a", "b" }, kind = "poll", anonymous = false }));
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/messages/{mine2}")).StatusCode);
        var hist = (await J(await a.Get($"/api/v1/chat/conversations/{conv}/messages"))).EnumerateArray().ToList();
        Assert.Equal("eski xabar", hist.Single(x => x.GetProperty("id").GetInt64() == mine).GetProperty("body").GetString()); // tahrir o'tmadi
        Assert.True(hist.Single(x => x.GetProperty("id").GetInt64() == mine2).GetProperty("deleted").GetBoolean());
        // a yuborgan xabar chiqarib tashlangan a'zoga yetmaydi (hali suhbat a'zosi bo'lsa ham u korxona ichida ruxsatsiz)
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Get($"/api/v1/chat/conversations/{conv}/messages")).StatusCode);

        // Qayta taklif qilinsa ham eski shaxsiy suhbatlarga qaytmaydi
        var bEmail = (await J(await b.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("email").GetString()!;
        await owner.Post("/api/v1/orgs/current/invites", new { email = bEmail, roleId = SystemRoles.Sales });
        Assert.Equal(HttpStatusCode.OK, (await b.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(bEmail) })).StatusCode);
        var sw = await b.Post("/api/v1/auth/switch-org", new { orgId = (await J(await b.Get("/api/v1/auth/me"))).GetProperty("organizations").EnumerateArray().First(o => o.GetProperty("role").GetString() == "sales").GetProperty("id").GetGuid() });
        Assert.True(sw.IsSuccessStatusCode, await sw.Content.ReadAsStringAsync());
        var lst = await b.Get("/api/v1/chat/conversations");
        Assert.True(lst.IsSuccessStatusCode, await lst.Content.ReadAsStringAsync());
        Assert.Equal(0, (await J(lst)).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/conversations/{conv}/messages")).StatusCode);

        // UAT R1: qaytgan a'zo shu hamkasbga yozmoqchi bo'lsa — eski id emas, yangi ishlaydigan suhbat ochiladi
        var fresh = await Direct(b, aId);
        Assert.NotEqual(conv, fresh);
        Assert.Equal(HttpStatusCode.OK, (await b.Get($"/api/v1/chat/conversations/{fresh}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await b.Post($"/api/v1/chat/conversations/{fresh}/messages", new { body = "qaytdim" })).StatusCode);
        Assert.Equal(fresh, await Direct(a, bId)); // ikkinchi tomondan ham o'sha yangi suhbat (takrorlanmaydi)
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/conversations/{conv}/messages")).StatusCode); // eski tarix hamon yopiq

        // a tomonda eski suhbat tarix sifatida qoladi (faqat a o'zi a'zo), yangisida ikkalasi
        var aList = (await J(await a.Get("/api/v1/chat/conversations"))).EnumerateArray().ToList();
        var old = aList.Single(x => x.GetProperty("id").GetGuid() == conv);
        Assert.Equal(1, old.GetProperty("members").GetArrayLength());
        // Arxiv suhbat kim bilan ekani ko'rinadi (bir nechta sobiq hamkasb bo'lsa adashmaslik uchun)
        var bName = (await J(await b.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("name").GetString();
        Assert.Equal(bName, old.GetProperty("formerPeer").GetString());
        var cur = aList.Single(x => x.GetProperty("id").GetGuid() == fresh);
        Assert.Equal(2, cur.GetProperty("members").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, cur.GetProperty("formerPeer").ValueKind);
    }

    static async Task AssertFormer(Task<HttpResponseMessage> call)
    {
        var r = await call;
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("\"former\"", await r.Content.ReadAsStringAsync());
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Crm.SharedKernel;
using Npgsql;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Guruhni boshqarish (V0040): ma'lumot, sozlamalar, a'zolar/adminlar, tarix, arxiv, o'chirish, taklif havolasi, rasm, qadash, ovozsiz, media.</summary>
public class ChatGroupTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();
    const string Api = "/api/v1/chat";

    async Task<(ApiClient C, Guid Id)> AddMember(ApiClient owner, Guid? roleId = null)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = roleId ?? SystemRoles.Sales })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Chatchi", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    static async Task<Guid> Group(ApiClient by, string title, params Guid[] members)
    {
        var r = await by.Post($"{Api}/conversations", new { kind = "group", title, memberIds = members });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }

    static async Task<JsonElement> Conv(ApiClient c, Guid id) =>
        (await J(await c.Get($"{Api}/conversations"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id);

    static async Task<bool> Sees(ApiClient c, Guid id) =>
        (await J(await c.Get($"{Api}/conversations"))).EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == id);

    static async Task<List<JsonElement>> Msgs(ApiClient c, Guid id)
    {
        var r = await c.Get($"{Api}/conversations/{id}/messages?limit=100");
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return [.. (await J(r)).EnumerateArray()];
    }

    static List<string> SystemTypes(IEnumerable<JsonElement> msgs) =>
        [.. msgs.Where(m => m.GetProperty("kind").GetString() == "system").Select(m => m.GetProperty("system").GetProperty("type").GetString()!)];

    static async Task<long> Say(ApiClient c, Guid conv, string body)
    {
        var r = await c.Post($"{Api}/conversations/{conv}/messages", new { body });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetInt64();
    }

    static string Role(JsonElement conv, Guid user) =>
        conv.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == user).GetProperty("role").GetString()!;

    async Task<WebSocket> Connect(ApiClient c)
    {
        var wsc = f.Server.CreateWebSocketClient();
        wsc.ConfigureRequest = r => { r.Headers["Origin"] = ApiClient.Origin; r.Headers["Cookie"] = c.Jar.GetCookieHeader(new Uri("https://localhost/")); };
        return await wsc.ConnectAsync(new Uri("wss://localhost/api/v1/chat/ws"), CancellationToken.None);
    }

    static async Task<JsonElement?> NextOfType(WebSocket ws, string type, int ms = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        var buf = new byte[16384];
        while (DateTime.UtcNow < end)
        {
            using var cts = new CancellationTokenSource(end - DateTime.UtcNow);
            try
            {
                var r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                var m = JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(buf, 0, r.Count));
                if (m.GetProperty("type").GetString() == type) return m;
            }
            catch (OperationCanceledException) { return null; }
        }
        return null;
    }

    static Task<HttpResponseMessage> PutPhoto(ApiClient c, Guid conv, byte[] bytes, string type = "image/png") =>
        c.SendRaw(HttpMethod.Put, $"{Api}/conversations/{conv}/photo", bytes, type);

    static Task<HttpResponseMessage> Upload(ApiClient c, Guid conv, string name, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/octet-stream");
        form.Add(file, "file", name);
        var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/conversations/{conv}/attachments") { Content = form };
        req.Headers.Add("Origin", ApiClient.Origin);
        if (c.Csrf is not null) req.Headers.Add("X-CSRF-Token", c.Csrf);
        return c.Http.SendAsync(req);
    }

    async Task<(long Msg, Guid Att)> SendFile(ApiClient c, Guid conv, string name, byte[] bytes)
    {
        var up = await Upload(c, conv, name, bytes);
        Assert.True(up.StatusCode == HttpStatusCode.Created, await up.Content.ReadAsStringAsync());
        var att = (await J(up)).GetProperty("id").GetGuid();
        var r = await c.Post($"{Api}/conversations/{conv}/messages", new { body = "", attachmentIds = new[] { att } });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return ((await J(r)).GetProperty("id").GetInt64(), att);
    }

    // ---------- ma'lumot, sozlamalar, tizim xabarlari ----------
    [Fact]
    public async Task Info_and_settings_follow_group_rules_and_leave_system_messages()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, cId) = await AddMember(owner);
        var g = await Group(a, "Sotuv", bId, cId);
        Assert.Equal(["created"], SystemTypes(await Msgs(b, g)));
        Assert.Equal(0, (await Conv(b, g)).GetProperty("unread").GetInt32()); // tizim xabari "o'qilmagan" emas

        var view = await Conv(b, g);
        Assert.Equal("member", view.GetProperty("myRole").GetString());
        Assert.False(view.GetProperty("can").GetProperty("edit").GetBoolean());
        Assert.True(view.GetProperty("settings").GetProperty("historyVisible").GetBoolean());
        Assert.Equal("admin", (await Conv(a, g)).GetProperty("myRole").GetString());

        // Standart: faqat admin tahrirlaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Patch($"{Api}/conversations/{g}", new { title = "B nomi" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Patch($"{Api}/conversations/{g}/settings", new { membersCanEdit = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Patch($"{Api}/conversations/{g}", new { title = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Patch($"{Api}/conversations/{g}", new { title = new string('x', 101) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Patch($"{Api}/conversations/{g}", new { description = new string('x', 501) })).StatusCode);

        using var wsC = await Connect(c);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}", new { title = "Sotuv bo'limi", description = "Maxfiy-tavsif-123" })).StatusCode);
        var sysMsg = (await NextOfType(wsC, "message.new"))!.Value.GetProperty("data");
        Assert.Equal("system", sysMsg.GetProperty("kind").GetString());
        Assert.Equal("", sysMsg.GetProperty("body").GetString());
        Assert.NotNull(await NextOfType(wsC, "conversation.updated"));
        view = await Conv(c, g);
        Assert.Equal("Sotuv bo'limi", view.GetProperty("title").GetString());
        Assert.Equal("Maxfiy-tavsif-123", view.GetProperty("description").GetString());
        // Tavsif bazada shifrlangan
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_conversations where id = '{g}' and position(convert_to('Maxfiy-tavsif', 'UTF8') in description_enc) > 0"));
        // Bir xil qiymat — yangi tizim xabari yo'q
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}", new { title = "Sotuv bo'limi" })).StatusCode);
        Assert.Equal(["created", "title", "description"], SystemTypes(await Msgs(a, g)));

        // Sozlama yoqilgach oddiy a'zo ham tahrirlaydi; tavsifni o'chirish — bo'sh satr
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanEdit = true })).StatusCode);
        Assert.True((await Conv(b, g)).GetProperty("can").GetProperty("edit").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await b.Patch($"{Api}/conversations/{g}", new { title = "B nomi", description = "" })).StatusCode);
        view = await Conv(a, g);
        Assert.Equal("B nomi", view.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, view.GetProperty("description").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Patch($"{Api}/conversations/{g}/settings", new { membersCanAdd = true })).StatusCode); // sozlama — faqat admin

        // Tizim xabarini tahrirlab, o'chirib, reaksiya bildirib bo'lmaydi
        var created = (await Msgs(a, g)).First().GetProperty("id").GetInt64();
        Assert.NotEqual(HttpStatusCode.OK, (await a.Patch($"{Api}/messages/{created}", new { body = "buzish" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Delete($"{Api}/messages/{created}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Post($"{Api}/messages/{created}/reactions", new { emoji = "👍", active = true })).StatusCode);

        // Shaxsiy suhbatda guruh amallari yo'q
        var d = (await J(await a.Post($"{Api}/conversations", new { kind = "direct", userId = bId }))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await a.Patch($"{Api}/conversations/{d}", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Patch($"{Api}/conversations/{d}/settings", new { membersCanEdit = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Post($"{Api}/conversations/{d}/members", new { userId = cId })).StatusCode);

        // Ilova roli nomni jadval orqali to'g'ridan-to'g'ri o'zgartira olmaydi (faqat chat_update_info)
        var orgId = (Guid)(await f.Scalar($"select org_id from chat_conversations where id = '{g}'"))!;
        await using var conn = f.AdminConnection();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var s = new NpgsqlCommand($"set local role crm_app; select set_config('app.org_id', '{orgId}', true), set_config('app.user_id', '{aId}', true)", conn, tx)) await s.ExecuteNonQueryAsync();
        await using var u = new NpgsqlCommand($"update chat_conversations set title = 'hack' where id = '{g}'", conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => u.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState);
    }

    // ---------- a'zolar va adminlar ----------
    [Fact]
    public async Task Members_roles_and_automatic_admin_transfer()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, cId) = await AddMember(owner);
        var (d, dId) = await AddMember(owner);
        var (e, eId) = await AddMember(owner);
        var g = await Group(a, "Jamoa", bId);

        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/members", new { userIds = new[] { cId, dId, bId } })).StatusCode);
        var added = (await Msgs(a, g)).Last().GetProperty("system");
        Assert.Equal("added", added.GetProperty("type").GetString());
        Assert.Equal(new[] { cId, dId }.OrderBy(x => x), added.GetProperty("users").EnumerateArray().Select(x => x.GetGuid()).OrderBy(x => x)); // b allaqachon a'zo
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"{Api}/conversations/{g}/members", new { userIds = Array.Empty<Guid>() })).StatusCode);

        // Qo'shish: standart — faqat admin; sozlama bilan oddiy a'zo ham. Chiqarish — har doim faqat admin
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"{Api}/conversations/{g}/members", new { userId = eId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanAdd = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Post($"{Api}/conversations/{g}/members", new { userId = eId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Delete($"{Api}/conversations/{g}/members/{eId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Put($"{Api}/conversations/{g}/members/{cId}/role", new { admin = true })).StatusCode);

        // Chiqarilgan a'zo darhol ko'rmaydi va xabar oladi (ro'yxatini yangilasin)
        using var wsE = await Connect(e);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g}/members/{eId}")).StatusCode);
        Assert.NotNull(await NextOfType(wsE, "conversation.updated"));
        Assert.False(await Sees(e, g));
        Assert.Equal(HttpStatusCode.NotFound, (await e.Get($"{Api}/conversations/{g}/messages")).StatusCode);

        // Adminlik: oxirgi adminni oddiy qilib bo'lmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await a.Put($"{Api}/conversations/{g}/members/{aId}/role", new { admin = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Put($"{Api}/conversations/{g}/members/{cId}/role", new { admin = true })).StatusCode);
        Assert.Equal("admin", Role(await Conv(b, g), cId));
        Assert.True((await Conv(c, g)).GetProperty("can").GetProperty("admin").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await c.Put($"{Api}/conversations/{g}/members/{aId}/role", new { admin = false })).StatusCode);
        Assert.Equal("member", Role(await Conv(b, g), aId));
        Assert.Contains("admin", SystemTypes(await Msgs(b, g)));
        Assert.Contains("unadmin", SystemTypes(await Msgs(b, g)));

        // Oxirgi admin (c) chiqsa — eng oldin qo'shilgan a'zo (a: yaratuvchi) admin bo'ladi
        Assert.Equal(HttpStatusCode.NoContent, (await c.Delete($"{Api}/conversations/{g}/members/{cId}")).StatusCode);
        var view = await Conv(b, g);
        Assert.Equal("admin", Role(view, aId));
        Assert.Equal("member", Role(view, bId));
        var left = (await Msgs(b, g)).Last().GetProperty("system");
        Assert.Equal("left", left.GetProperty("type").GetString());
        Assert.Equal(aId, left.GetProperty("users")[0].GetGuid());

        // Boshqa admin bor bo'lsa — adminlik o'tmaydi, o'sha adminda qoladi
        var g2 = await Group(a, "Ikkinchi", bId, cId, dId);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Put($"{Api}/conversations/{g2}/members/{dId}/role", new { admin = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g2}/members/{aId}")).StatusCode);
        view = await Conv(b, g2);
        Assert.Equal("admin", Role(view, dId));
        Assert.Equal("member", Role(view, bId));
        Assert.Equal("member", Role(view, cId));

        // Oxirgi admin korxonadan chiqarilsa ham adminlik o'tadi
        var g3 = await Group(d, "Uchinchi", bId, cId);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/members/{dId}")).StatusCode);
        view = await Conv(b, g3);
        Assert.Single(view.GetProperty("members").EnumerateArray(), m => m.GetProperty("role").GetString() == "admin"); // bir vaqtda qo'shilgan b yoki c

        // Oxirgi a'zo chiqsa — guruh butunlay o'chadi
        var g4 = await Group(a, "Vaqtinchalik", bId);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Delete($"{Api}/conversations/{g4}/members/{bId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g4}/members/{aId}")).StatusCode);
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_conversations where id = '{g4}'"));
        _ = (c, d, eId);
    }

    // ---------- tarix ----------
    [Fact]
    public async Task New_members_see_history_only_when_the_group_allows_it()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, cId) = await AddMember(owner);
        var (d, dId) = await AddMember(owner);
        var g = await Group(a, "Tarix", bId);
        var (fileMsg, att) = await SendFile(a, g, "hisobot.pdf", Encoding.UTF8.GetBytes("%PDF-1.4\n" + new string('a', 300)));
        var old = await Say(a, g, "eski-xabar");

        // Standart: tarix ochiq
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/members", new { userId = cId })).StatusCode);
        Assert.Contains(await Msgs(c, g), m => m.GetProperty("body").GetString() == "eski-xabar");
        Assert.Equal(0, (await Conv(c, g)).GetProperty("unread").GetInt32()); // eski xabarlar "o'qilmagan" bo'lib to'planmaydi

        // Tarix yopiq: yangi a'zo qo'shilgandan oldingi hech narsani ko'rmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { historyVisible = false })).StatusCode);
        var secret = await Say(a, g, "yopiq-tarix");
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/members", new { userId = dId })).StatusCode);
        var dMsgs = await Msgs(d, g);
        Assert.DoesNotContain(dMsgs, m => m.GetProperty("id").GetInt64() <= secret);
        Assert.Equal(["added"], SystemTypes(dMsgs)); // o'zi qo'shilgani haqidagi xabar ko'rinadi
        Assert.Contains(await Msgs(c, g), m => m.GetProperty("body").GetString() == "yopiq-tarix"); // eski a'zoga ta'sir qilmaydi
        Assert.Equal(HttpStatusCode.NotFound, (await d.Get($"{Api}/attachments/{att}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await d.Post($"{Api}/messages/{old}/reactions", new { emoji = "👍", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await d.Post($"{Api}/messages/{old}/pin", new { pinned = true })).StatusCode);
        Assert.Empty((await J(await d.Get($"{Api}/conversations/{g}/media?type=files"))).EnumerateArray());
        Assert.Single((await J(await c.Get($"{Api}/conversations/{g}/media?type=files"))).EnumerateArray());
        // Eski xabarga javob — oldingi xabar matni yangi a'zoga chiqmaydi
        var reply = await a.Post($"{Api}/conversations/{g}/messages", new { body = "javob", replyTo = secret });
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        var dReply = (await Msgs(d, g)).Single(m => m.GetProperty("body").GetString() == "javob");
        Assert.Equal(JsonValueKind.Null, dReply.GetProperty("reply").ValueKind);
        // Keyin tarixni ochish allaqachon qo'shilgan a'zoga ta'sir qilmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { historyVisible = true })).StatusCode);
        Assert.DoesNotContain(await Msgs(d, g), m => m.GetProperty("id").GetInt64() == secret);
        _ = (b, fileMsg);
    }

    // ---------- WS: yopiq tarix va chiqish xabari ----------
    [Fact]
    public async Task Realtime_events_respect_hidden_history_and_leave_reaches_remaining_members()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (d, dId) = await AddMember(owner);
        var g = await Group(a, "Jonli", bId);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { historyVisible = false })).StatusCode);
        var old = await Say(a, g, "eski-sir");
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/members", new { userId = dId })).StatusCode);

        using var dWs = await Connect(d);
        using var bWs = await Connect(b);
        // Eski xabar tahriri va reaksiyasi — yangi a'zoga bormaydi, eski a'zoga boradi
        Assert.Equal(HttpStatusCode.OK, (await a.Patch($"{Api}/messages/{old}", new { body = "eski-sir-2" })).StatusCode);
        Assert.NotNull(await NextOfType(bWs, "message.edited"));
        Assert.Null(await NextOfType(dWs, "message.edited", 1500));
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"{Api}/messages/{old}/reactions", new { emoji = "👍", active = true })).StatusCode);
        Assert.NotNull(await NextOfType(bWs, "message.reactions"));
        Assert.Null(await NextOfType(dWs, "message.reactions", 1500));
        // Eski xabarga javob: yangi a'zoga iqtibossiz, eski a'zoga iqtibos bilan
        Assert.Equal(HttpStatusCode.Created, (await a.Post($"{Api}/conversations/{g}/messages", new { body = "javob", replyTo = old })).StatusCode);
        var dNew = (await NextOfType(dWs, "message.new"))!.Value.GetProperty("data");
        Assert.Equal(JsonValueKind.Null, dNew.GetProperty("reply").ValueKind);
        Assert.Equal(JsonValueKind.Null, dNew.GetProperty("replyTo").ValueKind);
        Assert.DoesNotContain("eski-sir", dNew.GetRawText());
        var bNew = (await NextOfType(bWs, "message.new"))!.Value.GetProperty("data");
        Assert.Equal(old, bNew.GetProperty("reply").GetProperty("id").GetInt64());
        // O'sha javob tahrirlansa ham — yangi a'zoga iqtibossiz
        var replyId = bNew.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await a.Patch($"{Api}/messages/{replyId}", new { body = "javob-2" })).StatusCode);
        var dEd = (await NextOfType(dWs, "message.edited"))!.Value.GetProperty("data");
        Assert.Equal("javob-2", dEd.GetProperty("body").GetString());
        Assert.Equal(JsonValueKind.Null, dEd.GetProperty("reply").ValueKind);
        Assert.DoesNotContain("eski-sir", dEd.GetRawText());
        Assert.Equal(old, (await NextOfType(bWs, "message.edited"))!.Value.GetProperty("data").GetProperty("reply").GetProperty("id").GetInt64());

        // O'zi chiqqanda "chiqdi" xabari qolganlarga jonli yetib boradi
        Assert.Equal(HttpStatusCode.NoContent, (await b.Delete($"{Api}/conversations/{g}/members/{bId}")).StatusCode);
        var left = (await NextOfType(dWs, "message.new"))!.Value.GetProperty("data");
        Assert.Equal("left", left.GetProperty("system").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Removed_member_cannot_rejoin_with_old_link_and_memberless_group_is_not_joinable()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, cId) = await AddMember(owner);
        var g = await Group(a, "Havola2", bId, cId);
        var token = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        // O'zi chiqishi havolani bekor qilmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await c.Delete($"{Api}/conversations/{g}/members/{cId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Post($"{Api}/invites/{token}/join")).StatusCode);
        // Boshqani chiqarish — havola bekor (chiqarilgan odam qaytib kira olmaydi)
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g}/members/{cId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Post($"{Api}/invites/{token}/join")).StatusCode);
        Assert.False((await Conv(a, g)).GetProperty("hasInvite").GetBoolean());

        // Huquq kamaysa havola bekor: "a'zolar qo'sha oladi" o'chirilganda; a'zolar qo'sha olmasa — admin adminlikdan olinganda
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanAdd = true })).StatusCode);
        var t1 = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanPin = true })).StatusCode);
        Assert.True((await Conv(a, g)).GetProperty("hasInvite").GetBoolean()); // boshqa sozlama — havolaga tegmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanAdd = false })).StatusCode);
        Assert.False((await Conv(a, g)).GetProperty("hasInvite").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"{Api}/invites/{t1}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Put($"{Api}/conversations/{g}/members/{bId}/role", new { admin = true })).StatusCode);
        _ = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await a.Put($"{Api}/conversations/{g}/members/{bId}/role", new { admin = false })).StatusCode);
        Assert.False((await Conv(a, g)).GetProperty("hasInvite").GetBoolean());

        // Korxonadan chiqarilgan a'zo — havola ham bekor (qayta taklif qilinsa eski havola bilan qaytmasin)
        var (e, eId) = await AddMember(owner);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/members", new { userId = eId })).StatusCode);
        _ = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/members/{eId}")).StatusCode);
        Assert.False((await Conv(a, g)).GetProperty("hasInvite").GetBoolean());
        _ = e;

        // A'zosi qolmagan guruh (hammasi korxonadan chiqarilgan) — havola bilan kirib bo'lmaydi
        var token2 = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        await f.Sql($"delete from chat_members where conversation_id = '{g}'");
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"{Api}/invites/{token2}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Post($"{Api}/invites/{token2}/join")).StatusCode);
        _ = b;
    }

    // ---------- arxiv ----------
    [Fact]
    public async Task Archived_group_is_read_only_until_unarchived()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (_, cId) = await AddMember(owner);
        var g = await Group(a, "Arxiv", bId);
        var mine = await Say(b, g, "b xabari");
        var poll = await J(await a.Post($"{Api}/conversations/{g}/polls", new { question = "Qachon?", options = new[] { "Du", "Se" }, kind = "poll", anonymous = false }));
        var pollId = poll.GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"{Api}/conversations/{g}/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/archive")).StatusCode);
        Assert.NotEqual(JsonValueKind.Null, (await Conv(b, g)).GetProperty("archivedAt").ValueKind);
        Assert.Equal("archived", SystemTypes(await Msgs(b, g)).Last());

        static async Task Is409(Task<HttpResponseMessage> t)
        {
            var r = await t;
            Assert.True(r.StatusCode == HttpStatusCode.Conflict, $"{r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
            Assert.Equal("archived", (await J(r)).GetProperty("code").GetString());
        }
        await Is409(b.Post($"{Api}/conversations/{g}/messages", new { body = "yozolmayman" }));
        await Is409(b.Patch($"{Api}/messages/{mine}", new { body = "tahrir" }));
        await Is409(b.Delete($"{Api}/messages/{mine}"));
        await Is409(b.Post($"{Api}/messages/{mine}/reactions", new { emoji = "👍", active = true }));
        await Is409(b.Post($"{Api}/messages/{pollId}/vote", new { options = new[] { 0 } }));
        await Is409(a.Post($"{Api}/conversations/{g}/polls", new { question = "Yana?", options = new[] { "Ha", "Yo'q" }, kind = "poll", anonymous = false }));
        await Is409(Upload(b, g, "a.txt", Encoding.UTF8.GetBytes("salom")));
        await Is409(a.Post($"{Api}/messages/{mine}/pin", new { pinned = true }));
        await Is409(a.Post($"{Api}/conversations/{g}/members", new { userId = cId }));
        await Is409(a.Patch($"{Api}/conversations/{g}", new { title = "Yangi" }));
        await Is409(a.Patch($"{Api}/conversations/{g}/settings", new { membersCanEdit = true }));
        await Is409(a.Post($"{Api}/conversations/{g}/invite"));
        await Is409(PutPhoto(a, g, TestImages.Png(64, 64)));
        Assert.True((await b.Get($"{Api}/conversations/{g}/messages")).IsSuccessStatusCode); // o'qish mumkin

        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g}/archive")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Conv(b, g)).GetProperty("archivedAt").ValueKind);
        await Say(b, g, "yana yozaman");
        Assert.Equal("unarchived", SystemTypes(await Msgs(b, g)).Last());

        // Arxivdagi guruhdan chiqish mumkin
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Delete($"{Api}/conversations/{g}/members/{bId}")).StatusCode);
        Assert.False(await Sees(b, g));
    }

    // ---------- butunlay o'chirish ----------
    [Fact]
    public async Task Deleting_a_group_removes_messages_files_and_notifies_members()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var g = await Group(a, "O'chiriladigan-nom", bId);
        var (_, att) = await SendFile(a, g, "rasm.png", TestImages.Png(64, 64));
        Assert.Equal(HttpStatusCode.NoContent, (await PutPhoto(a, g, TestImages.Png(128, 128))).StatusCode);
        var keys = new List<string>();
        await using (var conn = f.AdminConnection())
        {
            await conn.OpenAsync();
            await using var q = new NpgsqlCommand($"select storage_key from chat_attachments where conversation_id = '{g}' union all select thumb_key from chat_attachments where conversation_id = '{g}' and thumb_key is not null union all select photo_key from chat_conversations where id = '{g}'", conn);
            await using var r = await q.ExecuteReaderAsync();
            while (await r.ReadAsync()) keys.Add(r.GetString(0));
        }
        Assert.Equal(3, keys.Count);
        Assert.All(keys, k => Assert.True(File.Exists(Path.Combine(f.StorageRoot, k))));

        Assert.Equal(HttpStatusCode.Forbidden, (await b.Delete($"{Api}/conversations/{g}")).StatusCode);
        using var wsB = await Connect(b);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g}")).StatusCode);
        Assert.Equal(g, (await NextOfType(wsB, "conversation.deleted"))!.Value.GetProperty("data").GetProperty("conversationId").GetGuid());
        Assert.False(await Sees(b, g));
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"{Api}/conversations/{g}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"{Api}/attachments/{att}")).StatusCode);
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_messages where conversation_id = '{g}'"));
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where conversation_id = '{g}'"));
        Assert.All(keys, k => Assert.False(File.Exists(Path.Combine(f.StorageRoot, k))));
        // Jurnalda — faqat id va soni (guruh nomi yozilmaydi)
        var data = (string)(await f.Scalar($"select data::text from audit_log where action = 'chat.group_deleted' and entity_id = '{g}'"))!;
        Assert.DoesNotContain("O'chiriladigan", data);
    }

    // ---------- taklif havolasi ----------
    [Fact]
    public async Task Invite_link_joins_only_active_members_of_the_same_org()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, cId) = await AddMember(owner);
        var (d, _) = await AddMember(owner);
        var (stranger, _, _) = await IdentityTests.Onboard(f);
        var g = await Group(a, "Havola", bId);

        Assert.Equal(HttpStatusCode.Forbidden, (await b.Get($"{Api}/conversations/{g}/invite")).StatusCode); // qo'sha olmaydi — ko'rmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"{Api}/conversations/{g}/invite")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await J(await a.Get($"{Api}/conversations/{g}/invite"))).GetProperty("token").ValueKind);
        var token = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        Assert.Equal(43, token.Length);
        Assert.Equal(token, (await J(await a.Get($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString());
        Assert.True((await Conv(b, g)).GetProperty("hasInvite").GetBoolean());
        // "A'zolar qo'sha oladi" bo'lsa oddiy a'zo havolani ko'radi, lekin yaratish/yangilash/bekor qilish — faqat admin
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanAdd = true })).StatusCode);
        Assert.Equal(token, (await J(await b.Get($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"{Api}/conversations/{g}/invite")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Delete($"{Api}/conversations/{g}/invite")).StatusCode);
        Assert.Equal(token, (await J(await a.Get($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString());
        // Bazada token ochiq holda yo'q (xesh + shifrlangan)
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_conversations where id = '{g}' and position(convert_to('{token}', 'UTF8') in invite_enc) > 0"));

        var pv = await J(await c.Get($"{Api}/invites/{token}"));
        Assert.Equal("Havola", pv.GetProperty("title").GetString());
        Assert.False(pv.GetProperty("isMember").GetBoolean());
        // Boshqa korxona: havola mavjud emas deb ko'rinadi
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"{Api}/invites/{token}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Post($"{Api}/invites/{token}/join")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"{Api}/invites/{new string('A', 43)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"{Api}/invites/x'or'1=1")).StatusCode);

        var join = await c.Post($"{Api}/invites/{token}/join");
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);
        Assert.Equal(g, (await J(join)).GetProperty("conversationId").GetGuid());
        Assert.True(await Sees(c, g));
        Assert.Equal("joined", SystemTypes(await Msgs(c, g)).Last());
        Assert.Equal(HttpStatusCode.OK, (await c.Post($"{Api}/invites/{token}/join")).StatusCode); // takror — yangi xabarsiz
        Assert.Single(SystemTypes(await Msgs(c, g)), "joined");

        // Yangilash eskisini bekor qiladi; bekor qilish — butunlay
        var token2 = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        Assert.NotEqual(token, token2);
        Assert.Equal(HttpStatusCode.NotFound, (await d.Post($"{Api}/invites/{token}/join")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Delete($"{Api}/conversations/{g}/invite")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await d.Post($"{Api}/invites/{token2}/join")).StatusCode);
        Assert.False(await Sees(d, g));

        // Arxivlash havolani bekor qiladi
        var token3 = (await J(await a.Post($"{Api}/conversations/{g}/invite"))).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/conversations/{g}/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await d.Post($"{Api}/invites/{token3}/join")).StatusCode);
        _ = cId;
    }

    // ---------- guruh rasmi ----------
    [Fact]
    public async Task Group_photo_is_scanned_reencoded_encrypted_and_members_only()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (outsider, _) = await AddMember(owner);
        var g = await Group(a, "Rasmli", bId);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PutPhoto(a, g, Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'/>"), "image/svg+xml")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutPhoto(a, g, Encoding.UTF8.GetBytes("MZ\x90\0 bu dastur"))).StatusCode); // rasm imzosi yo'q
        // Rasm imzosi bor, ichida EICAR — antivirus to'xtatadi, jurnalga yoziladi
        var evil = TestImages.Png(16, 16).Concat(FakeMalwareScanner.Eicar).ToArray();
        var rej = await PutPhoto(a, g, evil);
        Assert.Equal((HttpStatusCode)422, rej.StatusCode);
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where action = 'chat.upload_rejected' and entity_id = '{g}'"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PutPhoto(a, g, new byte[6 * 1024 * 1024])).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Conv(a, g)).GetProperty("photoV").ValueKind);

        Assert.Equal(HttpStatusCode.Forbidden, (await PutPhoto(b, g, TestImages.Png(64, 64))).StatusCode); // standart — faqat admin
        Assert.Equal(HttpStatusCode.NoContent, (await PutPhoto(a, g, TestImages.Png(900, 600))).StatusCode);
        var v = (await Conv(b, g)).GetProperty("photoV").GetInt64();
        Assert.Equal("photo", SystemTypes(await Msgs(b, g)).Last());

        var get = await b.Get($"{Api}/conversations/{g}/photo?v={v}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("image/webp", get.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", get.Headers.GetValues("X-Content-Type-Options").Single());
        var webp = await get.Content.ReadAsByteArrayAsync();
        Assert.True(webp.AsSpan(0, 4).SequenceEqual("RIFF"u8) && webp.AsSpan(8, 4).SequenceEqual("WEBP"u8)); // qayta kodlangan
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"{Api}/conversations/{g}/photo")).StatusCode); // a'zo emas

        var key = (string)(await f.Scalar($"select photo_key from chat_conversations where id = '{g}'"))!;
        var raw = File.ReadAllBytes(Path.Combine(f.StorageRoot, key));
        Assert.False(raw.AsSpan(0, 4).SequenceEqual("RIFF"u8)); // diskda shifrlangan
        Assert.Equal(-1, raw.AsSpan().IndexOf(webp.AsSpan(12, 32)));

        // Almashtirish eskisini saqlashdan o'chiradi; olib tashlash ham
        Assert.Equal(HttpStatusCode.NoContent, (await PutPhoto(a, g, TestImages.Png(200, 200))).StatusCode);
        Assert.False(File.Exists(Path.Combine(f.StorageRoot, key)));
        var key2 = (string)(await f.Scalar($"select photo_key from chat_conversations where id = '{g}'"))!;
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"{Api}/conversations/{g}/photo")).StatusCode);
        Assert.False(File.Exists(Path.Combine(f.StorageRoot, key2)));
        Assert.Equal(JsonValueKind.Null, (await Conv(b, g)).GetProperty("photoV").ValueKind);
        Assert.Equal("photo_removed", SystemTypes(await Msgs(b, g)).Last());
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"{Api}/conversations/{g}/photo")).StatusCode);
    }

    // ---------- qadash ----------
    [Fact]
    public async Task Pins_work_in_direct_and_group_chats_with_limits()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, _) = await AddMember(owner);

        // Shaxsiy suhbat: ikkala tomon qadaydi
        var d = (await J(await a.Post($"{Api}/conversations", new { kind = "direct", userId = bId }))).GetProperty("id").GetGuid();
        var m1 = await Say(a, d, "muhim");
        using var wsA = await Connect(a);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Post($"{Api}/messages/{m1}/pin", new { pinned = true })).StatusCode);
        Assert.NotNull(await NextOfType(wsA, "pins.updated"));
        var pins = (await J(await a.Get($"{Api}/conversations/{d}/pins"))).EnumerateArray().ToList();
        Assert.Single(pins);
        Assert.Equal("muhim", pins[0].GetProperty("message").GetProperty("body").GetString());
        Assert.Equal(bId, pins[0].GetProperty("pinnedBy").GetGuid());
        Assert.Equal("pinned", SystemTypes(await Msgs(a, d)).Last());
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"{Api}/conversations/{d}/pins")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Post($"{Api}/messages/{m1}/pin", new { pinned = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/messages/{m1}/pin", new { pinned = false })).StatusCode);
        Assert.Empty((await J(await a.Get($"{Api}/conversations/{d}/pins"))).EnumerateArray());

        // Guruh: standart — admin; sozlama bilan a'zo. Tizim xabari qadalmaydi. O'chirilgan xabar ro'yxatdan chiqadi
        var g = await Group(a, "Qadash", bId);
        var bm = await Say(b, g, "b-matn");
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"{Api}/messages/{bm}/pin", new { pinned = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Patch($"{Api}/conversations/{g}/settings", new { membersCanPin = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Post($"{Api}/messages/{bm}/pin", new { pinned = true })).StatusCode);
        var sys = (await Msgs(a, g)).First(m => m.GetProperty("kind").GetString() == "system").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await a.Post($"{Api}/messages/{sys}/pin", new { pinned = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Delete($"{Api}/messages/{bm}")).StatusCode);
        Assert.Empty((await J(await a.Get($"{Api}/conversations/{g}/pins"))).EnumerateArray());
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_pins where message_id = {bm}"));

        // Chegara: 10 ta — 11-chisi qadalsa eng eskisi avtomatik olinadi
        var first = 0L;
        for (var i = 0; i < 10; i++)
        {
            var pm = await Say(a, g, $"p{i}");
            if (i == 0) first = pm;
            Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/messages/{pm}/pin", new { pinned = true })).StatusCode);
        }
        await Task.Delay(TimeSpan.FromSeconds(10)); // yuborish chastotasi chegarasi (30 / 10 s)
        var extra = await Say(a, g, "ortiqcha");
        Assert.Equal(HttpStatusCode.NoContent, (await a.Post($"{Api}/messages/{extra}/pin", new { pinned = true })).StatusCode);
        var after = (await J(await b.Get($"{Api}/conversations/{g}/pins"))).EnumerateArray().Select(x => x.GetProperty("message").GetProperty("id").GetInt64()).ToList();
        Assert.Equal(10, after.Count);
        Assert.Contains(extra, after);
        Assert.DoesNotContain(first, after);
    }

    // ---------- ovozsiz va media ----------
    [Fact]
    public async Task Mute_is_personal_and_media_lists_images_and_files_separately()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner);
        var (b, bId) = await AddMember(owner);
        var (c, _) = await AddMember(owner);
        var d = (await J(await a.Post($"{Api}/conversations", new { kind = "direct", userId = bId }))).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Put($"{Api}/conversations/{d}/mute", new { duration = "1y" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Put($"{Api}/conversations/{d}/mute", new { duration = "8h" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Put($"{Api}/conversations/{d}/mute", new { duration = "8h" })).StatusCode);
        var until = (await Conv(a, d)).GetProperty("mutedUntil").GetDateTimeOffset();
        Assert.InRange(until, DateTimeOffset.UtcNow.AddHours(7.9), DateTimeOffset.UtcNow.AddHours(8.1));
        Assert.Equal(JsonValueKind.Null, (await Conv(b, d)).GetProperty("mutedUntil").ValueKind); // faqat menga
        Assert.Equal(HttpStatusCode.OK, (await a.Put($"{Api}/conversations/{d}/mute", new { duration = "forever" })).StatusCode);
        Assert.Equal(9999, (await Conv(a, d)).GetProperty("mutedUntil").GetDateTimeOffset().Year);
        Assert.Equal(HttpStatusCode.OK, (await a.Put($"{Api}/conversations/{d}/mute", new { duration = "off" })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Conv(a, d)).GetProperty("mutedUntil").ValueKind);
        // Muddati o'tgan ovozsiz — yoqilgan hisoblanadi
        await f.Sql($"update chat_members set muted_until = now() - interval '1 minute' where conversation_id = '{d}' and user_id = '{aId}'");
        Assert.Equal(JsonValueKind.Null, (await Conv(a, d)).GetProperty("mutedUntil").ValueKind);

        await SendFile(a, d, "rasm.png", TestImages.Png(40, 40));
        await SendFile(b, d, "shartnoma.pdf", Encoding.UTF8.GetBytes("%PDF-1.4\n" + new string('b', 200)));
        var media = (await J(await b.Get($"{Api}/conversations/{d}/media?type=media"))).EnumerateArray().ToList();
        Assert.Single(media);
        Assert.Equal("image", media[0].GetProperty("attachment").GetProperty("kind").GetString());
        var files = (await J(await a.Get($"{Api}/conversations/{d}/media?type=files"))).EnumerateArray().ToList();
        Assert.Single(files);
        Assert.Equal("shartnoma.pdf", files[0].GetProperty("attachment").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Get($"{Api}/conversations/{d}/media?type=links")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get($"{Api}/conversations/{d}/media")).StatusCode);
    }

    // ---------- maxfiylik ----------
    [Fact]
    public async Task Org_owner_and_other_orgs_cannot_manage_groups_they_are_not_in()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var ownerId = await UserId(owner);
        var (a, _) = await AddMember(owner);
        var (bCli, bId) = await AddMember(owner);
        var (stranger, _, _) = await IdentityTests.Onboard(f);
        var g = await Group(a, "Maxfiy", bId);
        Assert.Equal(HttpStatusCode.NoContent, (await PutPhoto(a, g, TestImages.Png(64, 64))).StatusCode);

        foreach (var who in new[] { owner, stranger })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await who.Patch($"{Api}/conversations/{g}", new { title = "egasi" })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Patch($"{Api}/conversations/{g}/settings", new { membersCanAdd = true })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Post($"{Api}/conversations/{g}/members", new { userId = ownerId })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Delete($"{Api}/conversations/{g}/members/{bId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Put($"{Api}/conversations/{g}/members/{bId}/role", new { admin = true })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Post($"{Api}/conversations/{g}/archive")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Delete($"{Api}/conversations/{g}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Get($"{Api}/conversations/{g}/invite")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Post($"{Api}/conversations/{g}/invite")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Get($"{Api}/conversations/{g}/photo")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await PutPhoto(who, g, TestImages.Png(64, 64))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Delete($"{Api}/conversations/{g}/photo")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Get($"{Api}/conversations/{g}/pins")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Get($"{Api}/conversations/{g}/media")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await who.Put($"{Api}/conversations/{g}/mute", new { duration = "1h" })).StatusCode);
        }
        Assert.Equal("Maxfiy", (await Conv(a, g)).GetProperty("title").GetString());

        // Guruh a'zosi boshqa (o'z) korxonasini faol qilsa — shu guruh "topilmadi" (bo'sh 200 emas; UAT AB kuzatuvi)
        Assert.Equal(HttpStatusCode.Created, (await bCli.Post("/api/v1/orgs", new { name = "B o'z korxonasi" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bCli.Get($"{Api}/conversations/{g}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bCli.Get($"{Api}/conversations/{g}/pins")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bCli.Get($"{Api}/conversations/{g}/media")).StatusCode);
        Assert.Equal(2, (await Conv(a, g)).GetProperty("members").GetArrayLength());
    }
}

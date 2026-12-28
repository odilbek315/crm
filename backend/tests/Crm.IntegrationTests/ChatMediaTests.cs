using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Crm.SharedKernel;
using Npgsql;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Chat: javob (reply), reaksiyalar, so'rovnoma/viktorina. Biriktirmalar — ChatAttachmentTests.</summary>
public class ChatMediaTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    async Task<(ApiClient C, Guid Id)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Chatchi", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    async Task<(ApiClient Owner, Guid OrgId, ApiClient A, Guid AId, ApiClient B, Guid BId, Guid Conv)> Pair()
    {
        var (owner, _, orgId) = await IdentityTests.Onboard(f);
        var (a, aId) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var r = await a.Post("/api/v1/chat/conversations", new { kind = "direct", userId = bId });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (owner, orgId, a, aId, b, bId, (await J(r)).GetProperty("id").GetGuid());
    }

    static async Task<JsonElement> Say(ApiClient c, Guid conv, string body, long? replyTo = null)
    {
        var r = await c.Post($"/api/v1/chat/conversations/{conv}/messages", new { body, replyTo });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return await J(r);
    }

    static async Task<JsonElement> History(ApiClient c, Guid conv) => await J(await c.Get($"/api/v1/chat/conversations/{conv}/messages"));
    static JsonElement ById(JsonElement list, long id) => list.EnumerateArray().Single(m => m.GetProperty("id").GetInt64() == id);

    async Task<WebSocket> Connect(ApiClient c)
    {
        var wsc = f.Server.CreateWebSocketClient();
        wsc.ConfigureRequest = r => { r.Headers["Origin"] = ApiClient.Origin; r.Headers["Cookie"] = c.Jar.GetCookieHeader(new Uri("https://localhost/")); };
        return await wsc.ConnectAsync(new Uri("wss://localhost/api/v1/chat/ws"), CancellationToken.None);
    }

    static async Task<JsonElement?> NextOfType(WebSocket ws, string type, int ms = 4000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        var buf = new byte[65536];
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

    // ---------- javob ----------
    [Fact]
    public async Task Reply_carries_a_preview_and_survives_deletion_of_the_original()
    {
        var (_, _, a, aId, b, _, conv) = await Pair();
        var orig = await Say(a, conv, "Asl xabar\nikkinchi qator " + new string('x', 200));
        var origId = orig.GetProperty("id").GetInt64();
        Assert.Equal("text", orig.GetProperty("kind").GetString());
        Assert.Equal(0, orig.GetProperty("attachments").GetArrayLength());
        Assert.Equal(0, orig.GetProperty("reactions").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, orig.GetProperty("poll").ValueKind);

        var reply = await Say(b, conv, "Javob", origId);
        var p = reply.GetProperty("reply");
        Assert.Equal(origId, p.GetProperty("id").GetInt64());
        Assert.Equal(aId, p.GetProperty("senderId").GetGuid());
        var snippet = p.GetProperty("snippet").GetString()!;
        Assert.StartsWith("Asl xabar ikkinchi qator", snippet); // qator ko'chishi bo'shliqqa aylanadi
        Assert.True(snippet.Length <= 120);
        Assert.False(p.GetProperty("deleted").GetBoolean());

        // Tahrirlashdan keyin ham javob bog'lanishi saqlanadi
        var edited = await J(await b.Patch($"/api/v1/chat/messages/{reply.GetProperty("id").GetInt64()}", new { body = "Javob (tahrir)" }));
        Assert.Equal(origId, edited.GetProperty("replyTo").GetInt64());
        Assert.Equal(origId, edited.GetProperty("reply").GetProperty("id").GetInt64());

        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/messages/{origId}")).StatusCode);
        var after = ById(await History(b, conv), reply.GetProperty("id").GetInt64()).GetProperty("reply");
        Assert.True(after.GetProperty("deleted").GetBoolean());
        Assert.Equal("", after.GetProperty("snippet").GetString()); // o'chirilgan matn ko'rinmaydi
    }

    [Fact]
    public async Task Reply_to_a_message_from_another_conversation_is_dropped()
    {
        var (owner, _, a, _, b, bId, conv) = await Pair();
        var (c, _) = await AddMember(owner, SystemRoles.Sales);
        var other = (await J(await b.Post("/api/v1/chat/conversations", new { kind = "group", title = "Boshqa", memberIds = new[] { await UserId(c) } }))).GetProperty("id").GetGuid();
        var secret = await Say(b, other, "boshqa suhbat siri");
        var r = await Say(a, conv, "urinish", secret.GetProperty("id").GetInt64());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("replyTo").ValueKind);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("reply").ValueKind);
        _ = bId;
    }

    // ---------- reaksiyalar ----------
    [Fact]
    public async Task Reactions_toggle_arrive_in_real_time_and_show_in_history()
    {
        var (_, _, a, aId, b, bId, conv) = await Pair();
        var msg = (await Say(a, conv, "Salom")).GetProperty("id").GetInt64();
        using var wsA = await Connect(a);
        await Task.Delay(200);

        var r = await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "👍", active = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var ev = await NextOfType(wsA, "message.reactions");
        Assert.NotNull(ev);
        var data = ev!.Value.GetProperty("data");
        Assert.Equal(msg, data.GetProperty("messageId").GetInt64());
        Assert.Equal(conv, data.GetProperty("conversationId").GetGuid());
        Assert.Equal("👍", data.GetProperty("reactions")[0].GetProperty("emoji").GetString());
        Assert.Equal(bId, data.GetProperty("reactions")[0].GetProperty("userIds")[0].GetGuid());

        // Takror qo'yish — idempotent; boshqa foydalanuvchi o'sha emoji
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "👍", active = true })).StatusCode);
        await a.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "👍", active = true });
        await a.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "❤️", active = true });
        var rs = ById(await History(b, conv), msg).GetProperty("reactions");
        Assert.Equal(2, rs.GetArrayLength());
        Assert.Equal("👍", rs[0].GetProperty("emoji").GetString()); // birinchi qo'yilgan tartibda
        Assert.Equal(new[] { bId, aId }, rs[0].GetProperty("userIds").EnumerateArray().Select(x => x.GetGuid()).ToArray());

        // Olib tashlash
        var off = await J(await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "👍", active = false }));
        Assert.Equal(new[] { aId }, off.GetProperty("reactions")[0].GetProperty("userIds").EnumerateArray().Select(x => x.GetGuid()).ToArray());

        // Xabar o'chirilsa reaksiyalar ham o'chadi va yangisini qo'yib bo'lmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/messages/{msg}")).StatusCode);
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_reactions where message_id = {msg}"));
        Assert.Equal(HttpStatusCode.NotFound, (await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "😂", active = true })).StatusCode);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("👍👍")]
    [InlineData("<script>")]
    [InlineData("1")]
    [InlineData("\u200D")]
    [InlineData("👍\u202E")]
    [InlineData("")]
    public async Task Reaction_must_be_a_single_emoji(string emoji)
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        var msg = (await Say(a, conv, "x")).GetProperty("id").GetInt64();
        var r = await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji, active = true });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("bad_emoji", (await J(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Reactions_are_capped_and_hidden_from_non_members()
    {
        var (owner, _, a, _, b, _, conv) = await Pair();
        var msg = (await Say(a, conv, "x")).GetProperty("id").GetInt64();
        string[] many = ["👍", "❤️", "😂", "😮", "😢", "🙏", "🔥", "🎉", "✅", "👏", "🤝"];
        foreach (var e in many.Take(10)) Assert.Equal(HttpStatusCode.OK, (await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = e, active = true })).StatusCode);
        var over = await b.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = many[10], active = true });
        Assert.Equal("too_many_reactions", (await J(over)).GetProperty("code").GetString());
        // Owner — suhbat a'zosi emas: xabar "yo'q"
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "👍", active = true })).StatusCode);
        // Keycap va bayroq ham emoji
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "1️⃣", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "🇺🇿", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/api/v1/chat/messages/{msg}/reactions", new { emoji = "👩🏽‍💻", active = true })).StatusCode);
    }

    // ---------- so'rovnoma ----------
    static async Task<JsonElement> NewPoll(ApiClient c, Guid conv, object body)
    {
        var r = await c.Post($"/api/v1/chat/conversations/{conv}/polls", body);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return await J(r);
    }

    static int?[] Votes(JsonElement poll) => poll.GetProperty("options").EnumerateArray()
        .Select(o => o.GetProperty("votes").ValueKind == JsonValueKind.Null ? (int?)null : o.GetProperty("votes").GetInt32()).ToArray();

    [Fact]
    public async Task Open_poll_hides_results_until_voting_and_shows_voters()
    {
        var (owner, _, a, aId, b, bId, conv) = await Pair();
        using var wsA = await Connect(a);
        using var wsB = await Connect(b);
        await Task.Delay(200);
        var m = await NewPoll(a, conv, new { question = "Tushlik qayerda?", options = new[] { "Osh markazi", "Kafe", "Ofisda" }, kind = "poll", anonymous = false, multiple = true });
        var id = m.GetProperty("id").GetInt64();
        Assert.Equal("poll", m.GetProperty("kind").GetString());
        Assert.Equal("Tushlik qayerda?", m.GetProperty("body").GetString());
        var mine = m.GetProperty("poll");
        Assert.Equal(new int?[] { null, null, null }, Votes(mine)); // muallif ham avval ovoz beradi (UAT AA20)

        // WS da neytral ko'rinish: natija yashirin
        var ev = await NextOfType(wsB, "message.new");
        var neutral = ev!.Value.GetProperty("data").GetProperty("poll");
        Assert.Equal(new int?[] { null, null, null }, Votes(neutral));
        Assert.Equal("Kafe", neutral.GetProperty("options")[1].GetProperty("text").GetString());

        Assert.Equal(new int?[] { null, null, null }, Votes(await J(await b.Get($"/api/v1/chat/messages/{id}/poll"))));
        var voted = await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0, 2 } }));
        Assert.Equal(new int?[] { 1, 0, 1 }, Votes(voted));
        Assert.Equal(1, voted.GetProperty("totalVoters").GetInt32());
        Assert.Equal(new[] { 0, 2 }, voted.GetProperty("myVotes").EnumerateArray().Select(x => x.GetInt32()).ToArray());
        Assert.Equal(bId, voted.GetProperty("options")[0].GetProperty("voters")[0].GetGuid());
        var upd = await NextOfType(wsA, "poll.updated");
        Assert.Equal(id, upd!.Value.GetProperty("data").GetProperty("messageId").GetInt64());
        // Muallif ovoz bermaguncha natijani ko'rmaydi; ovoz bergach — son va kim
        var authorBefore = await J(await a.Get($"/api/v1/chat/messages/{id}/poll"));
        Assert.Equal(new int?[] { null, null, null }, Votes(authorBefore));
        Assert.Equal(JsonValueKind.Null, authorBefore.GetProperty("totalVoters").ValueKind);
        Assert.All(authorBefore.GetProperty("options").EnumerateArray(), o => Assert.Equal(JsonValueKind.Null, o.GetProperty("voters").ValueKind));
        var authorVoted = await J(await a.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 1 } }));
        Assert.Equal(new int?[] { 1, 1, 1 }, Votes(authorVoted));
        Assert.Equal(2, authorVoted.GetProperty("totalVoters").GetInt32());
        Assert.Equal(bId, authorVoted.GetProperty("options")[0].GetProperty("voters")[0].GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/api/v1/chat/messages/{id}/vote", new { options = Array.Empty<int>() })).StatusCode);

        // Ovozni almashtirish va qaytarib olish
        Assert.Equal(new int?[] { 0, 1, 0 }, Votes(await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 1 } }))));
        var retracted = await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = Array.Empty<int>() }));
        Assert.Equal(new int?[] { null, null, null }, Votes(retracted)); // endi ovoz bermagan — yana yashirin
        Assert.Equal(new int?[] { null, null, null }, Votes(await J(await a.Get($"/api/v1/chat/messages/{id}/poll")))); // muallif ham ovozini qaytargan

        // Noto'g'ri variant; begona (Owner) ovoz bera olmaydi
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 3 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { -1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Get($"/api/v1/chat/messages/{id}/poll")).StatusCode);

        // Yopish: faqat muallif; yopilgandan keyin ovoz yo'q, natija hammaga ochiq
        await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 1 } });
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post($"/api/v1/chat/messages/{id}/poll/close", new { })).StatusCode);
        var closed = await J(await a.Post($"/api/v1/chat/messages/{id}/poll/close", new { }));
        Assert.True(closed.GetProperty("closed").GetBoolean());
        Assert.Equal(new int?[] { 0, 1, 0 }, Votes(closed)); // yopilgach muallif ovoz bermagan bo'lsa ham ko'radi
        Assert.Equal("poll_closed", (await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0 } }))).GetProperty("code").GetString());

        // So'rovnomani tahrirlab bo'lmaydi; o'chirilsa hammasi ketadi
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Patch($"/api/v1/chat/messages/{id}", new { body = "boshqa savol" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/messages/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/messages/{id}/poll")).StatusCode);
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_poll_options where message_id = {id}"));
        _ = aId;
    }

    [Fact]
    public async Task Single_choice_poll_rejects_two_options()
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        var id = (await NewPoll(a, conv, new { question = "Ha yoki yo'q?", options = new[] { "Ha", "Yo'q" }, kind = "poll", anonymous = false })).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0, 1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 1 } })).StatusCode);
    }

    [Fact]
    public async Task Quiz_reveals_answer_only_after_voting_and_cannot_be_changed()
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        var m = await NewPoll(a, conv, new { question = "2+2?", options = new[] { "3", "4", "5" }, kind = "quiz", anonymous = false, correctOption = 1, explanation = "Oddiy arifmetika" });
        var id = m.GetProperty("id").GetInt64();
        Assert.Equal(JsonValueKind.Null, m.GetProperty("poll").GetProperty("correctOption").ValueKind); // muallifga ham ovozdan keyin (UAT AA20)
        var before = await J(await b.Get($"/api/v1/chat/messages/{id}/poll"));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("correctOption").ValueKind);
        Assert.Equal(JsonValueKind.Null, before.GetProperty("explanation").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0, 1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = Array.Empty<int>() })).StatusCode);
        var after = await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0 } }));
        Assert.Equal(1, after.GetProperty("correctOption").GetInt32());
        Assert.Equal("Oddiy arifmetika", after.GetProperty("explanation").GetString());
        Assert.Equal("already_voted", (await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 1 } }))).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Concurrent_quiz_votes_from_one_user_count_once()
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        var id = (await NewPoll(a, conv, new { question = "Tez?", options = new[] { "A", "B", "C", "D" }, kind = "quiz", anonymous = true, correctOption = 2 })).GetProperty("id").GetInt64();
        var tasks = Enumerable.Range(0, 4).Select(i => b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { i } })).ToArray();
        var res = await Task.WhenAll(tasks);
        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1L, await f.Scalar($"select count(*) from chat_poll_votes where message_id = {id}"));
    }

    [Fact]
    public async Task Anonymous_poll_never_reveals_voters_even_at_the_database_level()
    {
        var (_, orgId, a, aId, b, bId, conv) = await Pair();
        var id = (await NewPoll(a, conv, new { question = "Rahbariyat yaxshimi?", options = new[] { "Ha", "Yo'q" }, kind = "poll", anonymous = true })).GetProperty("id").GetInt64();
        await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 1 } });
        await a.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0 } }); // muallif natijani ovozdan keyin ko'radi
        var seen = await J(await a.Get($"/api/v1/chat/messages/{id}/poll")); // muallif ham kim ekanini bilmaydi
        Assert.Equal(new int?[] { 1, 1 }, Votes(seen));
        Assert.All(seen.GetProperty("options").EnumerateArray(), o => Assert.Equal(JsonValueKind.Null, o.GetProperty("voters").ValueKind));
        Assert.DoesNotContain(bId.ToString(), ByIdRaw(await a.Get($"/api/v1/chat/conversations/{conv}/messages")));

        // Ilova roli (crm_app) A ning kontekstida: B ning ovozi o'qilmaydi, faqat soni (definer funksiya orqali)
        await using var c = f.AdminConnection();
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await using (var s = new NpgsqlCommand($"set local role crm_app; select set_config('app.org_id', '{orgId}', true), set_config('app.user_id', '{aId}', true)", c, tx)) await s.ExecuteNonQueryAsync();
        await using (var q = new NpgsqlCommand($"select count(*) from chat_poll_votes where message_id = {id}", c, tx)) Assert.Equal(0L, (long)(await q.ExecuteScalarAsync())!);
        await using (var q = new NpgsqlCommand($"select sum(votes)::bigint from chat_poll_counts(array[{id}]::bigint[])", c, tx)) Assert.Equal(2L, (long)(await q.ExecuteScalarAsync())!);
        // To'g'ridan-to'g'ri ovoz yozish huquqi yo'q
        await using (var q = new NpgsqlCommand($"insert into chat_poll_votes(message_id, voter, option_idx, org_id) values ({id}, '\\x{new string('0', 64)}', 0, '{orgId}')", c, tx))
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => q.ExecuteNonQueryAsync())).SqlState);
        await tx.RollbackAsync();

        // B o'zini ko'rsatib (app.user_id = B) ham o'z anonim ovozini SQL orqali ko'ra olmaydi — kalit (HMAC) faqat serverda
        await using var tx2 = await c.BeginTransactionAsync();
        await using (var s = new NpgsqlCommand($"set local role crm_app; select set_config('app.org_id', '{orgId}', true), set_config('app.user_id', '{bId}', true)", c, tx2)) await s.ExecuteNonQueryAsync();
        await using (var q = new NpgsqlCommand($"select count(*) from chat_poll_votes where message_id = {id}", c, tx2)) Assert.Equal(0L, (long)(await q.ExecuteScalarAsync())!);
        await tx2.RollbackAsync();
        // Bazaning o'zida ham (superuser) anonim ovoz foydalanuvchiga bog'lanmagan
        await using (var q = new NpgsqlCommand($"select count(*) from chat_poll_votes where message_id = {id} and user_id is not null", c)) Assert.Equal(0L, (long)(await q.ExecuteScalarAsync())!);
        // ...lekin ilova orqali B o'z tanlovini ko'radi
        var bView = await ApiClient.Json(await b.Get($"/api/v1/chat/messages/{id}/poll"));
        Assert.Equal(1, bView.GetProperty("myVotes").GetArrayLength());
    }

    static string ByIdRaw(HttpResponseMessage r) => r.Content.ReadAsStringAsync().GetAwaiter().GetResult();

    [Fact]
    public async Task Poll_validation()
    {
        var (_, _, a, _, _, _, conv) = await Pair();
        async Task Bad(object body)
        {
            var r = await a.Post($"/api/v1/chat/conversations/{conv}/polls", body);
            Assert.True(r.StatusCode == HttpStatusCode.BadRequest, await r.Content.ReadAsStringAsync());
        }
        await Bad(new { question = "Q", options = new[] { "faqat bitta" }, kind = "poll", anonymous = false });
        await Bad(new { question = "Q", options = Enumerable.Range(0, 11).Select(i => $"v{i}").ToArray(), kind = "poll", anonymous = false });
        await Bad(new { question = "Q", options = new[] { "Bir", "bir" }, kind = "poll", anonymous = false });
        await Bad(new { question = "Q", options = new[] { "A", " " }, kind = "poll", anonymous = false });
        await Bad(new { question = "", options = new[] { "A", "B" }, kind = "poll", anonymous = false });
        await Bad(new { question = new string('q', 301), options = new[] { "A", "B" }, kind = "poll", anonymous = false });
        await Bad(new { question = "Q", options = new[] { "A", new string('o', 101) }, kind = "poll", anonymous = false });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "survey", anonymous = false });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "quiz", anonymous = false });                       // to'g'ri javobsiz
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "quiz", anonymous = false, correctOption = 2 });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "quiz", anonymous = false, correctOption = 0, multiple = true });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "poll", anonymous = false, correctOption = 0 });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "poll", anonymous = false, explanation = "izoh" });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "poll", anonymous = false, closesAt = DateTimeOffset.UtcNow.AddMinutes(-1) });
        await Bad(new { question = "Q", options = new[] { "A", "B" }, kind = "poll", anonymous = false, closesAt = DateTimeOffset.UtcNow.AddDays(31) });
        var ok = await NewPoll(a, conv, new { question = "Q", options = new[] { "A", "B" }, kind = "poll", anonymous = false, closesAt = DateTimeOffset.UtcNow.AddHours(1) });
        Assert.False(ok.GetProperty("poll").GetProperty("closed").GetBoolean());
    }

    [Fact]
    public async Task Poll_closes_by_deadline_and_texts_are_encrypted_at_rest()
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        var marker = "variant-" + Guid.NewGuid().ToString("N");
        var id = (await NewPoll(a, conv, new { question = "Muddatli", options = new[] { marker, "B" }, kind = "quiz", anonymous = false, correctOption = 0, explanation = "izoh-" + marker, closesAt = DateTimeOffset.UtcNow.AddHours(1) }))
            .GetProperty("id").GetInt64();
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_poll_options where position(convert_to('{marker}','UTF8') in text_enc) > 0"));
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_polls where position(convert_to('{marker}','UTF8') in explanation_enc) > 0"));
        await f.Sql($"update chat_polls set closes_at = now() - interval '1 second' where message_id = {id}");
        var p = await J(await b.Get($"/api/v1/chat/messages/{id}/poll"));
        Assert.True(p.GetProperty("closed").GetBoolean());
        Assert.Equal(0, p.GetProperty("correctOption").GetInt32()); // yopilgach javob ochiladi
        Assert.Equal(marker, p.GetProperty("options")[0].GetProperty("text").GetString());
        Assert.Equal("poll_closed", (await J(await b.Post($"/api/v1/chat/messages/{id}/vote", new { options = new[] { 0 } }))).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Conversation_list_preview_includes_the_poll_kind()
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        await NewPoll(a, conv, new { question = "Oxirgi so'rov", options = new[] { "A", "B" }, kind = "poll", anonymous = false });
        var list = await J(await b.Get("/api/v1/chat/conversations"));
        var last = list.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == conv).GetProperty("last");
        Assert.Equal("poll", last.GetProperty("kind").GetString());
        Assert.Equal("Oxirgi so'rov", last.GetProperty("body").GetString());
    }

    // ---- UAT 4-raund tuzatishlari ----

    static HttpRequestMessage As(HttpMethod m, string url, Guid? user, Guid? org, object? body = null, string? csrf = null)
    {
        var req = new HttpRequestMessage(m, url);
        req.Headers.Add("Origin", ApiClient.Origin);
        if (csrf is not null) req.Headers.Add("X-CSRF-Token", csrf);
        if (user is { } u) req.Headers.Add("X-Session-User", u.ToString());
        if (org is { } o) req.Headers.Add("X-Session-Org", o.ToString());
        if (body is not null) req.Content = System.Net.Http.Json.JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task Stale_tab_identity_is_rejected_and_does_not_act_as_the_new_user()
    {
        var (owner, orgId, a, aId, _, _, conv) = await Pair();
        // Mos kelsa — oddiy ishlaydi; sarlavhasiz ham (API kalit, eski mijoz)
        Assert.Equal(HttpStatusCode.OK, (await a.Http.SendAsync(As(HttpMethod.Get, "/api/v1/chat/conversations", aId, orgId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Http.SendAsync(As(HttpMethod.Get, "/api/v1/chat/conversations", null, null))).StatusCode);

        // Boshqa foydalanuvchi yoki boshqa korxona kutilgan — 409 session_changed
        var r = await a.Http.SendAsync(As(HttpMethod.Get, "/api/v1/chat/conversations", Guid.NewGuid(), orgId));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("session_changed", (await J(r)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await a.Http.SendAsync(As(HttpMethod.Get, "/api/v1/chat/conversations", aId, Guid.NewGuid()))).StatusCode);

        // UAT holati: bir brauzer (bitta cookie) — 2-varaqda chiqib, boshqa hisob (Owner) bilan kirildi.
        Assert.True((await a.Post("/api/v1/auth/logout")).IsSuccessStatusCode);
        var ownerMe = await J(await owner.Get("/api/v1/auth/me"));
        var ownerEmail = ownerMe.GetProperty("user").GetProperty("email").GetString();
        var login = await a.Post("/api/v1/auth/login", new { email = ownerEmail, password = IdentityTests.Pw });
        Assert.True(login.IsSuccessStatusCode, await login.Content.ReadAsStringAsync());
        var fresh = await ApiClient.Json(await a.Http.GetAsync("/api/v1/auth/csrf"));
        var csrf = fresh.GetProperty("token").GetString();

        // 1-varaq hali A deb o'ylaydi: yozgan xabari Owner nomidan ketmasligi kerak
        var send = await a.Http.SendAsync(As(HttpMethod.Post, $"/api/v1/chat/conversations/{conv}/messages", aId, orgId, new { body = "eski varaqdan" }, csrf));
        Assert.Equal(HttpStatusCode.Conflict, send.StatusCode);
        Assert.Equal(0L, (long)(await f.Scalar($"select count(*) from chat_messages where conversation_id = '{conv}'"))!);

        // WebSocket: sarlavha qo'yib bo'lmaydi — so'rov parametri bilan ham rad etiladi
        var wsc = f.Server.CreateWebSocketClient();
        wsc.ConfigureRequest = q => { q.Headers["Origin"] = ApiClient.Origin; q.Headers["Cookie"] = a.Jar.GetCookieHeader(new Uri("https://localhost/")); };
        await Assert.ThrowsAnyAsync<Exception>(() => wsc.ConnectAsync(new Uri($"wss://localhost/api/v1/chat/ws?su={aId}&so={orgId}"), CancellationToken.None));
    }

    [Fact]
    public async Task Limits_endpoint_gives_upload_size_and_file_count()
    {
        var (_, _, a, _, _, _, _) = await Pair();
        var l = await J(await a.Get("/api/v1/chat/limits"));
        Assert.Equal(25L * 1024 * 1024, l.GetProperty("maxUploadBytes").GetInt64());
        Assert.Equal(10, l.GetProperty("maxAttachmentsPerMessage").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Get("/api/v1/chat/limits")).StatusCode);
    }

    [Fact]
    public async Task Replying_marks_earlier_messages_read_for_the_sender()
    {
        var (_, _, a, _, b, _, conv) = await Pair();
        for (var i = 0; i < 3; i++) await Say(b, conv, $"savol {i}");
        static async Task<int> Unread(ApiClient c, Guid conv) =>
            (await J(await c.Get("/api/v1/chat/conversations"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == conv).GetProperty("unread").GetInt32();
        Assert.Equal(3, await Unread(a, conv));
        await Say(a, conv, "javob"); // ochib o'qimasdan (masalan, boshqa qurilmadan) javob yozildi
        Assert.Equal(0, await Unread(a, conv));
        Assert.Equal(1, await Unread(b, conv)); // B uchun A ning javobi o'qilmagan
    }
}

using Crm.Infrastructure;
using Crm.SharedKernel;
using Npgsql;

namespace Crm.Modules.Chat;

public sealed record MemberInfo(Guid UserId, string Name, string Role, long LastRead);
/// <param name="FormerPeer">Shaxsiy suhbatning ikkinchi tomoni korxonadan chiqqan bo'lsa — uning ismi (suhbat faqat tarix); aks holda null.</param>
public sealed record ConversationView(Guid Id, string Kind, string? Title, DateTimeOffset? LastMessageAt, int Unread, MessageView? Last, List<MemberInfo> Members, string? FormerPeer = null);
public enum ChatError { None, NotMember, NotFound, Forbidden, Invalid, Closed, AlreadyVoted, BadAttachment, TooMany, Quota }

public sealed class ChatStore(NpgsqlDataSource ds, ChatCrypto crypto)
{
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(Guid org, Guid user, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);

    private static NpgsqlCommand Cmd(string sql, NpgsqlConnection c, NpgsqlTransaction t) => new(sql, c, t);

    public static string DirectKey(Guid a, Guid b) => a.CompareTo(b) < 0 ? $"{a}:{b}" : $"{b}:{a}";

    // ---------- suhbatlar ----------
    public async Task<(Guid? Id, ChatError Error)> CreateConversation(Guid org, Guid me, string kind, string? title, IEnumerable<Guid> members, CancellationToken ct)
    {
        var list = members.Distinct().Where(m => m != me).ToArray();
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        try
        {
            await using var q = Cmd("select chat_create_conversation(@k,@t,@m,@d)", c, t);
            q.Parameters.AddWithValue("k", kind);
            q.Parameters.AddWithValue("t", (object?)title ?? DBNull.Value);
            q.Parameters.AddWithValue("m", list);
            q.Parameters.AddWithValue("d", kind == "direct" ? DirectKey(me, list[0]) : DBNull.Value);
            var id = (Guid)(await q.ExecuteScalarAsync(ct))!;
            await t.CommitAsync(ct);
            return (id, ChatError.None);
        }
        catch (PostgresException e) when (e.SqlState == "P0002") { return (null, ChatError.NotMember); }
    }

    public async Task<ChatError> AddMember(Guid org, Guid me, Guid conv, Guid user, CancellationToken ct) => await Manage("chat_add_member", org, me, conv, user, ct);
    public async Task<ChatError> RemoveMember(Guid org, Guid me, Guid conv, Guid user, CancellationToken ct) => await Manage("chat_remove_member", org, me, conv, user, ct);

    private async Task<ChatError> Manage(string fn, Guid org, Guid me, Guid conv, Guid user, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        try
        {
            await using var q = Cmd($"select {fn}(@c,@u)", c, t);
            q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", user);
            await q.ExecuteNonQueryAsync(ct);
            await t.CommitAsync(ct);
            return ChatError.None;
        }
        catch (PostgresException e) when (e.SqlState == "42501") { return ChatError.Forbidden; }
        catch (PostgresException e) when (e.SqlState == "P0002") { return ChatError.NotFound; }
    }

    public async Task<List<ConversationView>> List(Guid org, Guid me, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        var rows = new List<(Guid Id, string Kind, string? Title, DateTimeOffset? Last, int Unread, string? DirectKey)>();
        await using (var q = Cmd("""
            select c.id, c.kind, c.title, c.last_message_at,
              (select count(*) from chat_messages m where m.conversation_id = c.id and m.id > cm.last_read_message_id and m.sender_id <> @me and m.deleted_at is null),
              c.direct_key
            from chat_conversations c join chat_members cm on cm.conversation_id = c.id and cm.user_id = @me
            order by c.last_message_at desc nulls last, c.created_at desc limit 200
            """, c, t))
        {
            q.Parameters.AddWithValue("me", me);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                rows.Add((r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3), (int)r.GetInt64(4), r.IsDBNull(5) ? null : r.GetString(5)));
        }
        var members = new Dictionary<Guid, List<MemberInfo>>();
        await using (var q = Cmd("select cm.conversation_id, cm.user_id, u.name, cm.role, cm.last_read_message_id from chat_members cm join users u on u.id = cm.user_id", c, t))
        {
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!members.TryGetValue(r.GetGuid(0), out var l)) members[r.GetGuid(0)] = l = [];
                l.Add(new(r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetInt64(4)));
            }
        }
        var lastRows = new List<MessageRow>();
        await using (var q = Cmd($"select distinct on (m.conversation_id) {MessageRow.Columns} from chat_messages m order by m.conversation_id, m.id desc", c, t))
        {
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lastRows.Add(MessageRow.Read(r));
        }
        var lastByConv = (await Hydrate(c, t, org, me, lastRows, ct)).ToDictionary(m => m.ConversationId);
        // Ikkinchi tomoni chiqib ketgan shaxsiy suhbatlar: kim bilan ekanini direct_key'dan topamiz (faqat o'zi a'zo bo'lgan suhbatlar — RLS)
        var formerPeer = new Dictionary<Guid, Guid>();
        foreach (var x in rows)
            if (x.Kind == "direct" && (members.GetValueOrDefault(x.Id)?.Count ?? 0) < 2 && PeerFromKey(x.DirectKey, me) is { } peer)
                formerPeer[x.Id] = peer;
        var formerNames = new Dictionary<Guid, string>();
        if (formerPeer.Count > 0)
        {
            await using var q = Cmd("select id, name from users where id = any(@ids)", c, t);
            q.Parameters.AddWithValue("ids", formerPeer.Values.Distinct().ToArray());
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) formerNames[r.GetGuid(0)] = r.GetString(1);
        }
        return rows.Select(x => new ConversationView(x.Id, x.Kind, x.Title, x.Last, x.Unread, lastByConv.GetValueOrDefault(x.Id), members.GetValueOrDefault(x.Id) ?? [],
            formerPeer.TryGetValue(x.Id, out var p) ? formerNames.GetValueOrDefault(p) : null)).ToList();
    }

    /// <summary>"uidA:uidB" (arxivda "uidA:uidB#archived:…") kalitidan ikkinchi tomon.</summary>
    internal static Guid? PeerFromKey(string? key, Guid me)
    {
        if (key is null) return null;
        var parts = key.Split('#', 2)[0].Split(':');
        if (parts.Length != 2 || !Guid.TryParse(parts[0], out var a) || !Guid.TryParse(parts[1], out var b)) return null;
        return a == me ? b : b == me ? a : null;
    }

    // ---------- xabarni to'ldirish: javob, biriktirmalar, reaksiyalar, so'rovnoma ----------
    /// <summary>Xom xabarlarni ko'rinishga aylantiradi. <paramref name="viewer"/> — so'rovnoma kimning ko'zi bilan (Guid.Empty — neytral, WS uchun).</summary>
    private async Task<List<MessageView>> Hydrate(NpgsqlConnection c, NpgsqlTransaction t, Guid org, Guid viewer, List<MessageRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Where(r => !r.Deleted).Select(r => r.Id).ToArray();
        var conv = rows.ToDictionary(r => r.Id, r => r.ConversationId);

        var replies = new Dictionary<long, ReplyPreview>();
        var replyIds = rows.Where(r => r.ReplyTo is not null && !r.Deleted).Select(r => r.ReplyTo!.Value).Distinct().ToArray();
        if (replyIds.Length > 0)
        {
            await using var q = Cmd("""
                select m.id, m.sender_id, m.body_enc, m.kind, m.deleted_at is not null, m.conversation_id,
                       (select count(*) from chat_attachments a where a.message_id = m.id)::int,
                       (select count(*) from chat_attachments a where a.message_id = m.id and a.kind = 'image')::int
                from chat_messages m where m.id = any(@ids)
                """, c, t);
            q.Parameters.AddWithValue("ids", replyIds);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var deleted = r.GetBoolean(4);
                var text = deleted ? "" : crypto.Decrypt(org, r.GetGuid(5), (byte[])r[2]);
                replies[r.GetInt64(0)] = new(r.GetInt64(0), r.GetGuid(1), Snippet(text), deleted, r.GetString(3), deleted ? 0 : r.GetInt32(6), deleted ? 0 : r.GetInt32(7));
            }
        }

        var atts = new Dictionary<long, List<AttachmentView>>();
        var reacts = new Dictionary<long, List<ReactionView>>();
        var polls = new Dictionary<long, PollView>();
        if (ids.Length > 0)
        {
            await using (var q = Cmd("""
                select id, message_id, kind, name_enc, content_type, size, width, height, thumb_key is not null, conversation_id
                from chat_attachments where message_id = any(@ids) order by message_id, position
                """, c, t))
            {
                q.Parameters.AddWithValue("ids", ids);
                await using var r = await q.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    var mid = r.GetInt64(1);
                    if (!atts.TryGetValue(mid, out var l)) atts[mid] = l = [];
                    l.Add(new(r.GetGuid(0), r.GetString(2), crypto.Decrypt(org, r.GetGuid(9), (byte[])r[3]), r.GetString(4), r.GetInt64(5),
                        r.IsDBNull(6) ? null : r.GetInt32(6), r.IsDBNull(7) ? null : r.GetInt32(7), r.GetBoolean(8)));
                }
            }
            foreach (var (mid, list) in await LoadReactions(c, t, ids, ct)) reacts[mid] = list;
            var pollIds = rows.Where(r => r.Kind == "poll" && !r.Deleted).Select(r => r.Id).ToArray();
            if (pollIds.Length > 0)
                foreach (var (mid, pv) in await LoadPolls(c, t, org, viewer, pollIds, ct)) polls[mid] = pv;
        }

        return rows.Select(r => new MessageView(r.Id, r.ConversationId, r.SenderId, r.Deleted ? "" : crypto.Decrypt(org, r.ConversationId, r.BodyEnc),
            r.ReplyTo, r.CreatedAt, r.EditedAt, r.Deleted, r.Kind,
            r.ReplyTo is { } rt && !r.Deleted ? replies.GetValueOrDefault(rt) : null,
            atts.GetValueOrDefault(r.Id) ?? [], reacts.GetValueOrDefault(r.Id) ?? [], polls.GetValueOrDefault(r.Id))).ToList();
    }

    internal static string Snippet(string text)
    {
        var one = string.Join(' ', text.Split(['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
        if (one.Length <= 120) return one;
        var cut = 119;
        if (char.IsHighSurrogate(one[cut - 1])) cut--; // surrogat juftini bo'lmaslik
        return one[..cut] + "…";
    }

    private static async Task<Dictionary<long, List<ReactionView>>> LoadReactions(NpgsqlConnection c, NpgsqlTransaction t, long[] ids, CancellationToken ct)
    {
        var res = new Dictionary<long, List<ReactionView>>();
        await using var q = Cmd("select message_id, emoji, user_id from chat_reactions where message_id = any(@ids) order by message_id, created_at, user_id", c, t);
        q.Parameters.AddWithValue("ids", ids);
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var mid = r.GetInt64(0);
            if (!res.TryGetValue(mid, out var l)) res[mid] = l = [];
            var emoji = r.GetString(1);
            var rv = l.FirstOrDefault(x => x.Emoji == emoji);
            if (rv is null) l.Add(rv = new(emoji, []));
            rv.UserIds.Add(r.GetGuid(2));
        }
        return res;
    }

    private async Task<Dictionary<long, PollView>> LoadPolls(NpgsqlConnection c, NpgsqlTransaction t, Guid org, Guid viewer, long[] ids, CancellationToken ct)
    {
        var meta = new Dictionary<long, (string Kind, bool Anon, bool Multi, int? Correct, byte[]? Expl, int Count, DateTimeOffset? ClosesAt, bool Closed, Guid Conv, Guid By)>();
        await using (var q = Cmd("""
            select message_id, kind, anonymous, multiple, correct_option, explanation_enc, option_count, closes_at, chat_poll_is_closed(p), conversation_id, created_by
            from chat_polls p where message_id = any(@ids)
            """, c, t))
        {
            q.Parameters.AddWithValue("ids", ids);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                meta[r.GetInt64(0)] = (r.GetString(1), r.GetBoolean(2), r.GetBoolean(3), r.IsDBNull(4) ? null : r.GetInt16(4), r.IsDBNull(5) ? null : (byte[])r[5],
                    r.GetInt16(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7), r.GetBoolean(8), r.GetGuid(9), r.GetGuid(10));
        }
        if (meta.Count == 0) return [];
        var pids = meta.Keys.ToArray();
        var texts = new Dictionary<(long, int), string>();
        await using (var q = Cmd("select message_id, idx, text_enc from chat_poll_options where message_id = any(@ids)", c, t))
        {
            q.Parameters.AddWithValue("ids", pids);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) { var mid = r.GetInt64(0); texts[(mid, r.GetInt16(1))] = crypto.Decrypt(org, meta[mid].Conv, (byte[])r[2]); }
        }
        var counts = new Dictionary<(long, int), int>(); var total = new Dictionary<long, int>();
        await using (var q = Cmd("select message_id, option_idx, votes, voters from chat_poll_counts(@ids)", c, t))
        {
            q.Parameters.AddWithValue("ids", pids);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) { counts[(r.GetInt64(0), r.GetInt16(1))] = (int)r.GetInt64(2); total[r.GetInt64(0)] = (int)r.GetInt64(3); }
        }
        // O'z ovozlarim — voter kaliti bilan (anonimda ham); boshqalarniki — RLS faqat anonim bo'lmagan so'rovnomalarnikini beradi
        var myVotes = new List<(long Msg, int Opt)>();
        if (viewer != Guid.Empty)
        {
            await using var q = Cmd("select message_id, option_idx from chat_poll_mine(@ids, @vs)", c, t);
            q.Parameters.AddWithValue("ids", pids);
            q.Parameters.AddWithValue("vs", pids.Select(id => crypto.Voter(org, id, viewer)).ToArray());
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) myVotes.Add((r.GetInt64(0), r.GetInt16(1)));
        }
        var votes = new List<(long Msg, int Opt, Guid User)>();
        await using (var q = Cmd("select message_id, option_idx, user_id from chat_poll_votes where message_id = any(@ids) and user_id is not null order by created_at, user_id", c, t))
        {
            q.Parameters.AddWithValue("ids", pids);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) votes.Add((r.GetInt64(0), r.GetInt16(1), r.GetGuid(2)));
        }
        var res = new Dictionary<long, PollView>();
        foreach (var (mid, m) in meta)
        {
            var mine = myVotes.Where(v => v.Msg == mid).Select(v => v.Opt).Distinct().Order().ToList();
            // Natija (son, kim, to'g'ri javob, izoh) faqat ovoz bergan yoki yopilgan so'rovnomada ochiladi — muallif ham avval ovoz beradi (UAT AA20)
            var reveal = m.Closed || mine.Count > 0;
            var options = Enumerable.Range(0, m.Count).Select(i => new PollOptionView(texts.GetValueOrDefault((mid, i)) ?? "",
                reveal ? counts.GetValueOrDefault((mid, i)) : null,
                reveal && !m.Anon ? votes.Where(v => v.Msg == mid && v.Opt == i).Select(v => v.User).ToList() : null)).ToList();
            res[mid] = new(m.Kind, m.Anon, m.Multi, options, reveal ? total.GetValueOrDefault(mid) : null, mine,
                reveal ? m.Correct : null, reveal && m.Expl is not null ? crypto.Decrypt(org, m.Conv, m.Expl) : null, m.ClosesAt, m.Closed);
        }
        return res;
    }

    private async Task<MessageView?> One(NpgsqlConnection c, NpgsqlTransaction t, Guid org, Guid viewer, long id, CancellationToken ct)
    {
        MessageRow? row = null;
        await using (var q = Cmd($"select {MessageRow.Columns} from chat_messages m where m.id = @i", c, t))
        {
            q.Parameters.AddWithValue("i", id);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) row = MessageRow.Read(r);
        }
        return row is null ? null : (await Hydrate(c, t, org, viewer, [row], ct))[0];
    }

    // ---------- xabarlar ----------
    private static async Task<bool> IsMember(NpgsqlConnection c, NpgsqlTransaction t, Guid conv, Guid me, CancellationToken ct)
    {
        await using var q = Cmd("select chat_is_member(@c,@u)", c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    public async Task<List<MessageView>?> Messages(Guid org, Guid me, Guid conv, long? before, int limit, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        var rows = new List<MessageRow>();
        await using (var q = Cmd($"select {MessageRow.Columns} from chat_messages m where m.conversation_id = @c and (@b::bigint is null or m.id < @b) order by m.id desc limit @l", c, t))
        {
            q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("b", (object?)before ?? DBNull.Value); q.Parameters.AddWithValue("l", limit);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add(MessageRow.Read(r));
        }
        rows.Reverse(); // vaqt tartibida (eskidan yangiga)
        return await Hydrate(c, t, org, me, rows, ct);
    }

    private static async Task<(long Id, DateTimeOffset At)> InsertMessage(NpgsqlConnection c, NpgsqlTransaction t, Guid org, Guid me, Guid conv, byte[] bodyEnc, long? replyTo, string kind, CancellationToken ct)
    {
        long id; DateTimeOffset at;
        await using (var q = Cmd("""
            insert into chat_messages(org_id, conversation_id, sender_id, body_enc, reply_to, kind)
            select @o, @c, @u, @b, (select id from chat_messages where id = @r and conversation_id = @c), @k
            returning id, created_at
            """, c, t))
        {
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
            q.Parameters.AddWithValue("b", bodyEnc); q.Parameters.AddWithValue("r", (object?)replyTo ?? DBNull.Value); q.Parameters.AddWithValue("k", kind);
            await using var r = await q.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            id = r.GetInt64(0); at = r.GetFieldValue<DateTimeOffset>(1);
        }
        await using (var u = Cmd("update chat_conversations set last_message_at = @t where id = @c", c, t))
        { u.Parameters.AddWithValue("t", at); u.Parameters.AddWithValue("c", conv); await u.ExecuteNonQueryAsync(ct); }
        // Yozgan odam suhbatni shu joygacha o'qigan hisoblanadi: o'z javobidan oldingi xabarlar "o'qilmagan" bo'lib qolmaydi
        await using (var rd = Cmd("update chat_members set last_read_message_id = greatest(last_read_message_id, @m) where conversation_id = @c and user_id = @u", c, t))
        { rd.Parameters.AddWithValue("m", id); rd.Parameters.AddWithValue("c", conv); rd.Parameters.AddWithValue("u", me); await rd.ExecuteNonQueryAsync(ct); }
        return (id, at);
    }

    /// <summary>Xabarni (va yuklangan biriktirmalarni) saqlaydi. Natija: yuboruvchi ko'rinishi, WS uchun neytral ko'rinish, oluvchilar.</summary>
    public async Task<(ChatError Error, MessageView? Message, List<Guid> Recipients)> Send(Guid org, Guid me, Guid conv, string body, long? replyTo, IReadOnlyList<Guid> attachmentIds, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return (ChatError.NotFound, null, []);
        var (id, _) = await InsertMessage(c, t, org, me, conv, crypto.Encrypt(org, conv, body), replyTo, "text", ct);
        if (attachmentIds.Count > 0)
        {
            // Faqat o'zim shu suhbatga yuklagan, hali yuborilmagan fayllar; tartib — so'rovdagidek
            await using var q = Cmd("""
                update chat_attachments set message_id = @m, position = (array_position(@ids, id) - 1)::smallint
                where id = any(@ids) and uploader_id = @u and conversation_id = @c and message_id is null
                """, c, t);
            q.Parameters.AddWithValue("m", id); q.Parameters.AddWithValue("ids", attachmentIds.ToArray());
            q.Parameters.AddWithValue("u", me); q.Parameters.AddWithValue("c", conv);
            if (await q.ExecuteNonQueryAsync(ct) != attachmentIds.Count) return (ChatError.BadAttachment, null, []); // tranzaksiya bekor (commit yo'q)
        }
        var recipients = await Recipients(c, t, conv, ct);
        var view = await One(c, t, org, me, id, ct);
        await t.CommitAsync(ct);
        return (ChatError.None, view, recipients);
    }

    public async Task<(ChatError Error, MessageView? Message, List<Guid> Recipients)> Edit(Guid org, Guid me, long messageId, string body, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid conv; string kind; int files;
        await using (var q = Cmd("""
            select m.conversation_id, m.kind, (select count(*) from chat_attachments a where a.message_id = m.id)::int
            from chat_messages m where m.id=@i and m.sender_id=@u and m.deleted_at is null
            """, c, t))
        {
            q.Parameters.AddWithValue("i", messageId); q.Parameters.AddWithValue("u", me);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (ChatError.NotFound, null, []);
            conv = r.GetGuid(0); kind = r.GetString(1); files = r.GetInt32(2);
        }
        if (kind != "text" || (body.Length == 0 && files == 0)) return (ChatError.Invalid, null, []);
        await using (var u = Cmd("update chat_messages set body_enc=@b, edited_at=now() where id=@i and sender_id=@u", c, t))
        { u.Parameters.AddWithValue("b", crypto.Encrypt(org, conv, body)); u.Parameters.AddWithValue("i", messageId); u.Parameters.AddWithValue("u", me); await u.ExecuteNonQueryAsync(ct); }
        var recipients = await Recipients(c, t, conv, ct);
        var view = await One(c, t, org, me, messageId, ct);
        await t.CommitAsync(ct);
        return (ChatError.None, view, recipients);
    }

    /// <summary>Xabarni o'chiradi (matn, reaksiya, so'rovnoma, biriktirmalar). Saqlashdan o'chirilishi kerak bo'lgan fayl kalitlari qaytariladi.</summary>
    public async Task<(Guid? Conversation, List<Guid> Recipients, List<string> FileKeys)> Delete(Guid org, Guid me, long messageId, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid? conv;
        await using (var q = Cmd("select conversation_id from chat_messages where id=@i and sender_id=@u and deleted_at is null", c, t))
        { q.Parameters.AddWithValue("i", messageId); q.Parameters.AddWithValue("u", me); conv = (Guid?)await q.ExecuteScalarAsync(ct); }
        if (conv is null) return (null, [], []);
        var keys = new List<string>();
        await using (var q = Cmd("select storage_key, thumb_key from chat_message_purge(@i)", c, t))
        {
            q.Parameters.AddWithValue("i", messageId);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) { keys.Add(r.GetString(0)); if (!r.IsDBNull(1)) keys.Add(r.GetString(1)); }
        }
        // Matn bazadan ham o'chiriladi (shifrlangan bo'sh qiymat bilan almashtiriladi)
        await using (var u = Cmd("update chat_messages set deleted_at=now(), body_enc=@b where id=@i and sender_id=@u", c, t))
        { u.Parameters.AddWithValue("b", crypto.Encrypt(org, conv.Value, "")); u.Parameters.AddWithValue("i", messageId); u.Parameters.AddWithValue("u", me); await u.ExecuteNonQueryAsync(ct); }
        var recipients = await Recipients(c, t, conv.Value, ct);
        await t.CommitAsync(ct);
        return (conv, recipients, keys);
    }

    // ---------- reaksiyalar ----------
    public const int MaxReactionsPerUser = 10;

    public async Task<(ChatError Error, Guid Conversation, List<ReactionView> Reactions, List<Guid> Recipients)> React(Guid org, Guid me, long messageId, string emoji, bool active, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid conv;
        await using (var q = Cmd("select conversation_id from chat_messages where id=@i and deleted_at is null", c, t))
        {
            q.Parameters.AddWithValue("i", messageId);
            if (await q.ExecuteScalarAsync(ct) is not Guid g) return (ChatError.NotFound, default, [], []);
            conv = g;
        }
        if (active)
        {
            // Bir foydalanuvchining bir xabardagi reaksiyalari ketma-ket: chegara (10 ta) parallel so'rovlarda ham buzilmaydi
            await using (var l = Cmd("select pg_advisory_xact_lock(hashtextextended(@m::text || ':' || @u::text, 31))", c, t))
            { l.Parameters.AddWithValue("m", messageId); l.Parameters.AddWithValue("u", me); await l.ExecuteNonQueryAsync(ct); }
            await using var q = Cmd("""
                insert into chat_reactions(message_id, user_id, emoji, org_id, conversation_id)
                select @m, @u, @e, @o, @c where (select count(*) from chat_reactions where message_id = @m and user_id = @u) < @max
                on conflict do nothing
                """, c, t);
            q.Parameters.AddWithValue("m", messageId); q.Parameters.AddWithValue("u", me); q.Parameters.AddWithValue("e", emoji);
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("max", MaxReactionsPerUser);
            if (await q.ExecuteNonQueryAsync(ct) == 0)
            {
                await using var ex = Cmd("select exists(select 1 from chat_reactions where message_id=@m and user_id=@u and emoji=@e)", c, t);
                ex.Parameters.AddWithValue("m", messageId); ex.Parameters.AddWithValue("u", me); ex.Parameters.AddWithValue("e", emoji);
                if (!(bool)(await ex.ExecuteScalarAsync(ct))!) return (ChatError.TooMany, conv, [], []);
            }
        }
        else
        {
            await using var q = Cmd("delete from chat_reactions where message_id=@m and user_id=@u and emoji=@e", c, t);
            q.Parameters.AddWithValue("m", messageId); q.Parameters.AddWithValue("u", me); q.Parameters.AddWithValue("e", emoji);
            await q.ExecuteNonQueryAsync(ct);
        }
        var list = (await LoadReactions(c, t, [messageId], ct)).GetValueOrDefault(messageId) ?? [];
        var recipients = await Recipients(c, t, conv, ct);
        await t.CommitAsync(ct);
        return (ChatError.None, conv, list, recipients);
    }

    // ---------- so'rovnoma / viktorina ----------
    public sealed record NewPoll(string Question, IReadOnlyList<string> Options, string Kind, bool Anonymous, bool Multiple, int? CorrectOption, string? Explanation, DateTimeOffset? ClosesAt);

    public async Task<(ChatError Error, MessageView? Message, MessageView? Neutral, List<Guid> Recipients)> CreatePoll(Guid org, Guid me, Guid conv, NewPoll p, long? replyTo, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return (ChatError.NotFound, null, null, []);
        var (id, _) = await InsertMessage(c, t, org, me, conv, crypto.Encrypt(org, conv, p.Question), replyTo, "poll", ct);
        await using (var q = Cmd("""
            insert into chat_polls(message_id, org_id, conversation_id, kind, anonymous, multiple, correct_option, explanation_enc, option_count, closes_at, created_by)
            values (@m, @o, @c, @k, @a, @mu, @co, @ex, @n, @cl, @u)
            """, c, t))
        {
            q.Parameters.AddWithValue("m", id); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("c", conv);
            q.Parameters.AddWithValue("k", p.Kind); q.Parameters.AddWithValue("a", p.Anonymous); q.Parameters.AddWithValue("mu", p.Multiple);
            q.Parameters.AddWithValue("co", p.CorrectOption is { } co ? (short)co : DBNull.Value);
            q.Parameters.AddWithValue("ex", p.Explanation is { Length: > 0 } ex ? crypto.Encrypt(org, conv, ex) : DBNull.Value);
            q.Parameters.AddWithValue("n", (short)p.Options.Count); q.Parameters.AddWithValue("cl", (object?)p.ClosesAt ?? DBNull.Value);
            q.Parameters.AddWithValue("u", me);
            await q.ExecuteNonQueryAsync(ct);
        }
        for (var i = 0; i < p.Options.Count; i++)
        {
            await using var q = Cmd("insert into chat_poll_options(message_id, idx, org_id, text_enc) values (@m, @i, @o, @x)", c, t);
            q.Parameters.AddWithValue("m", id); q.Parameters.AddWithValue("i", (short)i); q.Parameters.AddWithValue("o", org);
            q.Parameters.AddWithValue("x", crypto.Encrypt(org, conv, p.Options[i]));
            await q.ExecuteNonQueryAsync(ct);
        }
        var recipients = await Recipients(c, t, conv, ct);
        var mine = await One(c, t, org, me, id, ct);
        var neutral = await One(c, t, org, Guid.Empty, id, ct);
        await t.CommitAsync(ct);
        return (ChatError.None, mine, neutral, recipients);
    }

    public async Task<(ChatError Error, PollView? Poll, Guid Conversation, List<Guid> Recipients)> Vote(Guid org, Guid me, long messageId, IReadOnlyList<int> options, CancellationToken ct)
        => await PollAction(org, me, messageId, "select chat_poll_vote(@m, @x, @v)", q =>
        {
            q.Parameters.AddWithValue("x", options.Select(o => (short)Math.Clamp(o, -1, 99)).ToArray());
            q.Parameters.AddWithValue("v", crypto.Voter(org, messageId, me));
        }, ct);

    public async Task<(ChatError Error, PollView? Poll, Guid Conversation, List<Guid> Recipients)> ClosePoll(Guid org, Guid me, long messageId, CancellationToken ct)
        => await PollAction(org, me, messageId, "select chat_poll_close(@m)", null, ct);

    public async Task<(ChatError Error, PollView? Poll, Guid Conversation, List<Guid> Recipients)> GetPoll(Guid org, Guid me, long messageId, CancellationToken ct)
        => await PollAction(org, me, messageId, null, null, ct);

    private async Task<(ChatError, PollView?, Guid, List<Guid>)> PollAction(Guid org, Guid me, long messageId, string? sql, Action<NpgsqlCommand>? bind, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid conv;
        await using (var q = Cmd("select p.conversation_id from chat_polls p join chat_messages m on m.id = p.message_id where p.message_id=@m and m.deleted_at is null", c, t))
        {
            q.Parameters.AddWithValue("m", messageId);
            if (await q.ExecuteScalarAsync(ct) is not Guid g) return (ChatError.NotFound, null, default, []);
            conv = g;
        }
        if (sql is not null)
        {
            try
            {
                await using var q = Cmd(sql, c, t);
                q.Parameters.AddWithValue("m", messageId); bind?.Invoke(q);
                await q.ExecuteNonQueryAsync(ct);
            }
            catch (PostgresException e) when (e.SqlState is "P0002" or "42501" or "55000" or "23505" or "22023")
            {
                return (e.SqlState switch
                {
                    "P0002" => ChatError.NotFound,
                    "42501" => ChatError.Forbidden,
                    "55000" => ChatError.Closed,
                    "23505" => ChatError.AlreadyVoted,
                    _ => ChatError.Invalid,
                }, null, conv, []);
            }
        }
        var poll = (await LoadPolls(c, t, org, me, [messageId], ct)).GetValueOrDefault(messageId);
        var recipients = sql is null ? [] : await Recipients(c, t, conv, ct);
        await t.CommitAsync(ct);
        return (ChatError.None, poll, conv, recipients);
    }

    // ---------- biriktirmalar ----------
    public sealed record NewAttachment(Guid Id, string Kind, string Name, string ContentType, long Size, int? Width, int? Height, string StorageKey, string? ThumbKey, long? ThumbSize);
    public sealed record AttachmentFile(Guid ConversationId, string Kind, string Name, string ContentType, long Size, string StorageKey, string? ThumbKey);

    /// <summary>Joriy korxona egallagan joy: hujjatlar + chat fayllari (kvota uchun; DocumentFiles.UsedBytes bilan bir xil hisob).</summary>
    private const string UsedSql = "select coalesce(sum(size), 0)::bigint + chat_storage_used() from documents where storage_key is not null and deleted_at is null";

    public async Task<long> StorageUsed(Guid org, Guid me, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd(UsedSql, c, t);
        return (long)(await q.ExecuteScalarAsync(ct))!;
    }

    /// <summary>A'zo bo'lmasa — null; aks holda shu suhbatdagi yuborilmagan fayllarim soni.</summary>
    public async Task<int?> PendingCount(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        await using var q = Cmd("select count(*)::int from chat_attachments where conversation_id = @c and uploader_id = @u and message_id is null", c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
        return (int)(await q.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Yuklangan (hali yuborilmagan) faylni yozadi. Korxona qulfi ostida (Hujjatlar bilan bir xil) kvota va kutayotganlar soni qayta tekshiriladi;
    /// a'zolik RLS bilan ham tekshiriladi.</summary>
    public async Task<ChatError> AddAttachment(Guid org, Guid me, Guid conv, NewAttachment a, long? quotaBytes, int maxPending, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return ChatError.NotFound;
        await using (var l = Cmd("select pg_advisory_xact_lock(hashtextextended(@o::text, 29))", c, t))
        { l.Parameters.AddWithValue("o", org.ToString()); await l.ExecuteNonQueryAsync(ct); }
        if (quotaBytes is { } qb)
        {
            await using var u = Cmd(UsedSql, c, t);
            if ((long)(await u.ExecuteScalarAsync(ct))! + a.Size + (a.ThumbSize ?? 0) > qb) return ChatError.Quota;
        }
        await using (var pq = Cmd("select count(*)::int from chat_attachments where conversation_id = @c and uploader_id = @u and message_id is null", c, t))
        {
            pq.Parameters.AddWithValue("c", conv); pq.Parameters.AddWithValue("u", me);
            if ((int)(await pq.ExecuteScalarAsync(ct))! >= maxPending) return ChatError.TooMany;
        }
        await using (var q = Cmd("""
            insert into chat_attachments(id, org_id, conversation_id, uploader_id, kind, name_enc, content_type, size, width, height, storage_key, thumb_key, thumb_size)
            values (@id, @o, @c, @u, @k, @n, @ct, @s, @w, @h, @key, @tk, @ts)
            """, c, t))
        {
            q.Parameters.AddWithValue("id", a.Id); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
            q.Parameters.AddWithValue("k", a.Kind); q.Parameters.AddWithValue("n", crypto.Encrypt(org, conv, a.Name)); q.Parameters.AddWithValue("ct", a.ContentType);
            q.Parameters.AddWithValue("s", a.Size); q.Parameters.AddWithValue("w", (object?)a.Width ?? DBNull.Value); q.Parameters.AddWithValue("h", (object?)a.Height ?? DBNull.Value);
            q.Parameters.AddWithValue("key", a.StorageKey); q.Parameters.AddWithValue("tk", (object?)a.ThumbKey ?? DBNull.Value);
            q.Parameters.AddWithValue("ts", (object?)a.ThumbSize ?? DBNull.Value);
            await q.ExecuteNonQueryAsync(ct);
        }
        await t.CommitAsync(ct);
        return ChatError.None;
    }

    /// <summary>Faylni olish uchun: faqat suhbat a'zosi (yuborilmagan bo'lsa — faqat yuklovchi), xabari o'chirilmagan. RLS majburlaydi.</summary>
    public async Task<AttachmentFile?> GetAttachment(Guid org, Guid me, Guid id, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("""
            select a.conversation_id, a.kind, a.name_enc, a.content_type, a.size, a.storage_key, a.thumb_key
            from chat_attachments a left join chat_messages m on m.id = a.message_id
            where a.id = @id and (a.message_id is null or m.deleted_at is null)
            """, c, t);
        q.Parameters.AddWithValue("id", id);
        await using var r = await q.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var conv = r.GetGuid(0);
        return new(conv, r.GetString(1), crypto.Decrypt(org, conv, (byte[])r[2]), r.GetString(3), r.GetInt64(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6));
    }

    /// <summary>Yuborilmagan o'z faylini bekor qilish. Saqlashdan o'chiriladigan kalitlar qaytadi (topilmasa null).</summary>
    public async Task<List<string>?> DeletePending(Guid org, Guid me, Guid id, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("delete from chat_attachments where id = @id and uploader_id = @u and message_id is null returning storage_key, thumb_key", c, t);
        q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("u", me);
        var keys = new List<string>();
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            keys.Add(r.GetString(0)); if (!r.IsDBNull(1)) keys.Add(r.GetString(1));
        }
        await t.CommitAsync(ct);
        return keys;
    }

    /// <summary>Fon tozalovchisi: muddati o'tgan yuborilmagan fayllar (barcha korxonalar).</summary>
    public async Task<List<string>> SweepPending(TimeSpan olderThan, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select storage_key, thumb_key from chat_sweep_pending(@i)", c);
        q.Parameters.AddWithValue("i", olderThan);
        var keys = new List<string>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) { keys.Add(r.GetString(0)); if (!r.IsDBNull(1)) keys.Add(r.GetString(1)); }
        return keys;
    }

    // ---------- umumiy ----------
    private static async Task<List<Guid>> Recipients(NpgsqlConnection c, NpgsqlTransaction t, Guid conv, CancellationToken ct)
    {
        var l = new List<Guid>();
        await using var q = Cmd("select chat_member_ids(@c)", c, t);
        q.Parameters.AddWithValue("c", conv);
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add(r.GetGuid(0));
        return l;
    }

    public async Task<bool> MarkRead(Guid org, Guid me, Guid conv, long upTo, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("update chat_members set last_read_message_id = greatest(last_read_message_id, @m) where conversation_id=@c and user_id=@u", c, t);
        q.Parameters.AddWithValue("m", upTo); q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
        var ok = await q.ExecuteNonQueryAsync(ct) > 0;
        await t.CommitAsync(ct);
        return ok;
    }

    public async Task<List<Guid>?> MemberIds(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        return await Recipients(c, t, conv, ct);
    }
}

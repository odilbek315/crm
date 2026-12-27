using Crm.Infrastructure;
using Crm.SharedKernel;
using Npgsql;

namespace Crm.Modules.Chat;

public sealed record MemberInfo(Guid UserId, string Name, string Role, long LastRead);
public sealed record MessageView(long Id, Guid ConversationId, Guid SenderId, string Body, long? ReplyTo, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool Deleted);
/// <param name="FormerPeer">Shaxsiy suhbatning ikkinchi tomoni korxonadan chiqqan bo'lsa — uning ismi (suhbat faqat tarix); aks holda null.</param>
public sealed record ConversationView(Guid Id, string Kind, string? Title, DateTimeOffset? LastMessageAt, int Unread, MessageView? Last, List<MemberInfo> Members, string? FormerPeer = null);
public enum ChatError { None, NotMember, NotFound, Forbidden }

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
        var lastByConv = new Dictionary<Guid, MessageView>();
        await using (var q = Cmd("""
            select distinct on (m.conversation_id) m.id, m.conversation_id, m.sender_id, m.body_enc, m.reply_to, m.created_at, m.edited_at, m.deleted_at is not null
            from chat_messages m order by m.conversation_id, m.id desc
            """, c, t))
        {
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) { var mv = ReadMessage(r, org); lastByConv[mv.ConversationId] = mv; }
        }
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

    private MessageView ReadMessage(NpgsqlDataReader r, Guid org)
    {
        var conv = r.GetGuid(1);
        var deleted = r.GetBoolean(7);
        return new(r.GetInt64(0), conv, r.GetGuid(2), deleted ? "" : crypto.Decrypt(org, conv, (byte[])r[3]),
            r.IsDBNull(4) ? null : r.GetInt64(4), r.GetFieldValue<DateTimeOffset>(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6), deleted);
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
        await using var q = Cmd("""
            select id, conversation_id, sender_id, body_enc, reply_to, created_at, edited_at, deleted_at is not null
            from chat_messages where conversation_id = @c and (@b::bigint is null or id < @b) order by id desc limit @l
            """, c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("b", (object?)before ?? DBNull.Value); q.Parameters.AddWithValue("l", limit);
        var list = new List<MessageView>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadMessage(r, org));
        list.Reverse(); // vaqt tartibida (eskidan yangiga)
        return list;
    }

    /// <summary>Xabarni saqlaydi va yetkazilishi kerak bo'lgan a'zolar ro'yxatini qaytaradi. A'zo bo'lmasa null.</summary>
    public async Task<(MessageView Message, List<Guid> Recipients)?> Send(Guid org, Guid me, Guid conv, string body, long? replyTo, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        long id; DateTimeOffset at;
        await using (var q = Cmd("""
            insert into chat_messages(org_id, conversation_id, sender_id, body_enc, reply_to)
            select @o, @c, @u, @b, (select id from chat_messages where id = @r and conversation_id = @c)
            returning id, created_at
            """, c, t))
        {
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
            q.Parameters.AddWithValue("b", crypto.Encrypt(org, conv, body)); q.Parameters.AddWithValue("r", (object?)replyTo ?? DBNull.Value);
            await using var r = await q.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            id = r.GetInt64(0); at = r.GetFieldValue<DateTimeOffset>(1);
        }
        await using (var u = Cmd("update chat_conversations set last_message_at = @t where id = @c", c, t))
        { u.Parameters.AddWithValue("t", at); u.Parameters.AddWithValue("c", conv); await u.ExecuteNonQueryAsync(ct); }
        var recipients = new List<Guid>();
        await using (var q = Cmd("select chat_member_ids(@c)", c, t))
        {
            q.Parameters.AddWithValue("c", conv);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) recipients.Add(r.GetGuid(0));
        }
        await t.CommitAsync(ct);
        return (new MessageView(id, conv, me, body, replyTo, at, null, false), recipients);
    }

    public async Task<(MessageView? Message, List<Guid> Recipients)> Edit(Guid org, Guid me, long messageId, string body, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid conv;
        await using (var q = Cmd("select conversation_id from chat_messages where id=@i and sender_id=@u and deleted_at is null", c, t))
        { q.Parameters.AddWithValue("i", messageId); q.Parameters.AddWithValue("u", me); var v = await q.ExecuteScalarAsync(ct); if (v is null) return (null, []); conv = (Guid)v; }
        await using (var u = Cmd("update chat_messages set body_enc=@b, edited_at=now() where id=@i and sender_id=@u", c, t))
        { u.Parameters.AddWithValue("b", crypto.Encrypt(org, conv, body)); u.Parameters.AddWithValue("i", messageId); u.Parameters.AddWithValue("u", me); await u.ExecuteNonQueryAsync(ct); }
        var recipients = await Recipients(c, t, conv, ct);
        await t.CommitAsync(ct);
        return (new MessageView(messageId, conv, me, body, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, false), recipients);
    }

    public async Task<(Guid? Conversation, List<Guid> Recipients)> Delete(Guid org, Guid me, long messageId, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid? conv;
        await using (var q = Cmd("select conversation_id from chat_messages where id=@i and sender_id=@u and deleted_at is null", c, t))
        { q.Parameters.AddWithValue("i", messageId); q.Parameters.AddWithValue("u", me); conv = (Guid?)await q.ExecuteScalarAsync(ct); }
        if (conv is null) return (null, []);
        // Matn bazadan ham o'chiriladi (shifrlangan bo'sh qiymat bilan almashtiriladi)
        await using (var u = Cmd("update chat_messages set deleted_at=now(), body_enc=@b where id=@i and sender_id=@u", c, t))
        { u.Parameters.AddWithValue("b", crypto.Encrypt(org, conv.Value, "")); u.Parameters.AddWithValue("i", messageId); u.Parameters.AddWithValue("u", me); await u.ExecuteNonQueryAsync(ct); }
        var recipients = await Recipients(c, t, conv.Value, ct);
        await t.CommitAsync(ct);
        return (conv, recipients);
    }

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

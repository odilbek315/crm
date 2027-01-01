using System.Security.Cryptography;
using Npgsql;

namespace Crm.Modules.Chat;

/// <summary>Guruh amali natijasi: tizim xabarlari (yuborish uchun), amaldan keyingi a'zolar va xabar olishi kerak bo'lganlar (chiqarilganlar ham).</summary>
public sealed record GroupChange(ChatError Error, List<MessageView> System, List<Guid> Members, List<Guid> Notify)
{
    public static GroupChange Fail(ChatError e) => new(e, [], [], []);
}

public sealed record MediaItem(long MessageId, Guid SenderId, DateTimeOffset CreatedAt, AttachmentView Attachment);
public sealed record PinView(MessageView Message, Guid PinnedBy, DateTimeOffset PinnedAt);
public sealed record InvitePreview(Guid Id, string Title, int Members, bool IsMember, long? PhotoV);

/// <summary>Guruhni boshqarish. Har bir qoida bazada (security definer funksiyalar, V0040) majburlanadi; bu yerda — chaqiruv, tizim xabari, xabarnoma.</summary>
public sealed partial class ChatStore
{
    /// <summary>"Doimiy ovozsiz" (bazada infinity o'rniga — Npgsql sanalari bilan xavfsiz).</summary>
    public static readonly DateTimeOffset MutedForever = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
    public const int MaxPins = 10;

    private static ChatError MapPg(PostgresException e) => e.SqlState switch
    {
        "42501" => ChatError.Forbidden,
        "P0002" => ChatError.NotFound,
        "55000" => ChatError.Archived,
        "55007" => ChatError.Former,
        "23514" => ChatError.LastAdmin,
        "54000" => ChatError.TooMany,
        "22023" or "55006" => ChatError.Invalid,
        _ => throw e,
    };

    /// <summary>Tizim xabari: matn — shifrlangan JSON. Yuboruvchi — amalni bajargan a'zo (u hali a'zo bo'lishi kerak).</summary>
    private async Task<MessageView> SystemMessage(NpgsqlConnection c, NpgsqlTransaction t, Guid org, Guid me, Guid conv, SystemEvent e, CancellationToken ct)
    {
        var (id, _) = await InsertMessage(c, t, org, me, conv, crypto.Encrypt(org, conv, e.ToJson()), null, "system", ct);
        return (await One(c, t, org, me, id, ct))!;
    }

    /// <summary>Ochiq tranzaksiyada amal; PostgreSQL xatolari ChatError ga aylanadi. Muvaffaqiyatda — commit.</summary>
    private async Task<GroupChange> Change(Guid org, Guid me, Guid conv,
        Func<NpgsqlConnection, NpgsqlTransaction, List<MessageView>, Task<ChatError>> body, CancellationToken ct, IEnumerable<Guid>? alsoNotify = null)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return GroupChange.Fail(ChatError.NotFound);
        var before = await Recipients(c, t, conv, ct);
        var sys = new List<MessageView>();
        ChatError err;
        try { err = await body(c, t, sys); }
        catch (PostgresException e) { return GroupChange.Fail(MapPg(e)); }
        if (err != ChatError.None) return GroupChange.Fail(err);
        // O'zi chiqqan bo'lsa jadvalni endi ko'ra olmaydi — qolganlar: oldingilar, o'zidan tashqari
        var after = await IsMember(c, t, conv, me, ct) ? await RecipientsAny(c, t, conv, ct) : [.. before.Where(u => u != me)];
        await t.CommitAsync(ct);
        return new(ChatError.None, sys, after, [.. before.Union(after).Union(alsoNotify ?? [])]);
    }

    /// <summary>A'zolar ro'yxati (o'zi a'zo bo'lmasa ham — chiqqandan keyin bo'sh ro'yxat emas, xatosiz).</summary>
    private static async Task<List<Guid>> RecipientsAny(NpgsqlConnection c, NpgsqlTransaction t, Guid conv, CancellationToken ct)
    {
        var l = new List<Guid>();
        await using var q = Cmd("select user_id from chat_members where conversation_id = @c", c, t);
        q.Parameters.AddWithValue("c", conv);
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add(r.GetGuid(0));
        return l;
    }

    // ---------- a'zolar ----------
    public Task<GroupChange> AddMembers(Guid org, Guid me, Guid conv, IReadOnlyList<Guid> users, CancellationToken ct) => Change(org, me, conv, async (c, t, sys) =>
    {
        await using var q = Cmd("select chat_add_members(@c,@u)", c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", users.Distinct().Where(u => u != me).ToArray());
        var added = (Guid[])(await q.ExecuteScalarAsync(ct))!;
        if (added.Length > 0) sys.Add(await SystemMessage(c, t, org, me, conv, new("added", [.. added]), ct));
        return ChatError.None;
    }, ct);

    /// <summary>Chiqarish (admin) yoki o'zi chiqish. Oxirgi admin chiqsa — eng oldin qo'shilgan a'zo admin bo'ladi (tizim xabarida ko'rsatiladi).</summary>
    public Task<GroupChange> RemoveMember(Guid org, Guid me, Guid conv, Guid user, CancellationToken ct) => Change(org, me, conv, async (c, t, sys) =>
    {
        Guid? next;
        await using (var q = Cmd("select chat_next_admin(@c,@u)", c, t))
        {
            q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", user);
            next = await q.ExecuteScalarAsync(ct) as Guid?;
        }
        // O'zi chiqsa — xabar oldin (keyin u yoza olmaydi); chiqarilsa — keyin (rad etilsa xabar qolmasin, tranzaksiya baribir bir butun)
        if (user == me) sys.Add(await SystemMessage(c, t, org, me, conv, new("left", next is { } n0 ? [n0] : []), ct));
        await using (var q = Cmd("select chat_member_remove(@c,@u)", c, t))
        { q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", user); await q.ExecuteScalarAsync(ct); }
        if (user != me)
        {
            sys.Add(await SystemMessage(c, t, org, me, conv, new("removed", [user]), ct));
            if (next is { } n1) sys.Add(await SystemMessage(c, t, org, me, conv, new("promoted", [n1]), ct));
        }
        return ChatError.None;
    }, ct, [user]);

    public Task<GroupChange> SetRole(Guid org, Guid me, Guid conv, Guid user, bool admin, CancellationToken ct) => Change(org, me, conv, async (c, t, sys) =>
    {
        await using var q = Cmd("select chat_set_role(@c,@u,@r)", c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", user); q.Parameters.AddWithValue("r", admin ? "admin" : "member");
        if ((bool)(await q.ExecuteScalarAsync(ct))!) sys.Add(await SystemMessage(c, t, org, me, conv, new(admin ? "admin" : "unadmin", [user]), ct));
        return ChatError.None;
    }, ct);

    /// <summary>A'zolar soni (o'zi chiqayotgan oxirgi a'zo bo'lsa — guruh butunlay o'chiriladi).</summary>
    public async Task<int?> MemberCount(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        return (await Recipients(c, t, conv, ct)).Count;
    }

    // ---------- ma'lumot, sozlamalar, rasm ----------
    /// <summary>title/description null — o'zgarmaydi; description "" — o'chiriladi.</summary>
    public Task<GroupChange> UpdateInfo(Guid org, Guid me, Guid conv, string? title, string? description, CancellationToken ct) => Change(org, me, conv, async (c, t, sys) =>
    {
        string? oldTitle; string? oldDesc;
        await using (var q = Cmd("select title, description_enc from chat_conversations where id = @c", c, t))
        {
            q.Parameters.AddWithValue("c", conv);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return ChatError.NotFound;
            oldTitle = r.IsDBNull(0) ? null : r.GetString(0);
            oldDesc = r.IsDBNull(1) ? null : crypto.Decrypt(org, conv, (byte[])r[1]);
        }
        var newTitle = title is not null && title != oldTitle ? title : null;
        var descChanged = description is not null && description != (oldDesc ?? "");
        await using (var q = Cmd("select chat_update_info(@c,@t,@d,@x)", c, t))
        {
            q.Parameters.AddWithValue("c", conv);
            q.Parameters.AddWithValue("t", (object?)newTitle ?? DBNull.Value);
            q.Parameters.AddWithValue("d", descChanged && description!.Length > 0 ? crypto.Encrypt(org, conv, description) : DBNull.Value);
            q.Parameters.AddWithValue("x", descChanged && description!.Length == 0);
            await q.ExecuteNonQueryAsync(ct); // huquq/arxiv tekshiruvi o'zgarish bo'lmasa ham ishlaydi
        }
        if (newTitle is not null) sys.Add(await SystemMessage(c, t, org, me, conv, new("title", [], newTitle), ct));
        if (descChanged) sys.Add(await SystemMessage(c, t, org, me, conv, new("description", []), ct));
        return ChatError.None;
    }, ct);

    public Task<GroupChange> UpdateSettings(Guid org, Guid me, Guid conv, bool? edit, bool? add, bool? pin, bool? history, CancellationToken ct) => Change(org, me, conv, async (c, t, sys) =>
    {
        GroupSettings old;
        await using (var q = Cmd("select members_can_edit, members_can_add, members_can_pin, history_visible from chat_conversations where id = @c", c, t))
        {
            q.Parameters.AddWithValue("c", conv);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return ChatError.NotFound;
            old = new(r.GetBoolean(0), r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3));
        }
        await using (var q = Cmd("select chat_update_settings(@c,@e,@a,@p,@h)", c, t))
        {
            q.Parameters.AddWithValue("c", conv);
            q.Parameters.AddWithValue("e", (object?)edit ?? DBNull.Value); q.Parameters.AddWithValue("a", (object?)add ?? DBNull.Value);
            q.Parameters.AddWithValue("p", (object?)pin ?? DBNull.Value); q.Parameters.AddWithValue("h", (object?)history ?? DBNull.Value);
            await q.ExecuteNonQueryAsync(ct);
        }
        var now = new GroupSettings(edit ?? old.MembersCanEdit, add ?? old.MembersCanAdd, pin ?? old.MembersCanPin, history ?? old.HistoryVisible);
        if (now != old) sys.Add(await SystemMessage(c, t, org, me, conv, new("settings", []), ct));
        return ChatError.None;
    }, ct);

    /// <summary>Rasm (key null — olib tashlash). Qaytadi: o'zgarish va saqlashdan o'chiriladigan eski kalit.</summary>
    public async Task<(GroupChange Change, string? OldKey)> SetPhoto(Guid org, Guid me, Guid conv, string? key, CancellationToken ct)
    {
        string? old = null;
        var ch = await Change(org, me, conv, async (c, t, sys) =>
        {
            await using (var q = Cmd("select chat_set_photo(@c,@k)", c, t))
            {
                q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("k", (object?)key ?? DBNull.Value);
                old = await q.ExecuteScalarAsync(ct) as string;
            }
            if (key is not null || old is not null) sys.Add(await SystemMessage(c, t, org, me, conv, new(key is null ? "photo_removed" : "photo", []), ct));
            return ChatError.None;
        }, ct);
        return (ch, ch.Error == ChatError.None ? old : null);
    }

    /// <summary>Rasm yuklashdan oldin: a'zo (NotFound), huquq 'edit' (Forbidden), arxivlanmagan (Archived). Asl tekshiruv baribir chat_set_photo'da.</summary>
    public async Task<ChatError> CanEditPhoto(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select kind, chat_can(id, @u, 'edit'), archived_at is not null from chat_conversations where id = @c", c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
        await using var r = await q.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct) || r.GetString(0) != "group") return ChatError.NotFound;
        return !r.GetBoolean(1) ? ChatError.Forbidden : r.GetBoolean(2) ? ChatError.Archived : ChatError.None;
    }

    public async Task<string?> PhotoKey(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select chat_photo_key(@c)", c, t);
        q.Parameters.AddWithValue("c", conv);
        return await q.ExecuteScalarAsync(ct) as string;
    }

    // ---------- arxiv va o'chirish ----------
    public Task<GroupChange> SetArchived(Guid org, Guid me, Guid conv, bool archived, CancellationToken ct) => Change(org, me, conv, async (c, t, sys) =>
    {
        await using var q = Cmd("select chat_set_archived(@c,@a)", c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("a", archived);
        if ((bool)(await q.ExecuteScalarAsync(ct))!) sys.Add(await SystemMessage(c, t, org, me, conv, new(archived ? "archived" : "unarchived", []), ct));
        return ChatError.None;
    }, ct);

    /// <summary>Butunlay o'chirish (admin). Qaytadi: xabar beriladigan a'zolar va saqlashdan o'chiriladigan fayllar.</summary>
    public async Task<(ChatError Error, List<Guid> Members, List<string> FileKeys)> DeleteGroup(Guid org, Guid me, Guid conv, string? ip, CancellationToken ct, bool onlyIfSole = false)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        List<Guid> members = []; List<string> keys = [];
        try
        {
            await using var q = Cmd("select member_id, storage_key from chat_delete_group(@c, @s)", c, t);
            q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("s", onlyIfSole);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!r.IsDBNull(0)) members.Add(r.GetGuid(0));
                if (!r.IsDBNull(1)) keys.Add(r.GetString(1));
            }
        }
        catch (PostgresException e) { return (MapPg(e), [], []); }
        // Jurnalga faqat id va soni (nom, xabarlar — maxfiy suhbat ma'lumoti)
        await Crm.Infrastructure.AuditLog.Append(c, t, "chat.group_deleted", "chat_conversation", conv.ToString(), new { members = members.Count }, ip, ct);
        await t.CommitAsync(ct);
        return (ChatError.None, members, keys);
    }

    /// <summary>A'zosi qolmagan guruhlarni o'chiradi (fon tozalovchisi). Qaytadi: saqlashdan o'chiriladigan fayllar.</summary>
    public async Task<List<string>> SweepEmptyGroups(CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        var keys = new List<string>();
        await using var q = new NpgsqlCommand("select storage_key from chat_sweep_empty_groups()", c);
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) if (!r.IsDBNull(0)) keys.Add(r.GetString(0));
        return keys;
    }

    // ---------- taklif havolasi ----------
    internal static byte[] InviteHash(string token) => SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token));

    /// <summary>Token formati: 43 belgili base64url (256 bit). Boshqa narsa bazaga ham yuborilmaydi.</summary>
    internal static bool IsInviteToken(string? s) => s is { Length: 43 } && s.All(ch => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_');

    public async Task<(ChatError Error, string? Token)> GetInvite(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return (ChatError.NotFound, null);
        try
        {
            await using var q = Cmd("select chat_invite_get(@c)", c, t);
            q.Parameters.AddWithValue("c", conv);
            var enc = await q.ExecuteScalarAsync(ct) as byte[];
            return (ChatError.None, enc is null ? null : crypto.Decrypt(org, conv, enc) is { Length: > 0 } tok ? tok : null);
        }
        catch (PostgresException e) { return (MapPg(e), null); }
    }

    /// <summary>Yangi havola (eskisi bekor bo'ladi) yoki revoke=true — bekor qilish.</summary>
    public async Task<(ChatError Error, string? Token)> SetInvite(Guid org, Guid me, Guid conv, bool revoke, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return (ChatError.NotFound, null);
        var token = revoke ? null : Base64Url(RandomNumberGenerator.GetBytes(32));
        try
        {
            await using var q = Cmd("select chat_set_invite(@c,@h,@e)", c, t);
            q.Parameters.AddWithValue("c", conv);
            q.Parameters.AddWithValue("h", token is null ? DBNull.Value : InviteHash(token));
            q.Parameters.AddWithValue("e", token is null ? DBNull.Value : crypto.Encrypt(org, conv, token));
            await q.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) { return (MapPg(e), null); }
        await t.CommitAsync(ct);
        return (ChatError.None, token);
    }

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task<InvitePreview?> PreviewInvite(Guid org, Guid me, string token, CancellationToken ct)
    {
        if (!IsInviteToken(token)) return null;
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select id, title, members, is_member, photo_v from chat_invite_preview(@h)", c, t);
        q.Parameters.AddWithValue("h", InviteHash(token));
        await using var r = await q.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetBoolean(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4).ToUnixTimeMilliseconds());
    }

    public async Task<(GroupChange Change, Guid Conversation)> JoinByInvite(Guid org, Guid me, string token, CancellationToken ct)
    {
        if (!IsInviteToken(token)) return (GroupChange.Fail(ChatError.NotFound), default);
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid conv; bool joined;
        try
        {
            await using var q = Cmd("select conversation_id, joined from chat_join_by_invite(@h)", c, t);
            q.Parameters.AddWithValue("h", InviteHash(token));
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (GroupChange.Fail(ChatError.NotFound), default);
            conv = r.GetGuid(0); joined = r.GetBoolean(1);
        }
        catch (PostgresException e) { return (GroupChange.Fail(MapPg(e)), default); }
        var sys = new List<MessageView>();
        if (joined) sys.Add(await SystemMessage(c, t, org, me, conv, new("joined", []), ct));
        var members = await Recipients(c, t, conv, ct);
        await t.CommitAsync(ct);
        return (new(ChatError.None, sys, members, members), conv);
    }

    // ---------- qadash ----------
    public async Task<(GroupChange Change, Guid Conversation)> Pin(Guid org, Guid me, long messageId, bool on, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        Guid conv;
        await using (var q = Cmd("select conversation_id from chat_messages where id = @i", c, t))
        {
            q.Parameters.AddWithValue("i", messageId);
            if (await q.ExecuteScalarAsync(ct) is not Guid g) return (GroupChange.Fail(ChatError.NotFound), default);
            conv = g;
        }
        var sys = new List<MessageView>();
        try
        {
            await using var q = Cmd("select chat_pin(@m,@o)", c, t);
            q.Parameters.AddWithValue("m", messageId); q.Parameters.AddWithValue("o", on);
            if ((bool)(await q.ExecuteScalarAsync(ct))! && on) sys.Add(await SystemMessage(c, t, org, me, conv, new("pinned", [], null, messageId), ct));
        }
        catch (PostgresException e) { return (GroupChange.Fail(MapPg(e)), conv); }
        var members = await Recipients(c, t, conv, ct);
        await t.CommitAsync(ct);
        return (new(ChatError.None, sys, members, members), conv);
    }

    public async Task<List<PinView>?> Pins(Guid org, Guid me, Guid conv, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        var rows = new List<MessageRow>(); var meta = new Dictionary<long, (Guid By, DateTimeOffset At)>();
        await using (var q = Cmd($"""
            select {MessageRow.Columns}, p.pinned_by, p.pinned_at from chat_pins p join chat_messages m on m.id = p.message_id
            where p.conversation_id = @c and m.deleted_at is null order by p.pinned_at desc limit {MaxPins}
            """, c, t))
        {
            q.Parameters.AddWithValue("c", conv);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var row = MessageRow.Read(r);
                rows.Add(row);
                meta[row.Id] = (r.GetGuid(r.FieldCount - 2), r.GetFieldValue<DateTimeOffset>(r.FieldCount - 1));
            }
        }
        var views = await Hydrate(c, t, org, me, rows, ct);
        return [.. views.Select(v => new PinView(v, meta[v.Id].By, meta[v.Id].At))];
    }

    // ---------- ovozsiz ----------
    public async Task<bool> Mute(Guid org, Guid me, Guid conv, DateTimeOffset? until, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("update chat_members set muted_until = @m where conversation_id = @c and user_id = @u", c, t);
        q.Parameters.AddWithValue("m", (object?)until ?? DBNull.Value); q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("u", me);
        var ok = await q.ExecuteNonQueryAsync(ct) > 0;
        await t.CommitAsync(ct);
        return ok;
    }

    // ---------- media va fayllar ----------
    /// <summary>Suhbatdagi rasmlar (media) yoki boshqa fayllar, yangidan eskiga. Ko'rinmaydigan (tarix chegarasi) va o'chirilgan xabarlarniki — yo'q.</summary>
    public async Task<List<MediaItem>?> Media(Guid org, Guid me, Guid conv, bool images, long? before, int limit, CancellationToken ct)
    {
        var (c, t) = await Open(org, me, ct);
        await using var _ = c; await using var __ = t;
        if (!await IsMember(c, t, conv, me, ct)) return null;
        var l = new List<MediaItem>();
        await using var q = Cmd("""
            select m.id, m.sender_id, m.created_at, a.id, a.kind, a.name_enc, a.content_type, a.size, a.width, a.height, a.thumb_key is not null
            from chat_attachments a join chat_messages m on m.id = a.message_id
            where a.conversation_id = @c and m.deleted_at is null and (a.kind = 'image') = @img and (@b::bigint is null or m.id < @b)
            order by m.id desc, a.position limit @l
            """, c, t);
        q.Parameters.AddWithValue("c", conv); q.Parameters.AddWithValue("img", images);
        q.Parameters.AddWithValue("b", (object?)before ?? DBNull.Value); q.Parameters.AddWithValue("l", limit);
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            l.Add(new(r.GetInt64(0), r.GetGuid(1), r.GetFieldValue<DateTimeOffset>(2),
                new(r.GetGuid(3), r.GetString(4), crypto.Decrypt(org, conv, (byte[])r[5]), r.GetString(6), r.GetInt64(7),
                    r.IsDBNull(8) ? null : r.GetInt32(8), r.IsDBNull(9) ? null : r.GetInt32(9), r.GetBoolean(10))));
        return l;
    }
}

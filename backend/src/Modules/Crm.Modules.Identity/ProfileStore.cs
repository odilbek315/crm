using Crm.Infrastructure;
using Crm.SharedKernel;
using Npgsql;

namespace Crm.Modules.Identity;

public sealed record ProfileOrgRow(Guid OrgId, string? JobTitle, string? Phone, bool PhoneVisible);
public sealed record PendingEmailRow(string Email, DateTimeOffset ExpiresAt);
public sealed record ProfileRow(Guid Id, string Email, string Name, string? About, DateTimeOffset? AvatarUpdatedAt, bool MfaEnabled,
    ProfileOrgRow? Org, PendingEmailRow? PendingEmail);
public sealed record AvatarRow(string Key, string ContentType, DateTimeOffset UpdatedAt);
public sealed record EmailChangeResult(EmailChangeStatus Status, Guid UserId = default, string? OldEmail = null, string? NewEmail = null);
public enum EmailChangeStatus { Ok, Invalid, Taken }
public enum EmailRequestStatus { Ok, TooSoon, TooMany, Stale }

/// <summary>
/// Profil ma'lumotlari. Ism, "o'zim haqimda" va rasm — users jadvalida (hamma korxonada bir xil); lavozim, telefon va telefon
/// ko'rinishi — memberships (faqat joriy korxona, RLS: m_update faqat app.org_id korxonasi).
/// </summary>
public sealed class ProfileStore(NpgsqlDataSource ds)
{
    public const int MaxEmailChangesPerDay = 5;
    private static NpgsqlCommand Cmd(string sql, NpgsqlConnection c, NpgsqlTransaction? t = null) => new(sql, c, t);

    public async Task<ProfileRow?> Get(Guid userId, Guid? orgId, CancellationToken ct)
    {
        var (c, t) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, userId), ct);
        await using var _ = c; await using var __ = t;
        ProfileRow? p;
        await using (var q = Cmd("select id, email, name, about, avatar_updated_at, totp_enabled from users where id=@u and status='active'", c, t))
        {
            q.Parameters.AddWithValue("u", userId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            p = new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4), r.GetBoolean(5), null, null);
        }
        if (orgId is { } o)
        {
            await using var q = Cmd("select job_title, phone, phone_visible from memberships where org_id=@o and user_id=@u and status='active'", c, t);
            q.Parameters.AddWithValue("o", o); q.Parameters.AddWithValue("u", userId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) p = p with { Org = new(o, r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetBoolean(2)) };
        }
        await using (var q = Cmd("""
            select new_email, expires_at from email_changes
            where user_id=@u and used_at is null and expires_at>now() order by created_at desc limit 1
            """, c, t))
        {
            q.Parameters.AddWithValue("u", userId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) p = p with { PendingEmail = new(r.GetString(0), r.GetFieldValue<DateTimeOffset>(1)) };
        }
        return p;
    }

    /// <summary>
    /// Berilgan maydonlarni yangilaydi (null — o'zgarmaydi; "" — tozalash). Korxona maydonlari faqat joriy korxonadagi faol a'zolikka.
    /// false — korxona maydonlari berilgan, lekin faol a'zolik yo'q.
    /// </summary>
    public async Task<bool> Update(Guid userId, Guid? orgId, string? name, string? about, bool setAbout,
        string? jobTitle, bool setTitle, string? phone, bool setPhone, bool? phoneVisible, IReadOnlyList<string> changed, string? ip, CancellationToken ct)
    {
        var (c, t) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, userId), ct);
        await using var _ = c; await using var __ = t;
        string? oldName = null;
        if (name is not null)
        {
            await using var on = Cmd("select name from users where id=@u for update", c, t);
            on.Parameters.AddWithValue("u", userId);
            oldName = await on.ExecuteScalarAsync(ct) as string;
        }
        if (name is not null || setAbout)
        {
            await using var u = Cmd("""
                update users set name = coalesce(@n, name), about = case when @sa then @a else about end
                where id=@u and status='active'
                """, c, t);
            u.Parameters.AddWithValue("n", (object?)name ?? DBNull.Value);
            u.Parameters.AddWithValue("sa", setAbout);
            u.Parameters.AddWithValue("a", (object?)about ?? DBNull.Value);
            u.Parameters.AddWithValue("u", userId);
            if (await u.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        if (setTitle || setPhone || phoneVisible is not null)
        {
            if (orgId is null) return false;
            await using var m = Cmd("""
                update memberships set
                  job_title = case when @st then @jt else job_title end,
                  phone = case when @sp then @ph else phone end,
                  phone_visible = coalesce(@pv, phone_visible)
                where org_id=@o and user_id=@u and status='active'
                """, c, t);
            m.Parameters.AddWithValue("st", setTitle); m.Parameters.AddWithValue("jt", (object?)jobTitle ?? DBNull.Value);
            m.Parameters.AddWithValue("sp", setPhone); m.Parameters.AddWithValue("ph", (object?)phone ?? DBNull.Value);
            m.Parameters.Add(new NpgsqlParameter("pv", NpgsqlTypes.NpgsqlDbType.Boolean) { Value = (object?)phoneVisible ?? DBNull.Value });
            m.Parameters.AddWithValue("o", orgId.Value); m.Parameters.AddWithValue("u", userId);
            if (await m.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        // Jurnalga qiymatlar emas, faqat qaysi maydonlar o'zgargani (telefon va matn shaxsiy ma'lumot). Ism almashsa — eski va yangisi
        // (birovning ismini olib, keyin qaytarish izsiz qolmasin). Faqat shu korxonaning faol a'zosi uchun.
        if (orgId is not null && changed.Count > 0 && await ActiveMember(c, t, orgId.Value, userId, ct))
        {
            object data = name is not null && oldName != name ? new { fields = changed, name = new { from = oldName, to = name } } : new { fields = changed };
            await AuditLog.Append(c, t, "user.profile_updated", "user", userId.ToString(), data, ip, ct);
        }
        await t.CommitAsync(ct);
        return true;
    }

    private static async Task<bool> ActiveMember(NpgsqlConnection c, NpgsqlTransaction t, Guid org, Guid user, CancellationToken ct)
    {
        await using var q = Cmd("select exists(select 1 from memberships where org_id=@o and user_id=@u and status='active')", c, t);
        q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("u", user);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    // ---------- rasm ----------
    /// <summary>Yangi rasmni yozadi va eskisining kalitini qaytaradi (fayli keyin o'chiriladi). Hisob faol bo'lmasa — (false, null).</summary>
    public async Task<(bool Ok, string? OldKey)> SetAvatar(Guid userId, string key, string type, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var t = await c.BeginTransactionAsync(ct);
        string? old;
        await using (var q = Cmd("select avatar_key from users where id=@u and status='active' for update", c, t))
        {
            q.Parameters.AddWithValue("u", userId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (false, null);
            old = r.IsDBNull(0) ? null : r.GetString(0);
        }
        await using (var u = Cmd("update users set avatar_key=@k, avatar_type=@t, avatar_updated_at=date_trunc('milliseconds', clock_timestamp()) where id=@u", c, t))
        { u.Parameters.AddWithValue("k", key); u.Parameters.AddWithValue("t", type); u.Parameters.AddWithValue("u", userId); await u.ExecuteNonQueryAsync(ct); }
        await t.CommitAsync(ct);
        return (true, old);
    }

    /// <summary>Rasmni olib tashlaydi; o'chiriladigan fayl kalitini qaytaradi (yo'q bo'lsa null).</summary>
    public async Task<string?> ClearAvatar(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = Cmd("""
            with old as (select avatar_key from users where id=@u and avatar_key is not null for update)
            update users set avatar_key=null, avatar_type=null, avatar_updated_at=null
            where id=@u and exists (select 1 from old) returning (select avatar_key from old)
            """, c);
        q.Parameters.AddWithValue("u", userId);
        return (string?)await q.ExecuteScalarAsync(ct);
    }

    /// <summary>Hisob o'chirilishidan oldin: rasm fayli kaliti (fayl DB yozuvidan keyin o'chiriladi).</summary>
    public async Task<string?> AvatarKey(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = Cmd("select avatar_key from users where id=@u", c);
        q.Parameters.AddWithValue("u", userId);
        return await q.ExecuteScalarAsync(ct) as string;
    }

    /// <summary>
    /// Rasmni ko'rish huquqi: o'zi yoki ikkalasi ham joriy korxonaning faol a'zosi (korxona faol, 2FA talab qilinsa — ko'ruvchida yoqilgan,
    /// boshqa bo'limlar bilan bir xil qoida). Begona korxona a'zosi yoki o'chirilgan
    /// hisob rasmi ko'rinmaydi (null — "topilmadi", mavjudligi oshkor qilinmaydi).
    /// </summary>
    public async Task<AvatarRow?> AvatarFor(Guid viewer, Guid? orgId, Guid target, CancellationToken ct)
    {
        var (c, t) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, viewer), ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("""
            select u.avatar_key, u.avatar_type, u.avatar_updated_at from users u
            where u.id=@t and u.status='active' and u.avatar_key is not null and (
              @t = @v or (@o::uuid is not null
                and exists (select 1 from organizations o where o.id=@o and o.status='active'
                  and (coalesce((o.settings->>'mfa_required')::boolean, false) = false
                       or (select v.totp_enabled from users v where v.id=@v)))
                and exists (select 1 from memberships m where m.org_id=@o and m.user_id=@v and m.status='active')
                and exists (select 1 from memberships m where m.org_id=@o and m.user_id=@t and m.status='active')))
            """, c, t);
        q.Parameters.AddWithValue("t", target); q.Parameters.AddWithValue("v", viewer);
        q.Parameters.Add(new NpgsqlParameter("o", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)orgId ?? DBNull.Value });
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)) : null;
    }

    // ---------- email almashtirish ----------
    /// <summary>
    /// Yangi so'rov: avvalgi kutilayotganlari bekor bo'ladi. 60 soniya ichida ikkinchisi yaratilmaydi (TooSoon). Parol tekshirilgandan
    /// keyin parol almashgan (yoki email/holat o'zgargan) bo'lsa — Stale, so'rov yozilmaydi. Audit — joriy korxonada.
    /// </summary>
    public async Task<EmailRequestStatus> RequestEmailChange(Guid userId, string oldEmail, string newEmail, byte[] tokenHash, int minutes,
        DateTimeOffset? seenCredentials, Guid? orgId, string? ip, CancellationToken ct)
    {
        var (c, t) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, userId), ct);
        await using var _ = c; await using var __ = t;
        // Qulf ostida: parol versiyasi tekshiruv paytidagi bilan bir xil (CreateSession bilan bir xil qoida)
        await using (var lk = Cmd("select status='active' and email=@oe and credentials_changed_at is not distinct from @seen from users where id=@u for update", c, t))
        {
            lk.Parameters.AddWithValue("u", userId); lk.Parameters.AddWithValue("oe", oldEmail);
            lk.Parameters.Add(new NpgsqlParameter("seen", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = (object?)seenCredentials ?? DBNull.Value });
            if (await lk.ExecuteScalarAsync(ct) is not true) return EmailRequestStatus.Stale;
        }
        await using (var rec = Cmd("select exists(select 1 from email_changes where user_id=@u and created_at > now() - interval '60 seconds')", c, t))
        { rec.Parameters.AddWithValue("u", userId); if ((bool)(await rec.ExecuteScalarAsync(ct))!) return EmailRequestStatus.TooSoon; }
        // Kuniga ko'pi bilan 5 ta so'rov: begona manzillarga xat yuborish vositasiga aylanmasin
        await using (var day = Cmd("select count(*) from email_changes where user_id=@u and created_at > now() - interval '24 hours'", c, t))
        { day.Parameters.AddWithValue("u", userId); if ((long)(await day.ExecuteScalarAsync(ct))! >= MaxEmailChangesPerDay) return EmailRequestStatus.TooMany; }
        await using (var old = Cmd("update email_changes set used_at=now() where user_id=@u and used_at is null", c, t))
        { old.Parameters.AddWithValue("u", userId); await old.ExecuteNonQueryAsync(ct); }
        await using (var ins = Cmd("""
            insert into email_changes(user_id, old_email, new_email, token_hash, audit_org_id, credentials_seen, expires_at)
            values (@u, @oe, @ne, @h, @o, @seen, now() + make_interval(mins => @m))
            """, c, t))
        {
            ins.Parameters.Add(new NpgsqlParameter("seen", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = (object?)seenCredentials ?? DBNull.Value });
            ins.Parameters.AddWithValue("u", userId); ins.Parameters.AddWithValue("oe", oldEmail); ins.Parameters.AddWithValue("ne", newEmail);
            ins.Parameters.AddWithValue("h", tokenHash); ins.Parameters.AddWithValue("m", minutes);
            ins.Parameters.Add(new NpgsqlParameter("o", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)orgId ?? DBNull.Value });
            await ins.ExecuteNonQueryAsync(ct);
        }
        if (orgId is not null && await ActiveMember(c, t, orgId.Value, userId, ct))
            await AuditLog.Append(c, t, "user.email_change_requested", "user", userId.ToString(), new { to = IdentityEndpoints.MaskEmail(newEmail) }, ip, ct);
        await t.CommitAsync(ct);
        return EmailRequestStatus.Ok;
    }

    public async Task<bool> CancelEmailChange(Guid userId, Guid? orgId, string? ip, CancellationToken ct)
    {
        var (c, t) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, userId), ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("update email_changes set used_at=now() where user_id=@u and used_at is null and expires_at>now()", c, t);
        q.Parameters.AddWithValue("u", userId);
        var n = await q.ExecuteNonQueryAsync(ct);
        if (n > 0 && orgId is not null && await ActiveMember(c, t, orgId.Value, userId, ct))
            await AuditLog.Append(c, t, "user.email_change_cancelled", "user", userId.ToString(), null, ip, ct);
        await t.CommitAsync(ct);
        return n > 0;
    }

    /// <summary>
    /// Havolani bir martalik sarflaydi va emailni almashtiradi (bitta tranzaksiya). Havola yaroqsiz: muddati o'tgan, ishlatilgan,
    /// hisob faol emas, so'rovdan beri email o'zgargan yoki parol almashgan (parolni bilgan begona so'rov yuborgan bo'lsa,
    /// egasi parolni tiklashi havolani ham bekor qiladi). Yangi manzil boshqa hisobda band bo'lsa — Taken (havola baribir sarflanadi).
    /// Muvaffaqiyatda foydalanuvchining barcha sessiyalari yopiladi.
    /// </summary>
    public async Task<EmailChangeResult> ConfirmEmailChange(byte[] tokenHash, string? ip, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var t = await c.BeginTransactionAsync(ct);
        Guid id, userId; string oldEmail, newEmail; Guid? orgId;
        // Qulflar tartibi boshqa joylardagidek: avval users, keyin email_changes (aks holda o'zaro qulflanish mumkin)
        await using (var pre = Cmd("select user_id from email_changes where token_hash=@h", c, t))
        {
            pre.Parameters.AddWithValue("h", tokenHash);
            if (await pre.ExecuteScalarAsync(ct) is not Guid owner) return new(EmailChangeStatus.Invalid);
            await using var lk = Cmd("select 1 from users where id=@u for update", c, t);
            lk.Parameters.AddWithValue("u", owner);
            await lk.ExecuteNonQueryAsync(ct);
        }
        await using (var q = Cmd("""
            select e.id, e.user_id, e.old_email, e.new_email, e.audit_org_id from email_changes e
            join users u on u.id=e.user_id and u.status='active' and u.email=e.old_email
              and u.credentials_changed_at is not distinct from e.credentials_seen
            where e.token_hash=@h and e.used_at is null and e.expires_at>now()
            for update of e
            """, c, t))
        {
            q.Parameters.AddWithValue("h", tokenHash);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return new(EmailChangeStatus.Invalid);
            id = r.GetGuid(0); userId = r.GetGuid(1); oldEmail = r.GetString(2); newEmail = r.GetString(3); orgId = r.IsDBNull(4) ? null : r.GetGuid(4);
        }
        await using (var used = Cmd("update email_changes set used_at=now() where user_id=@u and used_at is null", c, t))
        { used.Parameters.AddWithValue("u", userId); await used.ExecuteNonQueryAsync(ct); }
        await using (var sp = Cmd("savepoint em", c, t)) await sp.ExecuteNonQueryAsync(ct);
        try
        {
            await using var u = Cmd("update users set email=@e, email_verified_at=now() where id=@u", c, t);
            u.Parameters.AddWithValue("e", newEmail); u.Parameters.AddWithValue("u", userId);
            await u.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await using (var rb = Cmd("rollback to savepoint em", c, t)) await rb.ExecuteNonQueryAsync(ct);
            await t.CommitAsync(ct);
            return new(EmailChangeStatus.Taken);
        }
        // Eski manzil uchun ishlatilmagan tasdiqlash/tiklash havolalari bekor: ular eski pochtaga yuborilgan
        await using (var tok = Cmd("update email_tokens set used_at=now() where user_id=@u and used_at is null", c, t))
        { tok.Parameters.AddWithValue("u", userId); await tok.ExecuteNonQueryAsync(ct); }
        // Barcha sessiyalar yopiladi: kirish manzili o'zgardi — hamma qurilmada yangi email bilan qayta kiriladi
        await using (var ses = Cmd("update sessions set revoked_at=now() where user_id=@u and revoked_at is null", c, t))
        { ses.Parameters.AddWithValue("u", userId); await ses.ExecuteNonQueryAsync(ct); }
        if (orgId is { } o)
        {
            await using var ctx = Cmd("select set_config('app.org_id', @o, true), set_config('app.user_id', @u, true)", c, t);
            ctx.Parameters.AddWithValue("o", o.ToString()); ctx.Parameters.AddWithValue("u", userId.ToString());
            await ctx.ExecuteNonQueryAsync(ct);
            await using var mem = Cmd("select exists(select 1 from memberships where org_id=@o and user_id=@u and status='active')", c, t);
            mem.Parameters.AddWithValue("o", o); mem.Parameters.AddWithValue("u", userId);
            if ((bool)(await mem.ExecuteScalarAsync(ct))!)
                await AuditLog.Append(c, t, "user.email_changed", "user", userId.ToString(),
                    new { from = IdentityEndpoints.MaskEmail(oldEmail), to = IdentityEndpoints.MaskEmail(newEmail) }, ip, ct);
        }
        _ = id;
        await t.CommitAsync(ct);
        return new(EmailChangeStatus.Ok, userId, oldEmail, newEmail);
    }
}

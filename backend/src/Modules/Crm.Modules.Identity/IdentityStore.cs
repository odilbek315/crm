using Crm.Infrastructure;
using Crm.SharedKernel;
using Npgsql;

namespace Crm.Modules.Identity;

public sealed record UserRow(Guid Id, string Email, string Name, string PasswordHash, string Status, DateTimeOffset? LockedUntil,
    bool EmailVerified, bool TotpEnabled, DateTimeOffset? CredentialsChangedAt = null, DateTimeOffset? AvatarUpdatedAt = null);
public sealed record MembershipRow(Guid OrgId, string OrgName, string Role, bool MfaRequired);
public sealed record SessionRow(Guid Id, Guid UserId, Guid FamilyId, Guid? OrgId, DateTimeOffset CreatedAt = default);
public sealed record SessionInfo(Guid Id, string? Ip, string? UserAgent, DateTimeOffset LastActive, DateTimeOffset ExpiresAt);
public sealed record InviteRow(Guid Id, Guid OrgId, string Email, Guid RoleId, Guid? TeamId, Guid InvitedBy);
public sealed record InvitePreviewRow(string OrgName, string Email, DateTimeOffset ExpiresAt, bool HasAccount);
public enum RotateStatus { Ok, Invalid, Reuse }
public enum CreateOrgStatus { Ok, LimitReached, Inactive }
public enum AcceptStatus { Ok, InvalidInvite, EmailMismatch, UserExists, AlreadyMember, PlanLimit, InviterRevoked }

public sealed class IdentityStore(NpgsqlDataSource ds)
{
    private static NpgsqlCommand Cmd(string sql, NpgsqlConnection c, NpgsqlTransaction? t = null) => new(sql, c, t);
    private const string UserCols = "id,email,name,password_hash,status,locked_until,email_verified_at is not null,totp_enabled,credentials_changed_at,avatar_updated_at";

    // ---------- foydalanuvchi ----------
    public async Task<UserRow?> FindUserByEmail(string email, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd($"select {UserCols} from users where email=@e", c);
        cmd.Parameters.AddWithValue("e", email);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadUser(r) : null;
    }

    public async Task<UserRow?> GetUser(Guid id, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd($"select {UserCols} from users where id=@i", c);
        cmd.Parameters.AddWithValue("i", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadUser(r) : null;
    }

    private static UserRow ReadUser(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
            r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5), r.GetBoolean(6), r.GetBoolean(7),
            r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8), r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9));

    /// <summary>
    /// Tizimga kirgan foydalanuvchi o'z korxonasini yaratadi: Owner bo'ladi, korxona darhol bepul tarifda (sinovsiz).
    /// Limit — foydalanuvchi egalik qiladigan korxonalar soni (o'chirish kutilayotganlari ham — bekor qilinsa qaytadi; faqat purged hisoblanmaydi), platforma sozlamasi orgs.max_per_user.
    /// Bir foydalanuvchining parallel so'rovlari advisory lock bilan navbatga qo'yiladi (limitni chetlab o'tib bo'lmaydi).
    /// </summary>
    public async Task<(CreateOrgStatus Status, Guid OrgId, int Limit)> CreateOwnedOrg(Guid userId, string orgName, string? ip, CancellationToken ct)
    {
        var orgId = Guid.NewGuid();
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, userId), ct);
        await using var _ = conn; await using var __ = tx;
        // Limit va navbat: own_org_quota (advisory lock shu tranzaksiya oxirigacha; egalikni topshirish ham shuni ishlatadi)
        long owned; int limit;
        await using (var q = Cmd("select owned, max_orgs from own_org_quota(@u)", conn, tx))
        {
            q.Parameters.AddWithValue("u", userId);
            await using var r = await q.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct); owned = r.GetInt64(0); limit = r.GetInt32(1);
        }
        // Hisob shu tranzaksiya davomida faol qoladi (parallel hisob o'chirish bilan tartiblanadi)
        await using (var a = Cmd("select 1 from users where id=@u and status='active' for share", conn, tx))
        { a.Parameters.AddWithValue("u", userId); if (await a.ExecuteScalarAsync(ct) is null) return (CreateOrgStatus.Inactive, Guid.Empty, 0); }
        if (owned >= limit) return (CreateOrgStatus.LimitReached, Guid.Empty, limit);

        await using (var s = Cmd("select set_config('app.new_org_plan', 'free', true)", conn, tx)) await s.ExecuteNonQueryAsync(ct);
        await using (var o = Cmd("insert into organizations(id,name) values (@i,@n)", conn, tx))
        { o.Parameters.AddWithValue("i", orgId); o.Parameters.AddWithValue("n", orgName); await o.ExecuteNonQueryAsync(ct); }
        await using (var m = Cmd("insert into memberships(org_id,user_id,role_id,is_owner) values (@o,@u,'00000000-0000-0000-0000-0000000000a1',true)", conn, tx))
        { m.Parameters.AddWithValue("o", orgId); m.Parameters.AddWithValue("u", userId); await m.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(conn, tx, "org.created", "organization", orgId.ToString(), new { name = orgName, source = "own-org" }, ip, ct);
        await tx.CommitAsync(ct);
        return (CreateOrgStatus.Ok, orgId, limit);
    }

    /// <summary>Korxona + foydalanuvchi + Owner a'zoligi bitta tranzaksiyada. Email band bo'lsa null.</summary>
    public async Task<(Guid UserId, Guid OrgId)?> Register(string email, string name, string hash, string orgName, CancellationToken ct)
    {
        var orgId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, userId), ct);
        await using var _ = conn; await using var __ = tx;
        try
        {
            await using (var o = Cmd("insert into organizations(id,name) values (@i,@n)", conn, tx))
            { o.Parameters.AddWithValue("i", orgId); o.Parameters.AddWithValue("n", orgName); await o.ExecuteNonQueryAsync(ct); }
            await using (var u = Cmd("insert into users(id,email,name,password_hash) values (@i,@e,@n,@h)", conn, tx))
            {
                u.Parameters.AddWithValue("i", userId); u.Parameters.AddWithValue("e", email);
                u.Parameters.AddWithValue("n", name); u.Parameters.AddWithValue("h", hash);
                await u.ExecuteNonQueryAsync(ct);
            }
            await using (var m = Cmd("insert into memberships(org_id,user_id,role_id,is_owner) values (@o,@u,'00000000-0000-0000-0000-0000000000a1',true)", conn, tx))
            { m.Parameters.AddWithValue("o", orgId); m.Parameters.AddWithValue("u", userId); await m.ExecuteNonQueryAsync(ct); }
            await AuditLog.Append(conn, tx, "org.created", "organization", orgId.ToString(), new { name = orgName }, null, ct);
            await tx.CommitAsync(ct);
            return (userId, orgId);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return null; }
    }

    public async Task RecordFailure(Guid userId, int max, int lockMinutes, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        // Bloklash muddati o'tgan bo'lsa hisoblagich noldan boshlanadi (aks holda bitta xato urinish hisobni yana bloklardi)
        await using var cmd = Cmd("""
            update users set
              failed_logins = case when locked_until is not null and locked_until <= now() then 1 else failed_logins + 1 end,
              locked_until = case
                when (case when locked_until is not null and locked_until <= now() then 1 else failed_logins + 1 end) >= @m then now() + make_interval(mins => @l)
                when locked_until is not null and locked_until <= now() then null
                else locked_until end
            where id=@i
            """, c);
        cmd.Parameters.AddWithValue("m", max); cmd.Parameters.AddWithValue("l", lockMinutes); cmd.Parameters.AddWithValue("i", userId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ResetFailures(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update users set failed_logins=0, locked_until=null where id=@i and (failed_logins<>0 or locked_until is not null)", c);
        cmd.Parameters.AddWithValue("i", userId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Parolni almashtirish bitta tranzaksiyada: yangi xesh, barcha sessiyalar bekor, ishlatilmagan tiklash havolalari va
    /// kutilayotgan email almashtirish bekor (eski havola bilan qayta egallab bo'lmaydi), faol korxona bo'lsa — audit yozuvi. Bekor qilinmaydi (CancellationToken.None):
    /// yarim bajarilgan holat (parol yangi, sessiyalar eski) qolmasin.
    /// </summary>
    public async Task ChangePassword(Guid userId, string hash, Guid? auditOrg, string? ip)
    {
        var ct = CancellationToken.None;
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(auditOrg, userId), ct);
        await using var _ = conn; await using var __ = tx;
        await using (var u = Cmd("update users set password_hash=@h, failed_logins=0, locked_until=null, credentials_changed_at=clock_timestamp() where id=@i", conn, tx))
        { u.Parameters.AddWithValue("h", hash); u.Parameters.AddWithValue("i", userId); await u.ExecuteNonQueryAsync(ct); }
        await using (var s = Cmd("update sessions set revoked_at=now() where user_id=@u and revoked_at is null", conn, tx))
        { s.Parameters.AddWithValue("u", userId); await s.ExecuteNonQueryAsync(ct); }
        await using (var t = Cmd("update email_tokens set used_at=now() where user_id=@u and purpose='reset' and used_at is null", conn, tx))
        { t.Parameters.AddWithValue("u", userId); await t.ExecuteNonQueryAsync(ct); }
        // Kutilayotgan email almashtirish ham bekor (parolni bilgan begona boshlagan bo'lishi mumkin)
        await using (var e = Cmd("update email_changes set used_at=now() where user_id=@u and used_at is null", conn, tx))
        { e.Parameters.AddWithValue("u", userId); await e.ExecuteNonQueryAsync(ct); }
        if (auditOrg is not null) await AuditLog.Append(conn, tx, "user.password_changed", "user", userId.ToString(), null, ip, ct);
        await tx.CommitAsync(ct);
    }

    // ---------- email tokenlari ----------
    /// <summary>Token yaratadi; 60 soniya ichida ikkinchisi yaratilmaydi (pochta bombasi himoyasi). Yaratilmasa false.</summary>
    public async Task<bool> CreateEmailToken(Guid userId, string purpose, byte[] hash, int minutes, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("""
            insert into email_tokens(user_id,purpose,token_hash,expires_at)
            select @u,@p,@h, now() + make_interval(mins => @m)
            where not exists (select 1 from email_tokens where user_id=@u and purpose=@p and created_at > now() - interval '60 seconds')
            """, c);
        cmd.Parameters.AddWithValue("u", userId); cmd.Parameters.AddWithValue("p", purpose);
        cmd.Parameters.AddWithValue("h", hash); cmd.Parameters.AddWithValue("m", minutes);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Email manziliga shu turdagi xat yuborish mumkinmi (sovish vaqti). Manzil xesh ko'rinishida saqlanadi.</summary>
    public async Task<bool> TakeMailSlot(string email, string kind, int seconds, CancellationToken ct)
    {
        if (seconds <= 0) return true;
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("select auth_mail_take(@h, @k, @s)", c);
        cmd.Parameters.AddWithValue("h", System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant())));
        cmd.Parameters.AddWithValue("k", kind); cmd.Parameters.AddWithValue("s", seconds);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Tokenni bir martalik sarflaydi. Egasining id'sini qaytaradi.</summary>
    public async Task<Guid?> ConsumeEmailToken(byte[] hash, string purpose, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update email_tokens set used_at=now() where token_hash=@h and purpose=@p and used_at is null and expires_at>now() returning user_id", c);
        cmd.Parameters.AddWithValue("h", hash); cmd.Parameters.AddWithValue("p", purpose);
        return (Guid?)await cmd.ExecuteScalarAsync(ct);
    }

    public async Task MarkEmailVerified(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update users set email_verified_at=coalesce(email_verified_at, now()) where id=@i", c);
        cmd.Parameters.AddWithValue("i", userId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---------- hisobni o'chirish ----------
    /// <summary>Foydalanuvchi Owner bo'lgan faol korxonalar nomlari (o'chirish kutilayotganlari hisobga olinmaydi).</summary>
    public async Task<List<string>> OwnedActiveOrgs(Guid userId, CancellationToken ct)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(null, userId), ct);
        await using var _ = conn; await using var __ = tx;
        await using var cmd = Cmd("select o.name from memberships m join organizations o on o.id=m.org_id where m.user_id=@u and m.is_owner and o.status='active' order by o.name", conn, tx);
        cmd.Parameters.AddWithValue("u", userId);
        var list = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>user_delete_account() — faqat o'z konteksti (app.user_id) bilan ishlaydi. Owner bo'lsa false.</summary>
    public async Task<bool> DeleteAccount(Guid userId, CancellationToken ct)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(null, userId), ct);
        await using var _ = conn; await using var __ = tx;
        try
        {
            await using var cmd = Cmd("select user_delete_account(@u)", conn, tx);
            cmd.Parameters.AddWithValue("u", userId);
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch (PostgresException e) when (e.SqlState == "55000") { return false; }
    }

    // ---------- a'zolik ----------
    public async Task<List<MembershipRow>> Memberships(Guid userId, CancellationToken ct)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(null, userId), ct);
        await using var _ = conn; await using var __ = tx;
        await using var cmd = Cmd("""
            select m.org_id, o.name, coalesce(r.key, r.name), coalesce((o.settings->>'mfa_required')::boolean,false)
            from memberships m join organizations o on o.id=m.org_id join roles r on r.id=m.role_id
            where m.user_id=@u and m.status='active' and o.deleted_at is null order by m.created_at
            """, conn, tx);
        cmd.Parameters.AddWithValue("u", userId);
        var list = new List<MembershipRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3)));
        return list;
    }

    // ---------- sessiyalar ----------
    /// <summary>
    /// Sessiya yozadi. <paramref name="checkCredentials"/> (login/refresh): parol tekshirilganda o'qilgan credentials_changed_at
    /// (<paramref name="seenCredentials"/>) hali o'zgarmagan va hisob faol bo'lsagina yoziladi, aks holda null. users qatori
    /// FOR SHARE bilan o'qiladi: parallel parol almashtirish tugashini kutadi va yangi qiymatni ko'radi (vaqt emas — versiya
    /// solishtiriladi, shuning uchun ilova va DB soatlari farqi ta'sir qilmaydi).
    /// </summary>
    public async Task<Guid?> CreateSession(Guid userId, Guid familyId, Guid? orgId, byte[] refreshHash, int days, string? ip, string? ua,
        bool checkCredentials, DateTimeOffset? seenCredentials, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("""
            with u as (select credentials_changed_at as cc, status from users where id=@u for share)
            insert into sessions(user_id,family_id,org_id,refresh_hash,expires_at,ip,user_agent)
            select @u,@f,@o,@h, now() + make_interval(days => @d), @ip::inet, @ua from u
            where not @chk or (u.status='active' and u.cc is not distinct from @seen)
            returning id
            """, c);
        cmd.Parameters.AddWithValue("u", userId); cmd.Parameters.AddWithValue("f", familyId);
        cmd.Parameters.AddWithValue("o", (object?)orgId ?? DBNull.Value); cmd.Parameters.AddWithValue("h", refreshHash);
        cmd.Parameters.AddWithValue("d", days);
        cmd.Parameters.AddWithValue("ip", (object?)ip ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ua", (object?)(ua is { Length: > 300 } ? ua[..300] : ua) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("chk", checkCredentials);
        cmd.Parameters.Add(new NpgsqlParameter("seen", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = (object?)seenCredentials ?? DBNull.Value });
        return (Guid?)await cmd.ExecuteScalarAsync(ct);
    }

    /// <summary>Refresh tokenni bir martalik ishlatish. Allaqachon ishlatilgan token qayta kelsa, butun oila bekor qilinadi.</summary>
    public async Task<(RotateStatus Status, SessionRow? Old)> ConsumeRefresh(byte[] hash, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using (var upd = Cmd("""
            update sessions set revoked_at=now() where refresh_hash=@h and revoked_at is null and expires_at>now()
            returning id,user_id,family_id,org_id,created_at
            """, c))
        {
            upd.Parameters.AddWithValue("h", hash);
            await using var r = await upd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
                return (RotateStatus.Ok, new SessionRow(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.IsDBNull(3) ? null : r.GetGuid(3), r.GetFieldValue<DateTimeOffset>(4)));
        }
        await using var sel = Cmd("select family_id, revoked_at is not null from sessions where refresh_hash=@h", c);
        sel.Parameters.AddWithValue("h", hash);
        Guid? family = null; var revoked = false;
        await using (var r = await sel.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) { family = r.GetGuid(0); revoked = r.GetBoolean(1); }
        if (family is null || !revoked) return (RotateStatus.Invalid, null);
        await RevokeFamily(family.Value, ct);
        return (RotateStatus.Reuse, null);
    }

    public async Task RevokeFamily(Guid family, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update sessions set revoked_at=now() where family_id=@f and revoked_at is null", c);
        cmd.Parameters.AddWithValue("f", family);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RevokeByHash(byte[] hash, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update sessions set revoked_at=now() where family_id=(select family_id from sessions where refresh_hash=@h) and revoked_at is null", c);
        cmd.Parameters.AddWithValue("h", hash);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RevokeAllForUser(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update sessions set revoked_at=now() where user_id=@u and revoked_at is null", c);
        cmd.Parameters.AddWithValue("u", userId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Faqat o'zining sessiyasini bekor qila oladi.</summary>
    public async Task<bool> RevokeSessionOfUser(Guid sessionId, Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("""
            update sessions set revoked_at=now()
            where family_id=(select family_id from sessions where id=@i and user_id=@u) and revoked_at is null
            """, c);
        cmd.Parameters.AddWithValue("i", sessionId); cmd.Parameters.AddWithValue("u", userId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<List<SessionInfo>> ActiveSessions(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("select id, host(ip), user_agent, created_at, expires_at from sessions where user_id=@u and revoked_at is null and expires_at>now() order by created_at desc", c);
        cmd.Parameters.AddWithValue("u", userId);
        var l = new List<SessionInfo>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            l.Add(new(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetFieldValue<DateTimeOffset>(3), r.GetFieldValue<DateTimeOffset>(4)));
        return l;
    }

    public async Task<bool> SessionActive(Guid sessionId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("select exists(select 1 from sessions s join users u on u.id=s.user_id where s.id=@i and s.revoked_at is null and s.expires_at>now() and u.status='active')", c);
        cmd.Parameters.AddWithValue("i", sessionId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task SetSessionOrg(Guid sessionId, Guid orgId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update sessions set org_id=@o where id=@i", c);
        cmd.Parameters.AddWithValue("o", orgId); cmd.Parameters.AddWithValue("i", sessionId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---------- MFA ----------
    public async Task<(byte[]? SecretEnc, bool Enabled)> GetTotp(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("select totp_secret_enc, totp_enabled from users where id=@i", c);
        cmd.Parameters.AddWithValue("i", userId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.IsDBNull(0) ? null : (byte[])r[0], r.GetBoolean(1));
    }

    public async Task SetTotpSecret(Guid userId, byte[] enc, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update users set totp_secret_enc=@s, totp_enabled=false, totp_last_step=0 where id=@i and totp_enabled=false", c);
        cmd.Parameters.AddWithValue("s", enc); cmd.Parameters.AddWithValue("i", userId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Bir qadam faqat bir marta qabul qilinadi (replay himoyasi). true = qabul qilindi.</summary>
    public async Task<bool> UseTotpStep(Guid userId, long step, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update users set totp_last_step=@s where id=@i and totp_last_step<@s", c);
        cmd.Parameters.AddWithValue("s", step); cmd.Parameters.AddWithValue("i", userId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task EnableTotp(Guid userId, IEnumerable<byte[]> recoveryHashes, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var u = Cmd("update users set totp_enabled=true where id=@i", c, tx))
        { u.Parameters.AddWithValue("i", userId); await u.ExecuteNonQueryAsync(ct); }
        await using (var d = Cmd("delete from recovery_codes where user_id=@i", c, tx))
        { d.Parameters.AddWithValue("i", userId); await d.ExecuteNonQueryAsync(ct); }
        foreach (var h in recoveryHashes)
        {
            await using var ins = Cmd("insert into recovery_codes(user_id,code_hash) values (@u,@h)", c, tx);
            ins.Parameters.AddWithValue("u", userId); ins.Parameters.AddWithValue("h", h);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task DisableTotp(Guid userId, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var u = Cmd("update users set totp_enabled=false, totp_secret_enc=null, totp_last_step=0 where id=@i", c, tx))
        { u.Parameters.AddWithValue("i", userId); await u.ExecuteNonQueryAsync(ct); }
        await using (var d = Cmd("delete from recovery_codes where user_id=@i", c, tx))
        { d.Parameters.AddWithValue("i", userId); await d.ExecuteNonQueryAsync(ct); }
        await tx.CommitAsync(ct);
    }

    public async Task<bool> UseRecoveryCode(Guid userId, byte[] hash, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = Cmd("update recovery_codes set used_at=now() where user_id=@u and code_hash=@h and used_at is null", c);
        cmd.Parameters.AddWithValue("u", userId); cmd.Parameters.AddWithValue("h", hash);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // ---------- takliflar ----------
    public async Task CreateInvite(Guid orgId, Guid invitedBy, string email, Guid roleId, byte[] hash, int days, string? ip, CancellationToken ct)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(orgId, invitedBy), ct);
        await using var _ = conn; await using var __ = tx;
        await using var cmd = Cmd("""
            insert into invites(org_id,email,role_id,token_hash,expires_at,invited_by)
            values (@o,@e,@r,@h, now() + make_interval(days => @d), @b)
            """, conn, tx);
        cmd.Parameters.AddWithValue("o", orgId); cmd.Parameters.AddWithValue("e", email); cmd.Parameters.AddWithValue("r", roleId);
        cmd.Parameters.AddWithValue("h", hash); cmd.Parameters.AddWithValue("d", days); cmd.Parameters.AddWithValue("b", invitedBy);
        await cmd.ExecuteNonQueryAsync(ct);
        await AuditLog.Append(conn, tx, "member.invited", "invite", null, new { email, roleId }, ip, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Taklif sahifasi uchun ko'rinish: faqat token egasi (havola kelgan odam) korxona nomi va emailni ko'radi.
    /// Taklif o'zgarmaydi (faqat o'qiladi); yaroqsiz/ishlatilgan/muddati o'tgan bo'lsa null.
    /// </summary>
    public async Task<InvitePreviewRow?> PreviewInvite(byte[] tokenHash, CancellationToken ct)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(null, null), ct);
        await using var _ = conn; await using var __ = tx;
        await using (var s = Cmd("select set_config('app.invite_hash', @h, true)", conn, tx))
        { s.Parameters.AddWithValue("h", Convert.ToHexString(tokenHash).ToLowerInvariant()); await s.ExecuteNonQueryAsync(ct); }
        await using var q = Cmd("""
            select o.name, i.email, i.expires_at, exists(select 1 from users u where u.email=i.email and u.status='active')
            from invites i join organizations o on o.id=i.org_id
            where i.token_hash=@h and i.accepted_at is null and i.expires_at>now() and o.deleted_at is null and o.status='active'
            """, conn, tx);
        q.Parameters.AddWithValue("h", tokenHash);
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2), r.GetBoolean(3)) : null;
    }

    /// <summary>Taklifni qabul qilish: bitta tranzaksiyada. Mavjud foydalanuvchi (email mos bo'lsa) yoki yangi foydalanuvchi.</summary>
    public async Task<(AcceptStatus Status, Guid UserId, Guid OrgId)> AcceptInvite(
        byte[] tokenHash, Guid? existingUserId, (string Name, string PasswordHash)? newUser, CancellationToken ct)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(null, null), ct);
        await using var _ = conn; await using var __ = tx;
        await using (var s = Cmd("select set_config('app.invite_hash', @h, true)", conn, tx))
        { s.Parameters.AddWithValue("h", Convert.ToHexString(tokenHash).ToLowerInvariant()); await s.ExecuteNonQueryAsync(ct); }

        InviteRow? inv = null;
        await using (var q = Cmd("select i.id,i.org_id,i.email,i.role_id,i.team_id,i.invited_by from invites i join organizations o on o.id=i.org_id where i.token_hash=@h and i.accepted_at is null and i.expires_at>now() and o.deleted_at is null and o.status='active'", conn, tx))
        {
            q.Parameters.AddWithValue("h", tokenHash);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) inv = new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetGuid(3), r.IsDBNull(4) ? null : r.GetGuid(4), r.GetGuid(5));
        }
        if (inv is null) return (AcceptStatus.InvalidInvite, Guid.Empty, Guid.Empty);
        // Tarif limiti: taklif yuborilgandan keyin tarif tushgan bo'lishi mumkin
        await using (var lim = Cmd("select (org_plan(@o)->'limits'->>'users')::bigint, (org_usage(@o)->>'members')::bigint", conn, tx))
        {
            lim.Parameters.AddWithValue("o", inv.OrgId);
            await using var r = await lim.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            if (!r.IsDBNull(0) && r.GetInt64(1) >= r.GetInt64(0)) return (AcceptStatus.PlanLimit, Guid.Empty, inv.OrgId);
        }

        await using (var s = Cmd("select set_config('app.org_id', @o, true)", conn, tx))
        { s.Parameters.AddWithValue("o", inv.OrgId.ToString()); await s.ExecuteNonQueryAsync(ct); }

        // Taklif qilgan odam hali faol a'zo va bu rolni berish huquqi saqlanganmi (chiqarilgan/rol pasaytirilgan bo'lsa — taklif bekor)
        await using (var chk = Cmd("""
            select exists(
              select 1 from memberships m where m.org_id=@o and m.user_id=@by and m.status='active' and (
                m.is_owner or (
                  @role <> '00000000-0000-0000-0000-0000000000a2'::uuid
                  and exists (select 1 from role_permissions p where p.role_id=m.role_id and p.permission='members.invite')
                  and not exists (
                    select 1 from role_permissions need where need.role_id=@role and not exists (
                      select 1 from role_permissions mine where mine.role_id=m.role_id and mine.permission=need.permission
                        and (case mine.scope when 'own' then 1 when 'team' then 2 else 3 end) >= (case need.scope when 'own' then 1 when 'team' then 2 else 3 end))))))
            """, conn, tx))
        {
            chk.Parameters.AddWithValue("o", inv.OrgId); chk.Parameters.AddWithValue("by", inv.InvitedBy); chk.Parameters.AddWithValue("role", inv.RoleId);
            if (!(bool)(await chk.ExecuteScalarAsync(ct))!) return (AcceptStatus.InviterRevoked, Guid.Empty, Guid.Empty);
        }

        Guid userId;
        if (existingUserId is { } eu)
        {
            await using var chk = Cmd("select exists(select 1 from users where id=@i and email=@e)", conn, tx);
            chk.Parameters.AddWithValue("i", eu); chk.Parameters.AddWithValue("e", inv.Email);
            if (!(bool)(await chk.ExecuteScalarAsync(ct))!) return (AcceptStatus.EmailMismatch, Guid.Empty, Guid.Empty);
            userId = eu;
        }
        else
        {
            userId = Guid.NewGuid();
            try
            {
                await using var u = Cmd("insert into users(id,email,name,password_hash,email_verified_at) values (@i,@e,@n,@h,now())", conn, tx);
                u.Parameters.AddWithValue("i", userId); u.Parameters.AddWithValue("e", inv.Email);
                u.Parameters.AddWithValue("n", newUser!.Value.Name); u.Parameters.AddWithValue("h", newUser.Value.PasswordHash);
                await u.ExecuteNonQueryAsync(ct);
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return (AcceptStatus.UserExists, Guid.Empty, Guid.Empty); }
        }
        try
        {
            await using var m = Cmd("insert into memberships(org_id,user_id,role_id,team_id) values (@o,@u,@r,@t)", conn, tx);
            m.Parameters.AddWithValue("o", inv.OrgId); m.Parameters.AddWithValue("u", userId); m.Parameters.AddWithValue("r", inv.RoleId); m.Parameters.AddWithValue("t", (object?)inv.TeamId ?? DBNull.Value);
            await m.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return (AcceptStatus.AlreadyMember, Guid.Empty, Guid.Empty); }
        await using (var us = Cmd("select set_config('app.user_id', @u, true)", conn, tx)) { us.Parameters.AddWithValue("u", userId.ToString()); await us.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(conn, tx, "member.joined", "user", userId.ToString(), new { inviteId = inv.Id }, null, ct);
        await using (var a = Cmd("update invites set accepted_at=now() where id=@i", conn, tx))
        { a.Parameters.AddWithValue("i", inv.Id); await a.ExecuteNonQueryAsync(ct); }
        await tx.CommitAsync(ct);
        return (AcceptStatus.Ok, userId, inv.OrgId);
    }
}

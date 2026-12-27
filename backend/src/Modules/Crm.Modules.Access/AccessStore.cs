using Crm.Infrastructure;
using Crm.SharedKernel;
using Npgsql;

namespace Crm.Modules.Access;

public sealed record PermissionDef(string Code, string Description, bool Scoped, bool OwnerOnly);
public sealed record RoleView(Guid Id, string Name, string? Key, bool IsSystem, int Members, Dictionary<string, string> Permissions);
public sealed record MemberView(Guid UserId, string Name, string Email, Guid RoleId, string RoleName, bool IsOwner, Guid? TeamId, string Status,
    string? JobTitle = null, string? Phone = null, bool PhoneVisible = false, string? About = null, long? AvatarV = null);
public sealed record InviteView(Guid Id, string Email, Guid RoleId, string RoleName, Guid InvitedBy, string? InvitedByName, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);
public sealed record TeamView(Guid Id, Guid? ParentId, string Name, string Kind, string Path);
/// <summary>Sms*: null — server sozlamasidagi standart qiymat (Sms:DailyLimitPerOrg, Sms:DailyLimitPerNumber, Sms:PublicPlaceholders).</summary>
public sealed record OrgSettings(bool MfaRequired, bool CrossOrgTasksEnabled, bool TeamScopeIncludesChildren, bool AiEnabled, bool NotificationEmails, string Currency, string VatMode, decimal VatRate, bool CbuRates,
    int? SmsDailyLimit = null, int? SmsDailyLimitPerNumber = null, string? SmsPublicPlaceholders = null);
public sealed record AuditRow(long Id, Guid? Actor, string Action, string? EntityType, string? EntityId, string Data, DateTimeOffset At, string? ActorName);

public sealed class AccessStore(NpgsqlDataSource ds)
{
    private static NpgsqlCommand Cmd(string sql, NpgsqlConnection c, NpgsqlTransaction t) => new(sql, c, t);

    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(Guid org, Guid user, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);

    public static Scope ParseScope(string s) => s switch { "own" => Scope.Own, "team" => Scope.Team, _ => Scope.Org };
    public static string ScopeName(Scope s) => s switch { Scope.Own => "own", Scope.Team => "team", _ => "org" };

    // ---------- huquqlarni yuklash ----------
    public async Task<EffectiveAccess?> LoadAccess(Guid org, Guid user, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        Guid roleId; string? key; bool isOwner; Guid? team;
        await using (var q = Cmd("select m.role_id, r.key, m.is_owner, m.team_id from memberships m join roles r on r.id=m.role_id join organizations o on o.id=m.org_id and o.status='active' where m.org_id=@o and m.user_id=@u and m.status='active'", c, t))
        {
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("u", user);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            roleId = r.GetGuid(0); key = r.IsDBNull(1) ? null : r.GetString(1); isOwner = r.GetBoolean(2); team = r.IsDBNull(3) ? null : r.GetGuid(3);
        }
        var perms = new Dictionary<string, Scope>();
        await using (var q = Cmd("select permission, scope from role_permissions where role_id=@r", c, t))
        {
            q.Parameters.AddWithValue("r", roleId);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) perms[r.GetString(0)] = ParseScope(r.GetString(1));
        }
        var teamIds = new List<Guid>();
        if (team is { } tm)
        {
            var children = (await GetSettings(org, ct)).TeamScopeIncludesChildren;
            await using var q = Cmd(children
                ? "select id from teams where path <@ (select path from teams where id=@t)"
                : "select id from teams where id=@t", c, t);
            q.Parameters.AddWithValue("t", tm);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) teamIds.Add(r.GetGuid(0));
        }
        var settings = await GetSettings(org, ct);
        var blocked = settings.MfaRequired && !await UserHasTotp(user, ct);
        return new EffectiveAccess(org, user, roleId, key, isOwner, team, perms, teamIds, blocked);
    }

    public async Task<OrgSettings> GetSettings(Guid org, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select settings::text from organizations where id=@o", c);
        q.Parameters.AddWithValue("o", org);
        var doc = System.Text.Json.JsonDocument.Parse((string)(await q.ExecuteScalarAsync(ct))!).RootElement;
        bool B(string k, bool d) => doc.TryGetProperty(k, out var v) && v.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False ? v.GetBoolean() : d;
        return new(B("mfa_required", false), B("cross_org_tasks_enabled", true), B("team_scope_includes_children", true), B("ai_enabled", true), B("notification_emails", true),
            doc.TryGetProperty("currency", out var cur) && cur.ValueKind == System.Text.Json.JsonValueKind.String ? cur.GetString()! : "USD",
            doc.TryGetProperty("vat_mode", out var vm) && vm.ValueKind == System.Text.Json.JsonValueKind.String ? vm.GetString()! : "none",
            doc.TryGetProperty("vat_rate", out var vr) && vr.ValueKind == System.Text.Json.JsonValueKind.Number ? vr.GetDecimal() : 12m,
            B("cbu_rates", false),
            I("sms_daily_limit"), I("sms_daily_limit_per_number"),
            doc.TryGetProperty("sms_public_placeholders", out var sp) && sp.ValueKind == System.Text.Json.JsonValueKind.String ? sp.GetString() : null);
        int? I(string k) => doc.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
    }

    public async Task<bool> UserHasTotp(Guid user, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select totp_enabled from users where id=@u", c);
        q.Parameters.AddWithValue("u", user);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    public async Task<bool> PasswordMatches(Guid user, Func<string, bool> verify, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select password_hash from users where id=@u", c);
        q.Parameters.AddWithValue("u", user);
        return verify((string)(await q.ExecuteScalarAsync(ct))!);
    }

    // ---------- katalog va rollar ----------
    public async Task<List<PermissionDef>> Permissions(CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select code, description, scoped, owner_only from permissions order by code", c);
        var l = new List<PermissionDef>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3)));
        return l;
    }

    /// <summary>Rolning ruxsatlari, agar rol shu korxonaga ko'rinsa (tizim yoki shu korxonaniki), aks holda null.</summary>
    public async Task<(string? Key, bool IsSystem, Dictionary<string, Scope> Perms)?> RoleDetail(Guid org, Guid user, Guid roleId, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        string? key; bool sys;
        await using (var q = Cmd("select key, is_system from roles where id=@r", c, t))
        {
            q.Parameters.AddWithValue("r", roleId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            key = r.IsDBNull(0) ? null : r.GetString(0); sys = r.GetBoolean(1);
        }
        var perms = new Dictionary<string, Scope>();
        await using (var q = Cmd("select permission, scope from role_permissions where role_id=@r", c, t))
        {
            q.Parameters.AddWithValue("r", roleId);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) perms[r.GetString(0)] = ParseScope(r.GetString(1));
        }
        return (key, sys, perms);
    }

    public async Task<List<RoleView>> ListRoles(Guid org, Guid user, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        var roles = new List<(Guid, string, string?, bool, int)>();
        await using (var q = Cmd("select r.id, r.name, r.key, r.is_system, (select count(*) from memberships m where m.role_id=r.id and m.org_id=@o) from roles r order by r.is_system desc, r.name", c, t))
        {
            q.Parameters.AddWithValue("o", org);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) roles.Add((r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetBoolean(3), (int)r.GetInt64(4)));
        }
        var perms = new Dictionary<Guid, Dictionary<string, string>>();
        await using (var q = Cmd("select role_id, permission, scope from role_permissions", c, t))
        {
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!perms.TryGetValue(r.GetGuid(0), out var d)) perms[r.GetGuid(0)] = d = [];
                d[r.GetString(1)] = r.GetString(2);
            }
        }
        return roles.Select(x => new RoleView(x.Item1, x.Item2, x.Item3, x.Item4, x.Item5, perms.GetValueOrDefault(x.Item1) ?? [])).ToList();
    }

    public async Task<Guid> CreateRole(Guid org, Guid user, string name, Dictionary<string, Scope> perms, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        var id = Guid.NewGuid();
        await using (var q = Cmd("insert into roles(id, org_id, name) values (@i,@o,@n)", c, t))
        { q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("n", name); await q.ExecuteNonQueryAsync(ct); }
        await WritePerms(c, t, id, perms, ct);
        await AuditLog.Append(c, t, "role.created", "role", id.ToString(), new { name, permissions = perms.ToDictionary(k => k.Key, k => ScopeName(k.Value)) }, ip, ct);
        await t.CommitAsync(ct);
        return id;
    }

    public async Task<bool> UpdateRole(Guid org, Guid user, Guid id, string? name, Dictionary<string, Scope> perms, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using (var q = Cmd("update roles set name=coalesce(@n,name) where id=@i and org_id=@o", c, t))
        {
            q.Parameters.AddWithValue("n", (object?)name ?? DBNull.Value); q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org);
            if (await q.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        await using (var d = Cmd("delete from role_permissions where role_id=@i", c, t)) { d.Parameters.AddWithValue("i", id); await d.ExecuteNonQueryAsync(ct); }
        await WritePerms(c, t, id, perms, ct);
        await AuditLog.Append(c, t, "role.updated", "role", id.ToString(), new { name, permissions = perms.ToDictionary(k => k.Key, k => ScopeName(k.Value)) }, ip, ct);
        await t.CommitAsync(ct);
        return true;
    }

    private static async Task WritePerms(NpgsqlConnection c, NpgsqlTransaction t, Guid role, Dictionary<string, Scope> perms, CancellationToken ct)
    {
        foreach (var (code, scope) in perms)
        {
            await using var q = Cmd("insert into role_permissions(role_id, permission, scope) values (@r,@p,@s)", c, t);
            q.Parameters.AddWithValue("r", role); q.Parameters.AddWithValue("p", code); q.Parameters.AddWithValue("s", ScopeName(scope));
            await q.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>0 = o'chirildi, 1 = topilmadi/tizim roli, 2 = band (a'zolar yoki takliflar bor)</summary>
    public async Task<int> DeleteRole(Guid org, Guid user, Guid id, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using (var q = Cmd("select exists(select 1 from roles where id=@i and org_id=@o)", c, t))
        { q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); if (!(bool)(await q.ExecuteScalarAsync(ct))!) return 1; }
        await using (var q = Cmd("select exists(select 1 from memberships where role_id=@i) or exists(select 1 from invites where role_id=@i and accepted_at is null)", c, t))
        { q.Parameters.AddWithValue("i", id); if ((bool)(await q.ExecuteScalarAsync(ct))!) return 2; }
        await using (var q = Cmd("delete from invites where role_id=@i", c, t)) { q.Parameters.AddWithValue("i", id); await q.ExecuteNonQueryAsync(ct); }
        await using (var q = Cmd("delete from roles where id=@i and org_id=@o", c, t)) { q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); await q.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(c, t, "role.deleted", "role", id.ToString(), null, ip, ct);
        await t.CommitAsync(ct);
        return 0;
    }

    // ---------- a'zolar ----------
    /// <summary>
    /// A'zolar ro'yxati (hamkasblar kartochkasi ham shundan). Telefon: egasi "ko'rsatish"ni yoqqan bo'lsa hammaga, aks holda faqat
    /// o'ziga va <paramref name="seeAllPhones"/> (Ega/Admin) bo'lsa — qolganlarga javobda umuman yuborilmaydi.
    /// </summary>
    public async Task<List<MemberView>> Members(Guid org, Guid user, CancellationToken ct, bool seeAllPhones = false)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("""
            select m.user_id, u.name, u.email, m.role_id, r.name, m.is_owner, m.team_id, m.status,
                   m.job_title, case when m.phone_visible or m.user_id=@me or @all then m.phone end, m.phone_visible, u.about,
                   floor(extract(epoch from u.avatar_updated_at) * 1000)::bigint
            from memberships m join users u on u.id=m.user_id join roles r on r.id=m.role_id
            where m.org_id=@o order by m.created_at
            """, c, t);
        q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("me", user); q.Parameters.AddWithValue("all", seeAllPhones);
        var l = new List<MemberView>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            l.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetString(4), r.GetBoolean(5), r.IsDBNull(6) ? null : r.GetGuid(6), r.GetString(7),
                r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9), r.GetBoolean(10), r.IsDBNull(11) ? null : r.GetString(11),
                r.IsDBNull(12) ? null : r.GetInt64(12)));
        return l;
    }

    public async Task<bool> TeamExists(Guid org, Guid user, Guid team, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select exists(select 1 from teams where id=@i and org_id=@o)", c, t);
        q.Parameters.AddWithValue("i", team); q.Parameters.AddWithValue("o", org);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    public async Task<bool> UpdateMember(Guid org, Guid actor, Guid target, Guid? roleId, Guid? teamId, bool clearTeam, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, actor, ct);
        await using var _ = c; await using var __ = t;
        await using (var q = Cmd("""
            update memberships set role_id = coalesce(@r, role_id),
              team_id = case when @clear then null else coalesce(@t, team_id) end
            where org_id=@o and user_id=@u and not is_owner
            """, c, t))
        {
            q.Parameters.AddWithValue("r", (object?)roleId ?? DBNull.Value); q.Parameters.AddWithValue("t", (object?)teamId ?? DBNull.Value);
            q.Parameters.AddWithValue("clear", clearTeam); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("u", target);
            if (await q.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        await AuditLog.Append(c, t, "member.updated", "user", target.ToString(), new { roleId, teamId, clearTeam }, ip, ct);
        await t.CommitAsync(ct);
        return true;
    }

    public async Task<bool> RemoveMember(Guid org, Guid actor, Guid target, string action, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, actor, ct);
        await using var _ = c; await using var __ = t;
        await using (var q = Cmd("delete from memberships where org_id=@o and user_id=@u and not is_owner", c, t))
        {
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("u", target);
            if (await q.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        // O'sha korxonada ochiq sessiyalar: foydalanuvchi boshqa korxonasiga qaytadi
        await using (var s = new NpgsqlCommand("update sessions set org_id=null where user_id=@u and org_id=@o", c, t))
        { s.Parameters.AddWithValue("u", target); s.Parameters.AddWithValue("o", org); await s.ExecuteNonQueryAsync(ct); }
        // U yuborgan, hali qabul qilinmagan takliflar ham bekor: chiqarilgan xodim nomidan yangi a'zo qo'shilmaydi
        await using (var inv = new NpgsqlCommand("delete from invites where org_id=@o and invited_by=@u and accepted_at is null", c, t))
        { inv.Parameters.AddWithValue("u", target); inv.Parameters.AddWithValue("o", org); await inv.ExecuteNonQueryAsync(ct); }
        await using (var purge = new NpgsqlCommand("select chat_purge_user(@u)", c, t))
        { purge.Parameters.AddWithValue("u", target); await purge.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(c, t, action, "user", target.ToString(), null, ip, ct);
        await t.CommitAsync(ct);
        return true;
    }

    // ---------- takliflar ----------
    /// <summary>Kutilayotgan (qabul qilinmagan, muddati o'tmagan) takliflar.</summary>
    public async Task<List<InviteView>> PendingInvites(Guid org, Guid user, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("""
            select i.id, i.email::text, i.role_id, r.name, i.invited_by, u.name, i.created_at, i.expires_at
            from invites i join roles r on r.id=i.role_id left join users u on u.id=i.invited_by
            where i.org_id=@o and i.accepted_at is null and i.expires_at>now() order by i.created_at desc
            """, c, t);
        q.Parameters.AddWithValue("o", org);
        var l = new List<InviteView>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            l.Add(new(r.GetGuid(0), r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetGuid(4), r.IsDBNull(5) ? null : r.GetString(5),
                r.GetFieldValue<DateTimeOffset>(6), r.GetFieldValue<DateTimeOffset>(7)));
        return l;
    }

    /// <summary>Kutilayotgan taklifning roli (bekor qilishdan oldin huquqni tekshirish uchun). Topilmasa null.</summary>
    public async Task<Guid?> PendingInviteRole(Guid org, Guid user, Guid id, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select role_id from invites where id=@i and org_id=@o and accepted_at is null", c, t);
        q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org);
        return await q.ExecuteScalarAsync(ct) as Guid?;
    }

    public async Task<bool> RevokeInvite(Guid org, Guid actor, Guid id, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, actor, ct);
        await using var _ = c; await using var __ = t;
        string? email;
        await using (var q = Cmd("delete from invites where id=@i and org_id=@o and accepted_at is null returning email::text", c, t))
        {
            q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org);
            email = await q.ExecuteScalarAsync(ct) as string;
        }
        if (email is null) return false;
        await AuditLog.Append(c, t, "member.invite_revoked", "invite", id.ToString(), new { email }, ip, ct);
        await t.CommitAsync(ct);
        return true;
    }

    public enum TransferResult { Ok, Failed, LimitReached }

    /// <summary>Egalikni topshirish. Qabul qiluvchi ham korxonalar limitiga bo'ysunadi (own_org_quota — yaratish bilan bir xil qoida).</summary>
    public async Task<(TransferResult Result, int Limit)> TransferOwnership(Guid org, Guid actor, Guid target, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, actor, ct);
        await using var _ = c; await using var __ = t;
        await using (var q = Cmd("select owned, max_orgs from own_org_quota(@u)", c, t))
        {
            q.Parameters.AddWithValue("u", target);
            long owned; int limit;
            await using (var r = await q.ExecuteReaderAsync(ct)) { await r.ReadAsync(ct); owned = r.GetInt64(0); limit = r.GetInt32(1); }
            if (owned >= limit) return (TransferResult.LimitReached, limit);
        }
        // Avval eski Owner admin bo'ladi (bitta Owner indeksi buzilmasligi uchun), keyin yangisi Owner
        await using (var q = Cmd("update memberships set role_id=@admin, is_owner=false where org_id=@o and user_id=@a and is_owner", c, t))
        {
            q.Parameters.AddWithValue("admin", SystemRoles.Admin); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("a", actor);
            if (await q.ExecuteNonQueryAsync(ct) == 0) return (TransferResult.Failed, 0);
        }
        await using (var q = Cmd("update memberships set role_id=@owner, is_owner=true, team_id=team_id where org_id=@o and user_id=@u and status='active'", c, t))
        {
            q.Parameters.AddWithValue("owner", SystemRoles.Owner); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("u", target);
            if (await q.ExecuteNonQueryAsync(ct) == 0) return (TransferResult.Failed, 0); // tranzaksiya qaytariladi
        }
        await AuditLog.Append(c, t, "org.ownership_transferred", "user", target.ToString(), new { from = actor }, ip, ct);
        await t.CommitAsync(ct);
        return (TransferResult.Ok, 0);
    }

    // ---------- jamoalar ----------
    public async Task<List<TeamView>> Teams(Guid org, Guid user, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select id, parent_id, name, kind, path::text from teams where org_id=@o order by path", c, t);
        q.Parameters.AddWithValue("o", org);
        var l = new List<TeamView>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add(new(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        return l;
    }

    public static string Label(Guid id) => "t" + id.ToString("N");

    public async Task<Guid?> CreateTeam(Guid org, Guid user, string name, string kind, Guid? parent, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        var id = Guid.NewGuid();
        string? parentPath = null;
        if (parent is { } p)
        {
            await using var q = Cmd("select path::text from teams where id=@p and org_id=@o", c, t);
            q.Parameters.AddWithValue("p", p); q.Parameters.AddWithValue("o", org);
            parentPath = (string?)await q.ExecuteScalarAsync(ct);
            if (parentPath is null) return null;
        }
        var path = parentPath is null ? Label(id) : $"{parentPath}.{Label(id)}";
        await using (var q = Cmd("insert into teams(id, org_id, parent_id, name, kind, path) values (@i,@o,@p,@n,@k,@path::ltree)", c, t))
        {
            q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("p", (object?)parent ?? DBNull.Value);
            q.Parameters.AddWithValue("n", name); q.Parameters.AddWithValue("k", kind); q.Parameters.AddWithValue("path", path);
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, t, "team.created", "team", id.ToString(), new { name, kind, parent }, ip, ct);
        await t.CommitAsync(ct);
        return id;
    }

    /// <summary>0 ok, 1 topilmadi, 2 sikl (o'zining quyi jamoasiga ko'chirish)</summary>
    public async Task<int> UpdateTeam(Guid org, Guid user, Guid id, string? name, bool moveToRoot, Guid? newParent, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        string? oldPath;
        await using (var q = Cmd("select path::text from teams where id=@i and org_id=@o", c, t))
        { q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); oldPath = (string?)await q.ExecuteScalarAsync(ct); }
        if (oldPath is null) return 1;
        if (name is not null)
            await using (var q = Cmd("update teams set name=@n where id=@i", c, t)) { q.Parameters.AddWithValue("n", name); q.Parameters.AddWithValue("i", id); await q.ExecuteNonQueryAsync(ct); }
        if (moveToRoot || newParent is not null)
        {
            string? parentPath = null;
            if (newParent is { } np)
            {
                await using var q = Cmd("select path::text from teams where id=@p and org_id=@o", c, t);
                q.Parameters.AddWithValue("p", np); q.Parameters.AddWithValue("o", org);
                parentPath = (string?)await q.ExecuteScalarAsync(ct);
                if (parentPath is null) return 1;
                if (np == id || parentPath == oldPath || parentPath.StartsWith(oldPath + ".")) return 2;
            }
            // Ko'chirilayotgan jamoa va barcha avlodlarining yo'li: yangi ota yo'li + (o'z yorlig'idan boshlab eski yo'lning davomi)
            await using (var q = Cmd("""
                update teams set path = (case when @pp::text is null then ''::ltree else @pp::text::ltree end) || subpath(path, nlevel(@op::ltree) - 1)
                where path <@ @op::ltree
                """, c, t))
            { q.Parameters.AddWithValue("pp", (object?)parentPath ?? DBNull.Value); q.Parameters.AddWithValue("op", oldPath); await q.ExecuteNonQueryAsync(ct); }
            await using (var q = Cmd("update teams set parent_id=@p where id=@i", c, t))
            { q.Parameters.AddWithValue("p", (object?)newParent ?? DBNull.Value); q.Parameters.AddWithValue("i", id); await q.ExecuteNonQueryAsync(ct); }
        }
        await AuditLog.Append(c, t, "team.updated", "team", id.ToString(), new { name, moveToRoot, newParent }, ip, ct);
        await t.CommitAsync(ct);
        return 0;
    }

    /// <summary>0 ok, 1 topilmadi, 2 band (quyi jamoa yoki a'zo bor)</summary>
    public async Task<int> DeleteTeam(Guid org, Guid user, Guid id, string? ip, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using (var q = Cmd("select exists(select 1 from teams where id=@i and org_id=@o)", c, t))
        { q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); if (!(bool)(await q.ExecuteScalarAsync(ct))!) return 1; }
        await using (var q = Cmd("select exists(select 1 from teams where parent_id=@i) or exists(select 1 from memberships where team_id=@i)", c, t))
        { q.Parameters.AddWithValue("i", id); if ((bool)(await q.ExecuteScalarAsync(ct))!) return 2; }
        await using (var q = Cmd("delete from teams where id=@i and org_id=@o", c, t)) { q.Parameters.AddWithValue("i", id); q.Parameters.AddWithValue("o", org); await q.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(c, t, "team.deleted", "team", id.ToString(), null, ip, ct);
        await t.CommitAsync(ct);
        return 0;
    }

    // ---------- sozlamalar ----------
    public async Task UpdateSettings(Guid org, Guid user, bool? mfa, bool? crossOrg, bool? teamChildren, bool? ai, bool? emails, string? currency, string? vatMode, decimal? vatRate, bool? cbuRates, string? ip, CancellationToken ct,
        int? smsDaily = null, int? smsPerNumber = null, string? smsPlaceholders = null)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        var patch = new Dictionary<string, object>();
        if (mfa is { } a) patch["mfa_required"] = a;
        if (crossOrg is { } b) patch["cross_org_tasks_enabled"] = b;
        if (teamChildren is { } d) patch["team_scope_includes_children"] = d;
        if (ai is { } e) patch["ai_enabled"] = e;
        if (emails is { } m) patch["notification_emails"] = m;
        if (currency is not null) patch["currency"] = currency;
        if (vatMode is not null) patch["vat_mode"] = vatMode;
        if (vatRate is { } r) patch["vat_rate"] = r;
        if (cbuRates is { } cbu) patch["cbu_rates"] = cbu;
        if (smsDaily is { } sd) patch["sms_daily_limit"] = sd;
        if (smsPerNumber is { } sn) patch["sms_daily_limit_per_number"] = sn;
        if (smsPlaceholders is not null) patch["sms_public_placeholders"] = smsPlaceholders;
        await using (var q = Cmd("update organizations set settings = settings || @p::jsonb where id=@o", c, t))
        { q.Parameters.AddWithValue("p", System.Text.Json.JsonSerializer.Serialize(patch)); q.Parameters.AddWithValue("o", org); await q.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(c, t, "org.settings_changed", "organization", org.ToString(), patch, ip, ct);
        await t.CommitAsync(ct);
    }

    // ---------- audit ----------
    public async Task<List<AuditRow>> AuditPage(Guid org, Guid user, long? before, int limit, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select a.id, a.actor_user_id, a.action, a.entity_type, a.entity_id, a.data::text, a.at, u.name from audit_log a left join users u on u.id = a.actor_user_id where a.org_id=@o and (@b::bigint is null or a.id < @b) order by a.id desc limit @l", c, t);
        q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("b", (object?)before ?? DBNull.Value); q.Parameters.AddWithValue("l", limit);
        var l = new List<AuditRow>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            l.Add(new(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.GetFieldValue<DateTimeOffset>(6), r.IsDBNull(7) ? null : r.GetString(7)));
        return l;
    }

    public async Task<long?> AuditVerify(Guid org, Guid user, CancellationToken ct)
    {
        var (c, t) = await Open(org, user, ct);
        await using var _ = c; await using var __ = t;
        await using var q = Cmd("select audit_verify()", c, t);
        var v = await q.ExecuteScalarAsync(ct);
        return v is DBNull or null ? null : (long)v;
    }
}

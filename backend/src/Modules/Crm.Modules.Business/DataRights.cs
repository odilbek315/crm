using System.Data;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Crm.Infrastructure;
using Crm.Infrastructure.Storage;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>DataRights:* — korxonani o'chirish va audit saqlash muddati.</summary>
public sealed class DataRightsOptions
{
    /// <summary>O'chirish so'rovidan keyin ma'lumot butunlay tozalanguncha kunlar (shu vaqt ichida Owner bekor qila oladi).</summary>
    public int OrgDeletionGraceDays { get; set; } = 30;
    /// <summary>Audit saqlash muddati variantlari (yil, vergul bilan). Standart — abadiy (sozlanmagan).</summary>
    public string AuditRetentionYearsOptions { get; set; } = "1,3,5";
    /// <summary>Tozalash ishchisi davri (soniya). 0 — avtomatik ishlamaydi (testlar qo'lda chaqiradi).</summary>
    public int PollSeconds { get; set; } = 3600;

    public int[] RetentionOptions => AuditRetentionYearsOptions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(x => int.TryParse(x, out var v) ? v : 0).Where(v => v is >= 1 and <= 100).Distinct().Order().ToArray();
}

/// <summary>DataExport:* — to'liq eksport.</summary>
public sealed class DataExportOptions
{
    /// <summary>Tayyor arxiv necha kun yuklab olinadi (keyin fayl o'chiriladi).</summary>
    public int RetentionDays { get; set; } = 7;
    public int PollSeconds { get; set; } = 15;
    /// <summary>JSON bilan birga har jadval uchun CSV ham.</summary>
    public bool IncludeCsv { get; set; }
    /// <summary>Eksportga kirmaydigan jadvallar (ichki navbatlar, sessiyalar; chat — shaxsiy yozishmalar, faqat a'zolariga tegishli).</summary>
    public string ExcludeTables { get; set; } = "sessions,data_exports,audit_anchors,tenant_ping,telegram_link_codes,automation_events,webhook_deliveries,chat_conversations,chat_members,chat_messages,chat_attachments,chat_reactions,chat_polls,chat_poll_options,chat_poll_votes,chat_pins";
    /// <summary>Qo'shimcha chiqarib tashlanadigan ustunlar. bytea (xesh, shifrlangan sir) va nomida secret/password/token/_hash/_enc bo'lganlar doim chiqariladi.</summary>
    public string ExcludeColumns { get; set; } = "hook_id";
}

public sealed record OrgDeletionRequest(string? Password, string? Code, string? ConfirmName);
public sealed record ReauthRequest(string? Password, string? Code);
public sealed record DataSettingsRequest(int? AuditRetentionYears);

/// <summary>
/// Korxona ma'lumotlari ustidan huquqlar: to'liq eksport, korxonani o'chirish (kutish muddati, bekor qilish), audit saqlash muddati.
/// </summary>
public sealed class DataRightsStore(NpgsqlDataSource ds, IReauthVerifier reauth, IAccessService acl, IPlanService plans, IEmailSender mail,
    IFileStorage storage, DataRightsOptions opt, DataExportOptions exportOpt, IConfiguration cfg, ILogger<DataRightsStore> log)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(Guid? org, Guid? user, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
    private static Guid? Uid(ClaimsPrincipal u) => Guid.TryParse(u.FindFirstValue("sub"), out var g) ? g : null;

    // ---------- eksport ----------
    public async Task<IResult> RequestExport(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        Guid id;
        try
        {
            await using var q = new NpgsqlCommand("insert into data_exports(org_id, requested_by) values (@o, @u) returning id", c, tx);
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("u", a.UserId);
            id = (Guid)(await q.ExecuteScalarAsync(ct))!;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Problem(409, "Eksport allaqachon tayyorlanmoqda", "export_in_progress");
        }
        await AuditLog.Append(c, tx, "data_export.requested", "data_export", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id, status = "pending" }, statusCode: 202);
    }

    public async Task<IResult> ListExports(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select jsonb_build_object('retentionDays', @days::int, 'items', coalesce(jsonb_agg(jsonb_build_object(
                     'id', d.id, 'status', case when d.status = 'ready' and d.expires_at <= now() then 'expired' else d.status end,
                     'createdAt', d.created_at, 'finishedAt', d.finished_at, 'expiresAt', d.expires_at, 'size', d.size,
                     'requestedBy', u.name, 'error', d.error) order by d.created_at desc), '[]'::jsonb))::text
              from (select * from data_exports order by created_at desc limit 20) d left join users u on u.id = d.requested_by
            """, c, tx);
        q.Parameters.AddWithValue("days", exportOpt.RetentionDays);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> DownloadExport(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        string key;
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using (c) await using (tx)
        {
            await using (var q = new NpgsqlCommand("select storage_key from data_exports where id=@id and status='ready' and expires_at > now() and storage_key is not null", c, tx))
            {
                q.Parameters.AddWithValue("id", id);
                if (await q.ExecuteScalarAsync(ct) is not string k) return Problem(404, "Eksport topilmadi yoki muddati tugagan");
                key = k;
            }
            await AuditLog.Append(c, tx, "data_export.downloaded", "data_export", id.ToString(), null, Ip(h), ct);
            await tx.CommitAsync(ct);
        }
        var stream = await storage.OpenReadAsync(key, ct);
        if (stream is null) return Problem(404, "Eksport fayli topilmadi", "file_missing");
        h.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return Results.File(stream, "application/zip", $"crm-export-{DateTime.UtcNow:yyyyMMdd-HHmm}.zip", enableRangeProcessing: false);
    }

    // ---------- sozlamalar (audit saqlash muddati) ----------
    public async Task<IResult> Settings(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select case when jsonb_typeof(settings->'audit_retention_years') = 'number' then (settings->>'audit_retention_years')::int end from organizations where id=@o", c);
        q.Parameters.AddWithValue("o", a.OrgId);
        var years = await q.ExecuteScalarAsync(ct) is int y ? y : (int?)null;
        return Results.Ok(new
        {
            auditRetentionYears = years,
            retentionOptions = opt.RetentionOptions,
            deletionGraceDays = opt.OrgDeletionGraceDays,
            exportRetentionDays = exportOpt.RetentionDays,
            isOwner = a.IsOwner,
        });
    }

    public async Task<IResult> SetSettings(DataSettingsRequest r, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (!a.IsOwner) return Problem(403, "Audit saqlash muddatini faqat korxona egasi o'zgartiradi", "owner_only");
        if (r.AuditRetentionYears is { } y && !opt.RetentionOptions.Contains(y))
            return Problem(400, $"Muddat: {string.Join(", ", opt.RetentionOptions)} yil yoki abadiy (null)");
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using (var q = new NpgsqlCommand("""
            with prev as (select settings->'audit_retention_years' as v from organizations where id=@o for update)
            update organizations set settings = case when @y::int is null then settings - 'audit_retention_years'
                                                     else jsonb_set(settings, '{audit_retention_years}', to_jsonb(@y::int)) end
             where id=@o returning (select v from prev)::text
            """, c, tx))
        {
            q.Parameters.AddWithValue("o", a.OrgId);
            q.Parameters.AddWithValue("y", NpgsqlTypes.NpgsqlDbType.Integer, (object?)r.AuditRetentionYears ?? DBNull.Value);
            var prev = await q.ExecuteScalarAsync(ct) as string;
            await AuditLog.Append(c, tx, "org.audit_retention_changed", "organization", a.OrgId.ToString(),
                new { from = prev is null ? null : (int?)int.Parse(prev, System.Globalization.CultureInfo.InvariantCulture), to = r.AuditRetentionYears }, Ip(h), ct);
        }
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- korxonani o'chirish ----------
    public async Task<IResult> RequestOrgDeletion(OrgDeletionRequest r, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (!a.IsOwner) return Problem(403, "Korxonani faqat egasi o'chira oladi", "owner_only");
        string name, email;
        await using (var c0 = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select o.name, u.email::text from organizations o, users u where o.id=@o and u.id=@u", c0))
        {
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("u", a.UserId);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Problem(404, "Korxona topilmadi");
            name = rd.GetString(0); email = rd.GetString(1);
        }
        if (!string.Equals((r.ConfirmName ?? "").Trim(), name.Trim(), StringComparison.Ordinal))
            return Problem(400, "Tasdiqlash uchun korxona nomini aynan kiriting", "confirm_mismatch");
        if (!await reauth.Verify(a.UserId, r.Password, r.Code, ct)) return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");

        DateTime purgeAfter;
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using (c) await using (tx)
        {
            await using (var u = new NpgsqlCommand("""
                update organizations set status='deleting', deleted_at=now(), deletion_requested_at=now(), deletion_requested_by=@u,
                       purge_after = now() + make_interval(days => @d)
                 where id=@o and status='active' returning purge_after
                """, c, tx))
            {
                u.Parameters.AddWithValue("o", a.OrgId); u.Parameters.AddWithValue("u", a.UserId); u.Parameters.AddWithValue("d", Math.Max(0, opt.OrgDeletionGraceDays));
                if (await u.ExecuteScalarAsync(ct) is not DateTime p) return Problem(409, "Korxona allaqachon o'chirilmoqda");
                purgeAfter = p;
            }
            await AuditLog.Append(c, tx, "org.deletion_requested", "organization", a.OrgId.ToString(), new { purgeAfter, graceDays = opt.OrgDeletionGraceDays }, Ip(h), ct);
            await tx.CommitAsync(ct);
        }
        acl.Invalidate(a.OrgId); plans.Invalidate(a.OrgId);
        try
        {
            var baseUrl = (cfg["Auth:AppBaseUrl"] ?? "").TrimEnd('/');
            await mail.Send(email, $"CRM: \"{name}\" korxonasi o'chirishga qo'yildi",
                $"\"{name}\" korxonasi o'chirishga qo'yildi va hozirdan boshlab kirib bo'lmaydi.\n" +
                $"Barcha ma'lumotlar {purgeAfter:yyyy-MM-dd HH:mm} (UTC) da butunlay o'chiriladi.\n" +
                $"Shu vaqtgacha bekor qilish mumkin: tizimga kiring → \"O'chirilish kutilmoqda\" → Bekor qilish.\n{baseUrl}\n", ct);
        }
        catch (Exception e) { log.LogWarning(e, "O'chirish xabari yuborilmadi: {OrgId}", a.OrgId); }
        return Results.Ok(new { status = "deleting", purgeAfter });
    }

    public async Task<IResult> PendingDeletions(ClaimsPrincipal u, CancellationToken ct)
    {
        if (Uid(u) is not { } uid) return Problem(401, "Autentifikatsiya kerak");
        var (c, tx) = await Open(null, uid, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', o.id, 'name', o.name, 'requestedAt', o.deletion_requested_at, 'purgeAfter', o.purge_after)
                     order by o.purge_after), '[]'::jsonb)::text
              from memberships m join organizations o on o.id = m.org_id
             where m.user_id = @u and m.is_owner and o.status = 'deleting' and o.purge_after > now()
            """, c, tx);
        q.Parameters.AddWithValue("u", uid);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> CancelDeletion(Guid orgId, ReauthRequest r, ClaimsPrincipal u, HttpContext h, CancellationToken ct)
    {
        if (Uid(u) is not { } uid) return Problem(401, "Autentifikatsiya kerak");
        var (c0, t0) = await Open(orgId, uid, ct);
        await using (c0) await using (t0)
        {
            await using var q = new NpgsqlCommand("select exists(select 1 from memberships m join organizations o on o.id=m.org_id where m.org_id=@o and m.user_id=@u and m.is_owner and o.status='deleting' and o.purge_after > now())", c0, t0);
            q.Parameters.AddWithValue("o", orgId); q.Parameters.AddWithValue("u", uid);
            if (!(bool)(await q.ExecuteScalarAsync(ct))!) return Problem(404, "O'chirilayotgan korxona topilmadi");
        }
        if (!await reauth.Verify(uid, r.Password, r.Code, ct)) return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");
        var (c, tx) = await Open(orgId, uid, ct);
        await using var _ = c; await using var __ = tx;
        await using (var upd = new NpgsqlCommand("""
            update organizations set status='active', deleted_at=null, deletion_requested_at=null, deletion_requested_by=null, purge_after=null
             where id=@o and status='deleting' and purge_after > now()
            """, c, tx))
        {
            upd.Parameters.AddWithValue("o", orgId);
            if (await upd.ExecuteNonQueryAsync(ct) == 0) return Problem(409, "Korxona allaqachon tozalangan");
        }
        await AuditLog.Append(c, tx, "org.deletion_canceled", "organization", orgId.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        acl.Invalidate(orgId); plans.Invalidate(orgId);
        return Results.Ok(new { status = "active" });
    }
}

/// <summary>
/// Eksport navbatini bajaradi: korxona RLS kontekstida (faqat shu korxona qatorlari ko'rinadi) har bir jadvalni JSON (ixtiyoriy CSV)
/// qilib, hujjat fayllari bilan ZIP'ga yig'adi va saqlashga qo'yadi. Muddati o'tgan arxivlarni o'chiradi.
/// </summary>
public sealed class DataExportWorker(IServiceProvider sp, DataExportOptions opt, StorageOptions storageOpt, ILogger<DataExportWorker> log) : BackgroundService
{
    private static readonly string[] SecretMarks = ["secret", "password", "token", "_hash", "_enc"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (opt.PollSeconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(opt.PollSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Eksport navbati ishlamadi"); }
        }
    }

    /// <summary>Navbatdagi eksportlarni bajaradi va muddati o'tganlarini o'chiradi. Bajarilgan eksportlar soni.</summary>
    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var storage = sp.GetRequiredService<IFileStorage>();
        await Expire(ds, storage, ct);
        var done = 0;
        for (var i = 0; i < 5; i++)
        {
            Guid id, org, user;
            await using (var c = await ds.OpenConnectionAsync(ct))
            await using (var q = new NpgsqlCommand("select id, org_id, requested_by from claim_data_export()", c))
            await using (var r = await q.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct)) break;
                id = r.GetGuid(0); org = r.GetGuid(1); user = r.GetGuid(2);
            }
            try
            {
                var (size, tables, files) = await Build(ds, storage, id, org, user, ct);
                var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
                await using (c) await using (tx)
                {
                    await using var u = new NpgsqlCommand("""
                        update data_exports set status='ready', finished_at=now(), expires_at=now() + make_interval(days => @d), storage_key=@k, size=@s, error=null where id=@id
                        """, c, tx);
                    u.Parameters.AddWithValue("d", Math.Max(1, opt.RetentionDays)); u.Parameters.AddWithValue("k", StorageKeys.Export(org, id));
                    u.Parameters.AddWithValue("s", size); u.Parameters.AddWithValue("id", id);
                    await u.ExecuteNonQueryAsync(ct);
                    await AuditLog.Append(c, tx, "data_export.completed", "data_export", id.ToString(), new { size, tables, files }, null, ct);
                    await tx.CommitAsync(ct);
                }
                done++;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(e, "Eksport tayyorlanmadi: {ExportId}", id);
                var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
                await using (c) await using (tx)
                {
                    await using var u = new NpgsqlCommand("update data_exports set status = case when attempts >= 3 then 'failed' else 'pending' end, error=@e, finished_at=now() where id=@id", c, tx);
                    u.Parameters.AddWithValue("e", "Eksport tayyorlanmadi, qayta urinib ko'ring"); u.Parameters.AddWithValue("id", id);
                    await u.ExecuteNonQueryAsync(ct);
                    await tx.CommitAsync(ct);
                }
            }
        }
        return done;
    }

    private async Task Expire(NpgsqlDataSource ds, IFileStorage storage, CancellationToken ct)
    {
        var due = new List<(Guid Id, Guid Org, string? Key)>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select id, org_id, storage_key from due_expired_exports(100)", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) due.Add((r.GetGuid(0), r.GetGuid(1), r.IsDBNull(2) ? null : r.GetString(2)));
        foreach (var (id, org, key) in due)
        {
            if (key is not null) await storage.DeleteAsync(key, ct);
            var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, null), ct);
            await using (c) await using (tx)
            {
                await using var u = new NpgsqlCommand("update data_exports set status='expired', storage_key=null where id=@id", c, tx);
                u.Parameters.AddWithValue("id", id);
                await u.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
            }
        }
    }

    private static string Ident(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private async Task<(long Size, int Tables, int Files)> Build(NpgsqlDataSource ds, IFileStorage storage, Guid id, Guid org, Guid user, CancellationToken ct)
    {
        var excludedTables = opt.ExcludeTables.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var excludedCols = opt.ExcludeColumns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var path = Path.Combine(storageOpt.WorkDir("exports"), $"{id:N}.zip");
        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var missing = new List<Guid>();
        var files = 0;
        try
        {
            await using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
            {
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
                {
                    // Bitta izchil lahza (REPEATABLE READ) va faqat shu korxona (RLS) ma'lumotlari
                    var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), IsolationLevel.RepeatableRead, ct);
                    await using (c) await using (tx)
                    {
                        var tables = new List<string>();
                        await using (var q = new NpgsqlCommand("""
                            select c.relname from pg_class c join pg_namespace n on n.oid = c.relnamespace and n.nspname = 'public'
                             where c.relkind = 'r' and has_table_privilege(c.oid, 'select')
                               and exists (select 1 from pg_attribute a where a.attrelid = c.oid and a.attname = 'org_id' and not a.attisdropped)
                             order by c.relname
                            """, c, tx))
                        await using (var r = await q.ExecuteReaderAsync(ct))
                            while (await r.ReadAsync(ct)) tables.Add(r.GetString(0));

                        foreach (var t in tables.Where(t => !excludedTables.Contains(t)))
                        {
                            var cols = new List<(string Name, bool Keep)>();
                            await using (var q = new NpgsqlCommand("""
                                select a.attname, format_type(a.atttypid, a.atttypmod) from pg_attribute a
                                 where a.attrelid = ('public.' || quote_ident(@t))::regclass and a.attnum > 0 and not a.attisdropped order by a.attnum
                                """, c, tx))
                            {
                                q.Parameters.AddWithValue("t", t);
                                await using var r = await q.ExecuteReaderAsync(ct);
                                while (await r.ReadAsync(ct))
                                {
                                    var n = r.GetString(0);
                                    var keep = r.GetString(1) != "bytea" && !excludedCols.Contains(n) && !SecretMarks.Any(m => n.Contains(m, StringComparison.OrdinalIgnoreCase));
                                    cols.Add((n, keep));
                                }
                            }
                            var drop = cols.Where(x => !x.Keep).Select(x => x.Name).ToArray();
                            // RLS'ga qo'shimcha aniq shart: faqat eksport qilinayotgan korxona qatorlari
                            counts[t] = await WriteJson(zip, $"data/{t}.json", c, tx, $"select (to_jsonb(t) - @drop::text[])::text from public.{Ident(t)} t where t.org_id = @org", ct, ("drop", drop), ("org", org));
                            if (opt.IncludeCsv)
                                await WriteCsv(zip, $"csv/{t}.csv", c, tx, cols.Where(x => x.Keep).Select(x => x.Name).ToList(), $"public.{Ident(t)}", org, ct);
                        }
                        counts["organization"] = await WriteJson(zip, "data/organization.json", c, tx,
                            "select jsonb_build_object('id', id, 'name', name, 'createdAt', created_at, 'settings', settings)::text from organizations where id = @org", ct, ("org", org));
                        counts["members"] = await WriteJson(zip, "data/members.json", c, tx, """
                            select jsonb_build_object('userId', u.id, 'name', u.name, 'email', u.email, 'isOwner', m.is_owner, 'roleId', m.role_id,
                                   'teamId', m.team_id, 'status', m.status, 'joinedAt', m.created_at)::text
                              from memberships m join users u on u.id = m.user_id where m.org_id = @org order by m.created_at
                            """, ct, ("org", org));
                        counts["role_permissions"] = await WriteJson(zip, "data/role_permissions.json", c, tx,
                            "select to_jsonb(rp)::text from role_permissions rp join roles r on r.id = rp.role_id where r.org_id = @org", ct, ("org", org));

                        var docs = new List<(Guid Id, string Name, string Key)>();
                        await using (var q = new NpgsqlCommand("select id, coalesce(file_name, 'file'), storage_key from documents where org_id = @org and storage_key is not null and deleted_at is null order by created_at", c, tx) { Parameters = { new("org", org) } })
                        await using (var r = await q.ExecuteReaderAsync(ct))
                            while (await r.ReadAsync(ct)) docs.Add((r.GetGuid(0), r.GetString(1), r.GetString(2)));
                        foreach (var (docId, name, key) in docs)
                        {
                            await using var src = await storage.OpenReadAsync(key, ct);
                            if (src is null) { missing.Add(docId); continue; }
                            await using var dst = zip.CreateEntry($"files/{docId:N}-{DocumentFiles.SafeName(name)}", CompressionLevel.Fastest).Open();
                            await src.CopyToAsync(dst, ct);
                            files++;
                        }
                    }
                    await using (var m = zip.CreateEntry("manifest.json", CompressionLevel.Fastest).Open())
                        await JsonSerializer.SerializeAsync(m, new
                        {
                            format = "crm-export/1",
                            exportId = id,
                            orgId = org,
                            generatedAt = DateTime.UtcNow,
                            tables = counts,
                            files,
                            missingFiles = missing,
                            note = "Shifrlangan maydonlar (sirlar, chat xabarlari matni) va xeshlar eksportga kiritilmaydi.",
                        }, new JsonSerializerOptions { WriteIndented = true }, ct);
                }
                fs.Position = 0;
                await storage.PutAsync(StorageKeys.Export(org, id), fs, fs.Length, "application/zip", ct);
                return (fs.Length, counts.Count, files);
            }
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static async Task<long> WriteJson(ZipArchive zip, string entry, NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string Name, object Value)[] pars)
    {
        await using var q = new NpgsqlCommand(sql, c, tx) { CommandTimeout = 900 };
        foreach (var (n, v) in pars) q.Parameters.AddWithValue(n, v);
        await using var dst = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
        await using var w = new StreamWriter(dst, new UTF8Encoding(false));
        await w.WriteAsync("[");
        long n2 = 0;
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                await w.WriteAsync(n2++ == 0 ? "\n" : ",\n");
                await w.WriteAsync(r.GetString(0));
            }
        await w.WriteAsync(n2 == 0 ? "]\n" : "\n]\n");
        return n2;
    }

    private static async Task WriteCsv(ZipArchive zip, string entry, NpgsqlConnection c, NpgsqlTransaction tx, List<string> cols, string table, Guid org, CancellationToken ct)
    {
        if (cols.Count == 0) return;
        await using var q = new NpgsqlCommand($"select {string.Join(", ", cols.Select(x => $"t.{Ident(x)}::text"))} from {table} t where t.org_id = @org", c, tx) { CommandTimeout = 900 };
        q.Parameters.AddWithValue("org", org);
        await using var dst = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
        await using var w = new StreamWriter(dst, new UTF8Encoding(true)); // BOM: Excel UTF-8 ni to'g'ri ochadi
        await w.WriteLineAsync(string.Join(",", cols.Select(Csv)));
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            await w.WriteLineAsync(string.Join(",", Enumerable.Range(0, cols.Count).Select(i => r.IsDBNull(i) ? "" : Csv(r.GetString(i)))));
    }

    /// <summary>CSV qiymati: qo'shtirnoq bilan qochirish; = + - @ bilan boshlanadigan qiymatlar formulaga aylanmasligi uchun ' qo'shiladi.</summary>
    internal static string Csv(string v)
    {
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}

/// <summary>
/// Davriy tozalash: kutish muddati tugagan korxonalarni (fayllari bilan) butunlay o'chiradi va audit saqlash muddatini qo'llaydi.
/// Ikkalasi ham faqat security definer funksiyalar orqali (ilova roli audit_log'ni o'zgartira olmaydi).
/// </summary>
public sealed class DataRightsWorker(IServiceProvider sp, DataRightsOptions opt, ILogger<DataRightsWorker> log) : BackgroundService
{
    public sealed record Result(int OrgsPurged, long AuditRowsDeleted);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (opt.PollSeconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(opt.PollSeconds));
        do
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Ma'lumot tozalash ishlamadi"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<Result> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var storage = sp.GetRequiredService<IFileStorage>();
        var due = new List<Guid>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select * from org_deletion_due(20)", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) due.Add(r.GetGuid(0));
        var purged = 0;
        foreach (var org in due)
        {
            try
            {
                // 1) Atomar egallash ('deleting' → 'purging', muddati o'tgan bo'lsa): shundan keyin bekor qilib bo'lmaydi.
                //    Egallanmasa (bekor qilingan / muddat surilgan) — fayllarga tegilmaydi.
                await using var c = await ds.OpenConnectionAsync(ct);
                await using (var claim = new NpgsqlCommand("select org_purge_claim(@o)", c))
                {
                    claim.Parameters.AddWithValue("o", org);
                    if (!(bool)(await claim.ExecuteScalarAsync(ct))!) continue;
                }
                // 2) Fayllar (xato bo'lsa holat 'purging' qoladi va keyingi safar davom ettiriladi), 3) baza
                await storage.DeletePrefixAsync(StorageKeys.OrgPrefix(org), ct);
                await using var q = new NpgsqlCommand("select org_purge(@o)::text", c) { CommandTimeout = 900 };
                q.Parameters.AddWithValue("o", org);
                if (await q.ExecuteScalarAsync(ct) is string counts) { purged++; log.LogInformation("Korxona tozalandi: {OrgId} {Counts}", org, counts); }
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Korxona tozalanmadi: {OrgId}", org); }
        }

        var orgs = new List<Guid>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select * from audit_retention_orgs()", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) orgs.Add(r.GetGuid(0));
        long deleted = 0;
        foreach (var org in orgs)
        {
            await using var c = await ds.OpenConnectionAsync(ct);
            await using var q = new NpgsqlCommand("select audit_retention_purge(@o)", c) { CommandTimeout = 900 };
            q.Parameters.AddWithValue("o", org);
            deleted += (long)(await q.ExecuteScalarAsync(ct))!;
        }
        return new(purged, deleted);
    }
}

public static class DataRightsEndpoints
{
    public static IServiceCollection AddDataRights(this IServiceCollection s, IConfiguration cfg)
    {
        s.AddSingleton(cfg.GetSection("DataRights").Get<DataRightsOptions>() ?? new DataRightsOptions());
        s.AddSingleton(cfg.GetSection("DataExport").Get<DataExportOptions>() ?? new DataExportOptions());
        s.AddSingleton<DataRightsStore>();
        s.AddSingleton<DataExportWorker>();
        s.AddHostedService(sp => sp.GetRequiredService<DataExportWorker>());
        s.AddSingleton<DataRightsWorker>();
        s.AddHostedService(sp => sp.GetRequiredService<DataRightsWorker>());
        return s;
    }

    public static void MapDataRights(this IEndpointRouteBuilder api)
    {
        api.MapPost("/data-exports", (HttpContext h, DataRightsStore s, CancellationToken ct) => s.RequestExport(h, ct)).RequirePermission("org.export");
        api.MapGet("/data-exports", (HttpContext h, DataRightsStore s, CancellationToken ct) => s.ListExports(h, ct)).RequirePermission("org.export");
        api.MapGet("/data-exports/{id:guid}/download", (Guid id, HttpContext h, DataRightsStore s, CancellationToken ct) => s.DownloadExport(id, h, ct))
            .RequirePermission("org.export").DisableRequestTimeout();

        api.MapGet("/org/data-settings", (HttpContext h, DataRightsStore s, CancellationToken ct) => s.Settings(h, ct)).RequireMember();
        api.MapPut("/org/data-settings", (DataSettingsRequest r, HttpContext h, DataRightsStore s, CancellationToken ct) => s.SetSettings(r, h, ct)).RequireMember();
        api.MapPost("/org/deletion", (OrgDeletionRequest r, HttpContext h, DataRightsStore s, CancellationToken ct) => s.RequestOrgDeletion(r, h, ct))
            .RequireMember().RequireRateLimiting("auth");

        // O'chirilayotgan korxonaga kirib bo'lmaydi: Owner uni faqat shu yo'llar orqali ko'radi va bekor qiladi
        api.MapGet("/account/org-deletions", (ClaimsPrincipal u, DataRightsStore s, CancellationToken ct) => s.PendingDeletions(u, ct)).RequireAuthorization();
        api.MapPost("/account/org-deletions/{orgId:guid}/cancel", (Guid orgId, ReauthRequest r, ClaimsPrincipal u, HttpContext h, DataRightsStore s, CancellationToken ct) =>
            s.CancelDeletion(orgId, r, u, h, ct)).RequireAuthorization().RequireRateLimiting("auth");
    }
}

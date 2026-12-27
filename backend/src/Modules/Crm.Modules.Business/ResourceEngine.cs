using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>
/// Barcha oddiy resurslar uchun yagona amalga oshirish. Har so'rov: (1) ruxsat endpoint filtrida tekshirilgan,
/// (2) korxona RLS kontekstida bajariladi, (3) ko'lam filtri markaziy ScopeFilter'dan olinadi, (4) yozuv audit'ga tushadi.
/// </summary>
public sealed class ResourceEngine(NpgsqlDataSource ds, IPlanService plans)
{
    private const int DefaultLimit = 50, MaxLimit = 200;

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();

    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    private static string SelectList(ResourceDef d)
    {
        var sb = new StringBuilder("t.id as \"id\", t.owner_user_id as \"ownerUserId\", t.team_id as \"teamId\", t.created_at as \"createdAt\", t.updated_at as \"updatedAt\", t.row_version as \"rowVersion\"");
        foreach (var f in d.Fields) sb.Append($", t.{f.Column} as \"{f.Name}\"");
        if (d.ExtraSelect is not null) sb.Append(", ").Append(d.ExtraSelect);
        return sb.ToString();
    }

    // ---------- tekshiruv ----------
    private static (object? Value, string? Error) Parse(Field f, JsonElement el)
    {
        if (f.Type == FieldType.Currency)
        {
            var code = el.ValueKind == JsonValueKind.String ? el.GetString()! : "";
            return code.Length == 3 && code.All(char.IsAsciiLetterUpper) ? (code, null) : (null, $"{f.Name}: 3 ta lotin bosh harfi (ISO 4217)");
        }
        if (el.ValueKind == JsonValueKind.Null)
            return f.Required ? (null, $"{f.Name} majburiy") : (DBNull.Value, null);
        try
        {
            switch (f.Type)
            {
                case FieldType.Text:
                case FieldType.Email:
                    {
                        if (el.ValueKind != JsonValueKind.String) return (null, $"{f.Name} matn bo'lishi kerak");
                        var s = el.GetString()!.Trim();
                        if (s.Length == 0) return f.Required ? (null, $"{f.Name} bo'sh bo'lmasligi kerak") : (DBNull.Value, null);
                        if (s.Length > (f.Type == FieldType.Email ? 254 : f.MaxLength)) return (null, $"{f.Name} juda uzun");
                        if (s.Contains('\0')) return (null, $"{f.Name} noto'g'ri belgi");
                        if (f.Type == FieldType.Email && !(MailAddress.TryCreate(s, out var m) && m.Address == s)) return (null, $"{f.Name} email emas");
                        if (f.Allowed is not null && !f.Allowed.Contains(s)) return (null, $"{f.Name} qiymati ruxsat etilmagan");
                        if (f.Digits != 0 && !(s.All(char.IsAsciiDigit) && (f.Digits > 0 ? s.Length == f.Digits : s.Length <= -f.Digits)))
                            return (null, f.Digits > 0 ? $"{f.Name}: {f.Digits} ta raqam" : $"{f.Name}: faqat raqam (≤{-f.Digits})");
                        if (f.HttpUrl && !(Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")) return (null, $"{f.Name} http/https havola bo'lishi kerak");
                        return (s, null);
                    }
                case FieldType.Int:
                    {
                        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt64(out var n)) return (null, $"{f.Name} butun son bo'lishi kerak");
                        if (n < (f.Min ?? int.MinValue) || n > (f.Max ?? int.MaxValue)) return (null, $"{f.Name} chegaradan tashqarida");
                        return ((int)n, null);
                    }
                case FieldType.Decimal:
                    {
                        if (el.ValueKind != JsonValueKind.Number || !el.TryGetDecimal(out var n)) return (null, $"{f.Name} son bo'lishi kerak");
                        if (n < (f.Min ?? decimal.MinValue) || n > (f.Max ?? decimal.MaxValue)) return (null, $"{f.Name} chegaradan tashqarida");
                        return (Math.Round(n, 4), null); // valyuta kasr xonasigacha bazadagi trigger yaxlitlaydi
                    }
                case FieldType.Date:
                    return el.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(el.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                        ? (dt, null) : (null, $"{f.Name} YYYY-MM-DD bo'lishi kerak");
                case FieldType.Timestamp:
                    return el.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(el.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)
                        ? (ts.ToUniversalTime(), null) : (null, $"{f.Name} sana-vaqt (ISO 8601) bo'lishi kerak");
                case FieldType.Guid:
                    return el.ValueKind == JsonValueKind.String && Guid.TryParse(el.GetString(), out var g) ? (g, null) : (null, $"{f.Name} UUID bo'lishi kerak");
            }
        }
        catch (FormatException) { return (null, $"{f.Name} noto'g'ri"); }
        return (null, $"{f.Name} noto'g'ri");
    }

    private static async Task<(JsonElement? Body, IResult? Error)> ReadBody(HttpContext h)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(h.Request.Body, cancellationToken: h.RequestAborted);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, Problem(400, "JSON obyekt kutilgan"));
            return (doc.RootElement.Clone(), null);
        }
        catch (JsonException) { return (null, Problem(400, "JSON noto'g'ri")); }
    }

    private static IResult? MapDbError(PostgresException e) => e.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation => Problem(409, "Bunday yozuv allaqachon mavjud", "duplicate"),
        PostgresErrorCodes.ForeignKeyViolation => Problem(400, "Bog'langan yozuv topilmadi", "bad_reference"),
        PostgresErrorCodes.RaiseException => Problem(400, e.MessageText),
        PostgresErrorCodes.CheckViolation => Problem(400, "Qiymat ruxsat etilgan chegaradan tashqarida"),
        _ => null,
    };

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    // ---------- ro'yxat ----------
    public async Task<IResult> List(ResourceDef d, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant(d.Prefix + ".read");
        var qs = h.Request.Query;
        var limit = int.TryParse(qs["limit"], out var l) ? Math.Clamp(l, 1, MaxLimit) : DefaultLimit;
        var where = new List<string> { "t.deleted_at is null", ScopeFilter.Where(grant, "t", d.ExtraOwn) };
        var pars = new List<(string, object)>();

        if (qs["q"].ToString() is { Length: > 0 } q && d.Search.Length > 0)
        {
            if (q.Length > 100) return Problem(400, "Qidiruv matni juda uzun");
            where.Add("(" + string.Join(" or ", d.Search.Select(c => $"t.{c}::text ilike @q escape '\\'")) + ")");
            pars.Add(("q", "%" + Escape(q) + "%"));
        }
        foreach (var f in d.Fields.Where(f => f.Filter && qs.ContainsKey(f.Name)))
        {
            var (v, err) = Parse(f, JsonSerializer.SerializeToElement(qs[f.Name].ToString()));
            if (err is not null || v is null || v is DBNull) return Problem(400, err ?? $"{f.Name} filtri noto'g'ri");
            where.Add($"t.{f.Column} = @f_{f.Name}"); pars.Add(($"f_{f.Name}", v));
        }
        var pageMode = int.TryParse(qs["page"], out var pageNo) && pageNo >= 1;
        if (pageMode && (long)pageNo * limit > 10_000) return Problem(400, "Juda chuqur sahifa: qidiruv yoki kursordan foydalaning", "page_too_deep");
        if (!pageMode && qs["cursor"].ToString() is { Length: > 0 } cur)
        {
            if (!TryDecodeCursor(cur, out var ts, out var cid)) return Problem(400, "Kursor noto'g'ri");
            where.Add("(t.created_at, t.id) < (@cur_ts, @cur_id)"); pars.Add(("cur_ts", ts)); pars.Add(("cur_id", cid));
        }

        var sql = $"""
            select (to_jsonb(r) - 'cr' - 'ir')::text, r.cr, r.ir from (
              select {SelectList(d)}, t.created_at as cr, t.id as ir
              from {d.Table} t {d.ExtraJoin} where {string.Join(" and ", where)}
              order by t.created_at desc, t.id desc limit @lim{(pageMode ? " offset @off" : "")}
            ) r order by r.cr desc, r.ir desc
            """;
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        ScopeFilter.Bind(cmd, grant);
        foreach (var (n, v) in pars) cmd.Parameters.AddWithValue(n, v);
        cmd.Parameters.AddWithValue("lim", limit + 1);
        if (pageMode) cmd.Parameters.AddWithValue("off", (pageNo - 1) * limit);
        var rows = new List<(string Json, DateTime Cr, Guid Id)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) rows.Add((r.GetString(0), r.GetDateTime(1), r.GetGuid(2)));
        var more = rows.Count > limit;
        if (more) rows.RemoveAt(rows.Count - 1);
        var next = more ? EncodeCursor(rows[^1].Cr, rows[^1].Id) : null;
        string meta = "";
        if (pageMode)
        {
            // Umumiy son: xuddi shu filtrlar (kursorsiz) bilan, ko'lam doirasida
            var countWhere = string.Join(" and ", where.Where(w => !w.StartsWith("(t.created_at, t.id)")));
            await using var cnt = new NpgsqlCommand($"select count(*) from {d.Table} t where {countWhere}", c, tx);
            ScopeFilter.Bind(cnt, grant);
            foreach (var (n, v) in pars.Where(p => !p.Item1.StartsWith("cur_"))) cnt.Parameters.AddWithValue(n, v);
            var total = (long)(await cnt.ExecuteScalarAsync(ct))!;
            meta = $",\"meta\":{{\"totalItems\":{total},\"totalPages\":{(total + limit - 1) / limit},\"page\":{pageNo},\"limit\":{limit}}}";
        }
        return Json($"{{\"items\":[{string.Join(",", rows.Select(x => x.Json))}],\"nextCursor\":{(next is null ? "null" : JsonSerializer.Serialize(next))}{meta}}}");
    }

    private static string EncodeCursor(DateTime ts, Guid id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ts.Ticks}|{id}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryDecodeCursor(string s, out DateTime ts, out Guid id)
    {
        ts = default; id = default;
        try
        {
            var b64 = s.Replace('-', '+').Replace('_', '/'); b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(b64)).Split('|');
            ts = new DateTime(long.Parse(parts[0]), DateTimeKind.Utc); id = Guid.Parse(parts[1]);
            return parts.Length == 2;
        }
        catch (Exception) { return false; }
    }

    // ---------- bitta yozuv ----------
    public async Task<IResult> Get(ResourceDef d, Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant(d.Prefix + ".read");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var json = await FetchOne(d, c, tx, id, grant, ct);
        return json is null ? Problem(404, "Topilmadi") : Json(json);
    }

    internal static async Task<string?> FetchOne(ResourceDef d, NpgsqlConnection c, NpgsqlTransaction tx, Guid id, AccessGrant grant, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select to_jsonb(r)::text from (select {SelectList(d)} from {d.Table} t {d.ExtraJoin} where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(grant, "t", d.ExtraOwn)}) r", c, tx);
        cmd.Parameters.AddWithValue("id", id);
        ScopeFilter.Bind(cmd, grant);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }

    // ---------- yaratish ----------
    public async Task<IResult> Create(ResourceDef d, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (d.PlanLimit is { } limit && await plans.CheckLimit(a.OrgId, limit, ct: ct) is { } block) return block.ToResult();
        var (body, err) = await ReadBody(h); if (err is not null) return err;
        var cols = new List<string>(); var vals = new List<object>(); var names = new List<string>();
        foreach (var p in body!.Value.EnumerateObject())
        {
            var f = d.Fields.FirstOrDefault(x => x.Name == p.Name && x.Create);
            if (f is null) return Problem(400, $"Noma'lum yoki o'zgartirib bo'lmaydigan maydon: {p.Name}");
            var (v, e) = Parse(f, p.Value); if (e is not null) return Problem(400, e);
            cols.Add(f.Column); vals.Add(v!); names.Add(f.Name);
        }
        var missing = d.Fields.FirstOrDefault(f => f.Create && f.Required && !names.Contains(f.Name));
        if (missing is not null) return Problem(400, $"{missing.Name} majburiy");

        var id = Guid.NewGuid();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        try
        {
            if (await CheckMembers(d, c, tx, a, names, vals, ct) is { } bad) return bad;
            var colSql = string.Join(",", cols.Prepend("team_id").Prepend("owner_user_id").Prepend("org_id").Prepend("id"));
            var parSql = string.Join(",", Enumerable.Range(0, cols.Count).Select(i => $"@p{i}").Prepend("@team").Prepend("@me").Prepend("@org").Prepend("@id"));
            await using var cmd = new NpgsqlCommand($"insert into {d.Table}({colSql}) values ({parSql})", c, tx);
            cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("org", a.OrgId);
            cmd.Parameters.AddWithValue("me", a.UserId); cmd.Parameters.AddWithValue("team", (object?)a.TeamId ?? DBNull.Value);
            for (var i = 0; i < vals.Count; i++) cmd.Parameters.AddWithValue($"p{i}", vals[i]);
            await cmd.ExecuteNonQueryAsync(ct);
            await AuditLog.Append(c, tx, $"{d.Entity}.created", d.Entity, id.ToString(), new { fields = names }, Ip(h), ct);
            var json = await FetchOne(d, c, tx, id, new AccessGrant(a.OrgId, a.UserId, Scope.Org, a.TeamIds), ct); // yaratuvchi o'z yozuvini ko'ra oladi
            await tx.CommitAsync(ct);
            return Json(json ?? "{}", 201);
        }
        catch (PostgresException e) when (MapDbError(e) is { } r) { return r; }
    }

    /// <summary>Mijoz shu foydalanuvchining customers.read ko'lamida ko'rinadimi (boshqa xodimning mijoziga bog'lab, uning nomini ko'rib bo'lmasligi uchun).</summary>
    public static async Task<bool> CustomerReadable(NpgsqlConnection c, NpgsqlTransaction tx, EffectiveAccess a, Guid customerId, CancellationToken ct)
    {
        if (!a.Can("customers.read")) return false;
        var g = a.Grant("customers.read");
        await using var q = new NpgsqlCommand($"select exists(select 1 from customers t where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(g, "t", Resources.Customers.ExtraOwn)})", c, tx);
        q.Parameters.AddWithValue("id", customerId); ScopeFilter.Bind(q, g);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Bitim chaqiruvchining ko'rish doirasida bormi (o'chirilmagan, deals.read qamrovi bo'yicha).</summary>
    public static async Task<bool> DealReadable(NpgsqlConnection c, NpgsqlTransaction tx, EffectiveAccess a, Guid dealId, CancellationToken ct)
    {
        if (!a.Can("deals.read")) return false;
        var g = a.Grant("deals.read");
        await using var q = new NpgsqlCommand($"select exists(select 1 from deals t where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(g, "t", Resources.Deals.ExtraOwn)})", c, tx);
        q.Parameters.AddWithValue("id", dealId); ScopeFilter.Bind(q, g);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    /// <summary>MemberRef maydonlar: ko'rsatilgan foydalanuvchi shu korxonaning faol a'zosi bo'lishi shart.</summary>
    private static async Task<IResult?> CheckMembers(ResourceDef d, NpgsqlConnection c, NpgsqlTransaction tx, EffectiveAccess a, List<string> names, List<object> vals, CancellationToken ct)
    {
        for (var i = 0; i < names.Count; i++)
        {
            var f = d.Fields.First(x => x.Name == names[i]);
            if (vals[i] is DBNull) continue;
            if (f.CustomerRef)
            {
                if (!await CustomerReadable(c, tx, a, (Guid)vals[i], ct)) return Problem(400, $"{f.Name}: mijoz topilmadi yoki sizga ko'rinmaydi", "bad_reference");
                continue;
            }
            if (f.DealRef)
            {
                if (!await DealReadable(c, tx, a, (Guid)vals[i], ct)) return Problem(400, $"{f.Name}: bitim topilmadi yoki sizga ko'rinmaydi", "bad_reference");
                continue;
            }
            if (!f.MemberRef) continue;
            await using var q = new NpgsqlCommand("select exists(select 1 from memberships where org_id=@o and user_id=@u and status='active')", c, tx);
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("u", (Guid)vals[i]);
            if (!(bool)(await q.ExecuteScalarAsync(ct))!) return Problem(400, $"{f.Name}: foydalanuvchi bu korxona a'zosi emas", "bad_reference");
        }
        return null;
    }

    // ---------- tahrirlash ----------
    public async Task<IResult> Update(ResourceDef d, Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var writePerm = d.WritePermission.Length > 0 ? d.WritePermission : d.Prefix + ".write";
        if (!a.Can(writePerm)) return Problem(403, "Ruxsat yo'q", "forbidden");
        var grant = a.Grant(writePerm);
        var (body, err) = await ReadBody(h); if (err is not null) return err;

        var sets = new List<string>(); var vals = new List<object>(); var names = new List<string>(); int? rowVersion = null;
        foreach (var p in body!.Value.EnumerateObject())
        {
            if (p.Name == "rowVersion") { if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var rv)) return Problem(400, "rowVersion butun son"); rowVersion = rv; continue; }
            var f = d.Fields.FirstOrDefault(x => x.Name == p.Name && x.Update);
            if (f is null) return Problem(400, $"Noma'lum yoki o'zgartirib bo'lmaydigan maydon: {p.Name}");
            var (v, e) = Parse(f, p.Value); if (e is not null) return Problem(400, e);
            sets.Add($"{f.Column} = @p{vals.Count}"); vals.Add(v!); names.Add(f.Name);
        }
        if (sets.Count == 0) return Problem(400, "O'zgartiriladigan maydon yo'q");

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        try
        {
            if (await CheckMembers(d, c, tx, a, names, vals, ct) is { } bad) return bad;
            var scopeSql = ScopeFilter.Where(grant, "t", d.ExtraOwn);
            await using var cmd = new NpgsqlCommand($"update {d.Table} t set {string.Join(",", sets)}, row_version = t.row_version + 1, updated_at = now() where t.id=@id and t.deleted_at is null and {scopeSql}{(rowVersion is null ? "" : " and t.row_version=@rv")}", c, tx);
            cmd.Parameters.AddWithValue("id", id);
            ScopeFilter.Bind(cmd, grant);
            for (var i = 0; i < vals.Count; i++) cmd.Parameters.AddWithValue($"p{i}", vals[i]);
            if (rowVersion is { } rvv) cmd.Parameters.AddWithValue("rv", rvv);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                // Yo'q yoki ko'lamdan tashqari (404) — yoki versiya mos emas (409)
                if (rowVersion is not null)
                {
                    await using var chk = new NpgsqlCommand($"select exists(select 1 from {d.Table} t where t.id=@id and t.deleted_at is null and {scopeSql})", c, tx);
                    chk.Parameters.AddWithValue("id", id); ScopeFilter.Bind(chk, grant);
                    if ((bool)(await chk.ExecuteScalarAsync(ct))!) return Problem(409, "Yozuv boshqa joyda o'zgartirilgan, qayta yuklang", "version_conflict");
                }
                return Problem(404, "Topilmadi");
            }
            await AuditLog.Append(c, tx, $"{d.Entity}.updated", d.Entity, id.ToString(), new { fields = names }, Ip(h), ct);
            var json = await FetchOne(d, c, tx, id, grant, ct);
            await tx.CommitAsync(ct);
            return Json(json ?? "{}");
        }
        catch (PostgresException e) when (MapDbError(e) is { } r) { return r; }
    }

    // ---------- egalikni o'zgartirish ----------
    /// <summary>
    /// Faqat jamoa yoki korxona ko'lamida yozish huquqi borlar. Jamoa ko'lamida yangi ega ham shu jamoalardan bo'lishi shart.
    /// Yozuv yangi egasining jamoasiga o'tadi. Bildirishnoma va o'zgarish tarixini DB trigger yozadi.
    /// </summary>
    /// <summary>Mas'ul qilib tanlash mumkin bo'lgan a'zolar: faol, bo'limda yozish huquqi bor; jamoa ko'lamida — o'z jamoasi va o'zi.</summary>
    public async Task<IResult> Assignees(ResourceDef d, HttpContext h, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant(d.Prefix + ".write");
        if (grant.Scope == Scope.Own) return Results.Ok(Array.Empty<object>());
        var members = new List<(Guid Id, string Name)>();
        var (c, tx) = await Open(a, ct);
        await using (c) await using (tx)
        {
            await using var q = new NpgsqlCommand("select m.user_id, u.name from memberships m join users u on u.id=m.user_id where m.org_id=@o and m.status='active' order by u.name", c, tx);
            q.Parameters.AddWithValue("o", a.OrgId);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) members.Add((r.GetGuid(0), r.GetString(1)));
        }
        var result = new List<object>();
        foreach (var (id, name) in members)
        {
            var m = await acl.Get(a.OrgId, id, ct);
            if (m is null || !m.Can(d.Prefix + ".write")) continue;
            if (grant.Scope == Scope.Team && id != a.UserId && !(m.TeamId is { } tt && grant.TeamIds.Contains(tt))) continue;
            result.Add(new { userId = id, name });
        }
        return Results.Ok(result);
    }

    public async Task<IResult> ChangeOwner(ResourceDef d, Guid id, OwnerRequest req, HttpContext h, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access(); var perm = d.Prefix + ".write"; var grant = a.Grant(perm);
        if (grant.Scope == Scope.Own) return Problem(403, "Egalikni o'zgartirish uchun jamoa yoki korxona ko'lami kerak", "reassign_scope");
        var target = await acl.Get(a.OrgId, req.UserId, ct); // faqat faol a'zo uchun qiymat qaytaradi
        if (target is null) return Problem(400, "Foydalanuvchi bu korxona a'zosi emas", "bad_reference");
        // Mas'ul yozuv ustida ishlay olishi kerak (Buxgalter/Kuzatuvchi kabi faqat ko'ruvchi rollar mas'ul bo'lmaydi)
        if (!target.Can(d.Prefix + ".write")) return Problem(400, "Yangi mas'ulda bu bo'limda yozish huquqi yo'q", "owner_no_access");
        if (grant.Scope == Scope.Team && req.UserId != a.UserId && !(target.TeamId is { } tt && grant.TeamIds.Contains(tt)))
            return Problem(403, "Faqat o'z jamoangiz a'zosiga bera olasiz", "reassign_scope");

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var scopeSql = ScopeFilter.Where(grant, "t", d.ExtraOwn);
        Guid previous;
        await using (var q = new NpgsqlCommand($"select owner_user_id from {d.Table} t where t.id=@id and t.deleted_at is null and {scopeSql} for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
            if (await q.ExecuteScalarAsync(ct) is not Guid g) return Problem(404, "Topilmadi");
            previous = g;
        }
        if (previous != req.UserId)
        {
            await using var u = new NpgsqlCommand($"update {d.Table} set owner_user_id=@u, team_id=@team, row_version=row_version+1, updated_at=now() where id=@id", c, tx);
            u.Parameters.AddWithValue("id", id); u.Parameters.AddWithValue("u", req.UserId);
            u.Parameters.AddWithValue("team", (object?)target.TeamId ?? DBNull.Value);
            await u.ExecuteNonQueryAsync(ct);
            await AuditLog.Append(c, tx, $"{d.Entity}.owner_changed", d.Entity, id.ToString(), new { from = previous, to = req.UserId }, Ip(h), ct);
            await tx.CommitAsync(ct);
        }
        return Results.NoContent();
    }

    // ---------- o'chirish (yumshoq) ----------
    public async Task<IResult> Delete(ResourceDef d, Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant(d.Prefix + ".delete");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var scopeSql = ScopeFilter.Where(grant, "t", d.ExtraOwn);
        var guard = d.DeleteGuardSql is null ? "" : $" and {d.DeleteGuardSql}";
        await using var cmd = new NpgsqlCommand($"update {d.Table} t set deleted_at=now(), updated_at=now(), row_version=t.row_version+1 where t.id=@id and t.deleted_at is null and {scopeSql}{guard}", c, tx);
        cmd.Parameters.AddWithValue("id", id); ScopeFilter.Bind(cmd, grant);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
        {
            if (guard.Length > 0)
            {
                await using var chk = new NpgsqlCommand($"select exists(select 1 from {d.Table} t where t.id=@id and t.deleted_at is null and {scopeSql})", c, tx);
                chk.Parameters.AddWithValue("id", id); ScopeFilter.Bind(chk, grant);
                if ((bool)(await chk.ExecuteScalarAsync(ct))!) return Problem(409, d.DeleteGuardMessage ?? "O'chirib bo'lmaydi");
            }
            return Problem(404, "Topilmadi");
        }
        await AuditLog.Append(c, tx, $"{d.Entity}.deleted", d.Entity, id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}

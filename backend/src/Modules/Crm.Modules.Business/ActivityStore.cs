using System.Text;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record ActivityCreate(string Entity, Guid EntityId, string Kind, string? Title, string? Body, DateTimeOffset? OccurredAt);
public sealed record ActivityUpdate(string? Title, string? Body, DateTimeOffset? OccurredAt);

/// <summary>
/// Yozuv tarixi (bazadagi trigger yozgan record_changes) va Faoliyat lentasi.
/// Ko'rish/yozish huquqi ota yozuvning ruxsat va ko'lamidan olinadi.
/// </summary>
public sealed class ActivityStore(NpgsqlDataSource ds)
{
    private static readonly Dictionary<string, (string Table, string Prefix, bool Activities)> Entities = new()
    {
        ["customers"] = ("customers", "customers", true),
        ["leads"] = ("leads", "leads", true),
        ["deals"] = ("deals", "deals", true),
        ["tasks"] = ("tasks", "tasks", false),
        ["products"] = ("products", "products", false),
        ["invoices"] = ("invoices", "invoices", false),
        ["employees"] = ("employees", "employees", false),
        ["documents"] = ("documents", "documents", false),
    };
    private static readonly string[] Kinds = ["note", "call", "meeting", "email"];

    private static IResult Problem(int status, string title) => Results.Json(new { title, status }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();

    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    private static AccessGrant? GrantOrNull(EffectiveAccess a, string code) => a.Permissions.ContainsKey(code) ? a.Grant(code) : null;

    /// <summary>Ota yozuv chaqiruvchiga ko'rinadimi (o'chirilgan ham tarixda ko'rinsin uchun deleted_at tekshirilmaydi).</summary>
    private static async Task<bool> Visible(NpgsqlConnection c, NpgsqlTransaction tx, string table, Guid id, AccessGrant grant, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand($"select 1 from {table} t where t.id=@id and {ScopeFilter.Where(grant, "t")}", c, tx);
        q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
        return await q.ExecuteScalarAsync(ct) is not null;
    }

    // ---------- lenta ----------
    public async Task<IResult> Timeline(string entity, Guid id, int? limit, HttpContext h, CancellationToken ct)
    {
        if (!Entities.TryGetValue(entity, out var e)) return Problem(404, "Noma'lum yozuv turi");
        var a = h.Access();
        var grant = GrantOrNull(a, e.Prefix + ".read");
        if (grant is null) return Problem(403, "Ruxsat yo'q");
        var take = Math.Clamp(limit ?? 100, 1, 300);
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        if (!await Visible(c, tx, e.Table, id, grant, ct)) return Problem(404, "Topilmadi");
        var parts = new List<string>
        {
            """
            select 'change' as type, rc.at, u.name as "actorName", rc.action as kind, null::text as title, null::text as body,
                   rc.changes as data, null::uuid as "activityId", null::uuid as "authorId", false as edited
              from record_changes rc left join users u on u.id = rc.actor_user_id
             where rc.entity = @e and rc.entity_id = @id
            """,
        };
        if (e.Activities)
            parts.Add("""
                select 'activity', ac.occurred_at, u.name, ac.kind, ac.title, ac.body, null::jsonb, ac.id, ac.author_user_id, ac.edited
                  from activities ac left join users u on u.id = ac.author_user_id
                 where ac.entity = @e and ac.entity_id = @id and ac.deleted_at is null
                """);
        if (entity == "deals")
            parts.Add("""
                select 'stage', s.changed_at, u.name, case when s.from_stage is null then 'start' else 'move' end, s.to_stage, s.notes,
                       jsonb_build_object('from', s.from_stage, 'to', s.to_stage, 'lostReason', lr.name), null::uuid, null::uuid, false
                  from deal_stage_history s left join users u on u.id = s.changed_by
                  left join loss_reasons lr on lr.id = s.lost_reason_id and lr.org_id = s.org_id
                 where s.deal_id = @id
                """);
        await using var cmd = new NpgsqlCommand($"""
            select coalesce(jsonb_agg(to_jsonb(r) order by r.at desc), '[]'::jsonb)::text from (
              select * from ({string.Join(" union all ", parts)}) x order by x.at desc limit @lim
            ) r
            """, c, tx);
        cmd.Parameters.AddWithValue("e", e.Table); cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("lim", take);
        return Json((string)(await cmd.ExecuteScalarAsync(ct))!);
    }

    // ---------- faoliyat yaratish ----------
    public async Task<IResult> Create(ActivityCreate r, HttpContext h, CancellationToken ct)
    {
        if (!Entities.TryGetValue(r.Entity ?? "", out var e) || !e.Activities) return Problem(400, "Bu turdagi yozuvga faoliyat qo'shib bo'lmaydi");
        if (!Kinds.Contains(r.Kind)) return Problem(400, "Faoliyat turi noto'g'ri");
        var title = r.Title?.Trim(); var body = r.Body?.Trim();
        if (string.IsNullOrEmpty(title)) title = null; if (string.IsNullOrEmpty(body)) body = null;
        if (title is null && body is null) return Problem(400, "Sarlavha yoki matn kiriting");
        if (title?.Length > 200 || body?.Length > 5000) return Problem(400, "Matn juda uzun");
        var a = h.Access();
        var grant = GrantOrNull(a, e.Prefix + ".write");
        if (grant is null) return Problem(403, "Ruxsat yo'q");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        if (!await Visible(c, tx, e.Table, r.EntityId, grant, ct)) return Problem(404, "Topilmadi");
        await using var cmd = new NpgsqlCommand("""
            insert into activities(org_id, entity, entity_id, kind, title, body, occurred_at, author_user_id)
            values (@o, @e, @id, @k, @t, @b, coalesce(@at, now()), @u) returning id
            """, c, tx);
        cmd.Parameters.AddWithValue("o", a.OrgId); cmd.Parameters.AddWithValue("e", e.Table); cmd.Parameters.AddWithValue("id", r.EntityId);
        cmd.Parameters.AddWithValue("k", r.Kind); cmd.Parameters.AddWithValue("t", (object?)title ?? DBNull.Value);
        cmd.Parameters.AddWithValue("b", (object?)body ?? DBNull.Value); cmd.Parameters.AddWithValue("u", a.UserId);
        cmd.Parameters.Add(new NpgsqlParameter("at", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = (object?)r.OccurredAt?.ToUniversalTime() ?? DBNull.Value });
        var id = (Guid)(await cmd.ExecuteScalarAsync(ct))!;
        await AuditLog.Append(c, tx, "activity.created", "activity", id.ToString(), new { entity = e.Table, r.EntityId, r.Kind }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id }, statusCode: 201);
    }

    private async Task<(string Entity, Guid EntityId, Guid? Author)?> Load(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select entity, entity_id, author_user_id from activities where id=@id and deleted_at is null", c, tx);
        q.Parameters.AddWithValue("id", id);
        await using var rd = await q.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return (rd.GetString(0), rd.GetGuid(1), rd.IsDBNull(2) ? null : rd.GetGuid(2));
    }

    // ---------- tahrirlash (faqat muallif) ----------
    public async Task<IResult> Update(Guid id, ActivityUpdate r, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var title = r.Title?.Trim(); var body = r.Body?.Trim();
        if (string.IsNullOrEmpty(title)) title = null; if (string.IsNullOrEmpty(body)) body = null;
        if (title is null && body is null) return Problem(400, "Sarlavha yoki matn kiriting");
        if (title?.Length > 200 || body?.Length > 5000) return Problem(400, "Matn juda uzun");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var act = await Load(c, tx, id, ct);
        if (act is null) return Problem(404, "Topilmadi");
        var e = Entities[act.Value.Entity];
        var grant = GrantOrNull(a, e.Prefix + ".read");
        if (grant is null || !await Visible(c, tx, e.Table, act.Value.EntityId, grant, ct)) return Problem(404, "Topilmadi");
        if (act.Value.Author != a.UserId) return Problem(403, "Faqat muallif tahrirlay oladi");
        var wgrant = GrantOrNull(a, e.Prefix + ".write");
        if (wgrant is null || !await Visible(c, tx, e.Table, act.Value.EntityId, wgrant, ct)) return Problem(403, "Ruxsat yo'q");
        await using var cmd = new NpgsqlCommand("update activities set title=@t, body=@b, occurred_at=coalesce(@at, occurred_at) where id=@id", c, tx);
        cmd.Parameters.AddWithValue("t", (object?)title ?? DBNull.Value); cmd.Parameters.AddWithValue("b", (object?)body ?? DBNull.Value); cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.Add(new NpgsqlParameter("at", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = (object?)r.OccurredAt?.ToUniversalTime() ?? DBNull.Value });
        await cmd.ExecuteNonQueryAsync(ct);
        await AuditLog.Append(c, tx, "activity.updated", "activity", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- o'chirish (muallif yoki ota yozuv bo'yicha o'chirish huquqi egasi) ----------
    public async Task<IResult> Delete(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var act = await Load(c, tx, id, ct);
        if (act is null) return Problem(404, "Topilmadi");
        var e = Entities[act.Value.Entity];
        var grant = GrantOrNull(a, e.Prefix + ".read");
        if (grant is null || !await Visible(c, tx, e.Table, act.Value.EntityId, grant, ct)) return Problem(404, "Topilmadi");
        if (act.Value.Author != a.UserId)
        {
            // Boshqa birovning yozuvini o'chirish: ota yozuv bo'yicha .delete huquqi va uning ko'lami talab qilinadi
            var del = GrantOrNull(a, e.Prefix + ".delete");
            if (del is null || !await Visible(c, tx, e.Table, act.Value.EntityId, del, ct)) return Problem(403, "Ruxsat yo'q");
        }
        await using var cmd = new NpgsqlCommand("update activities set deleted_at = now() where id=@id", c, tx);
        cmd.Parameters.AddWithValue("id", id); await cmd.ExecuteNonQueryAsync(ct);
        await AuditLog.Append(c, tx, "activity.deleted", "activity", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- tahrir versiyalari ----------
    public async Task<IResult> Versions(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var act = await Load(c, tx, id, ct);
        if (act is null) return Problem(404, "Topilmadi");
        var e = Entities[act.Value.Entity];
        var grant = GrantOrNull(a, e.Prefix + ".read");
        if (grant is null || !await Visible(c, tx, e.Table, act.Value.EntityId, grant, ct)) return Problem(404, "Topilmadi");
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(to_jsonb(r) order by r.at desc), '[]'::jsonb)::text from (
              select v.title, v.body, v.at, u.name as "editedByName" from activity_versions v left join users u on u.id = v.edited_by where v.activity_id = @id
            ) r
            """, c, tx);
        q.Parameters.AddWithValue("id", id);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }
}

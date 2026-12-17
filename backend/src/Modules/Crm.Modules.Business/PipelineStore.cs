using System.Text;
using System.Text.RegularExpressions;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record PipelineCreate(string Name, bool? IsDefault);
public sealed record PipelineUpdate(string? Name, bool? IsDefault);
public sealed record StageCreate(string Name, int? Probability, string? Kind, string? Color);
public sealed record StageUpdate(string? Name, int? Probability, string? Kind, string? Color);
public sealed record StageOrder(List<Guid> Ids);
public sealed record LossReasonRequest(string Name);
public sealed record DealStageRequest(Guid StageId, string? Notes, Guid? LostReasonId, string? LostNote);

/// <summary>Savdo varonkalari, bosqichlar, yo'qotish sabablari, kanban va varonka hisoboti.</summary>
public sealed partial class PipelineStore(NpgsqlDataSource ds, Microsoft.Extensions.Configuration.IConfiguration cfg, IPlanService plans)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")] private static partial Regex HexColor();
    private static readonly string[] Kinds = ["open", "won", "lost"];

    private static async Task Seed(NpgsqlConnection c, NpgsqlTransaction tx, Guid org, CancellationToken ct)
    {
        await using var s = new NpgsqlCommand("select seed_sales_defaults(@o)", c, tx);
        s.Parameters.AddWithValue("o", org); await s.ExecuteNonQueryAsync(ct);
    }

    private static string? CleanName(string? n) { var t = n?.Trim(); return t is { Length: >= 1 and <= 100 } ? t : null; }

    // ---------- varonkalar ----------
    public async Task<IResult> List(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        await Seed(c, tx, a.OrgId, ct);
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(to_jsonb(r) order by r.position, r.name), '[]'::jsonb)::text from (
              select p.id, p.name, p.is_default as "isDefault", p.position,
                coalesce((select jsonb_agg(jsonb_build_object('id', s.id, 'name', s.name, 'position', s.position,
                    'probability', s.probability, 'kind', s.kind, 'color', s.color,
                    'dealCount', (select count(*) from deals d where d.stage_id = s.id and d.deleted_at is null)) order by s.position)
                  from pipeline_stages s where s.pipeline_id = p.id), '[]'::jsonb) as stages
              from pipelines p where p.archived_at is null) r
            """, c, tx);
        var json = (string)(await q.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        return Json(json);
    }

    public async Task<IResult> CreatePipeline(PipelineCreate req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var name = CleanName(req.Name);
        if (name is null) return Problem(400, "Varonka nomi 1–100 belgi bo'lishi kerak");
        if (await plans.CheckLimit(a.OrgId, "pipelines", ct: ct) is { } block) return block.ToResult();
        var id = Guid.NewGuid();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            await Seed(c, tx, a.OrgId, ct);
            if (req.IsDefault == true) await Exec(c, tx, "update pipelines set is_default=false where org_id=@o and is_default", ct, ("o", a.OrgId));
            await Exec(c, tx, "insert into pipelines(id,org_id,name,is_default,position) values (@i,@o,@n,@d,(select coalesce(max(position),0)+1 from pipelines where org_id=@o))",
                ct, ("i", id), ("o", a.OrgId), ("n", name), ("d", req.IsDefault == true));
            await Exec(c, tx, """
                insert into pipeline_stages(org_id,pipeline_id,name,position,probability,kind,color) values
                (@o,@i,'Yangi',0,10,'open','#64748b'),(@o,@i,'Yutildi',1,100,'won','#10b981'),(@o,@i,'Yo''qotildi',2,0,'lost','#ef4444')
                """, ct, ("o", a.OrgId), ("i", id));
            await AuditLog.Append(c, tx, "pipeline.created", "pipeline", id.ToString(), new { name }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Json($"{{\"id\":\"{id}\"}}", 201);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday nomli varonka mavjud", "duplicate"); }
    }

    public async Task<IResult> UpdatePipeline(Guid id, PipelineUpdate req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        string? name = null;
        if (req.Name is not null && (name = CleanName(req.Name)) is null) return Problem(400, "Varonka nomi 1–100 belgi bo'lishi kerak");
        if (req.IsDefault == false) return Problem(400, "Standart varonkani o'chirish uchun boshqasini standart qiling");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            if (!await Exists(c, tx, "select 1 from pipelines where id=@i and archived_at is null", ct, ("i", id))) return Problem(404, "Topilmadi");
            if (req.IsDefault == true)
            {
                await Exec(c, tx, "update pipelines set is_default=false where org_id=@o and is_default and id<>@i", ct, ("o", a.OrgId), ("i", id));
                await Exec(c, tx, "update pipelines set is_default=true where id=@i", ct, ("i", id));
            }
            if (name is not null) await Exec(c, tx, "update pipelines set name=@n where id=@i", ct, ("n", name), ("i", id));
            await AuditLog.Append(c, tx, "pipeline.updated", "pipeline", id.ToString(), new { name, req.IsDefault }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday nomli varonka mavjud", "duplicate"); }
    }

    public async Task<IResult> ArchivePipeline(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        if (!await Exists(c, tx, "select 1 from pipelines where id=@i and archived_at is null", ct, ("i", id))) return Problem(404, "Topilmadi");
        if (await Exists(c, tx, "select 1 from pipelines where id=@i and is_default", ct, ("i", id))) return Problem(409, "Standart varonkani arxivlab bo'lmaydi");
        if (await Exists(c, tx, "select 1 from deals where pipeline_id=@i and deleted_at is null", ct, ("i", id))) return Problem(409, "Avval bitimlarni boshqa varonkaga ko'chiring");
        await Exec(c, tx, "update pipelines set archived_at=now() where id=@i", ct, ("i", id));
        await AuditLog.Append(c, tx, "pipeline.archived", "pipeline", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- bosqichlar ----------
    private static async Task<bool> KindsValid(NpgsqlConnection c, NpgsqlTransaction tx, Guid pipeline, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select count(*) filter (where kind='open') > 0 and count(*) filter (where kind='won') > 0 and count(*) filter (where kind='lost') > 0 from pipeline_stages where pipeline_id=@p", c, tx);
        q.Parameters.AddWithValue("p", pipeline); return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    public async Task<IResult> CreateStage(Guid pipelineId, StageCreate req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var name = CleanName(req.Name);
        if (name is null) return Problem(400, "Bosqich nomi 1–100 belgi bo'lishi kerak");
        var kind = req.Kind ?? "open"; if (!Kinds.Contains(kind)) return Problem(400, "Bosqich turi: open, won yoki lost");
        var prob = req.Probability ?? (kind == "won" ? 100 : kind == "lost" ? 0 : 50); if (prob is < 0 or > 100) return Problem(400, "Ehtimollik 0–100 oralig'ida bo'lishi kerak");
        var color = req.Color ?? "#64748b"; if (!HexColor().IsMatch(color)) return Problem(400, "Rang #RRGGBB ko'rinishida bo'lishi kerak");
        var id = Guid.NewGuid();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            if (!await Exists(c, tx, "select 1 from pipelines where id=@i and archived_at is null", ct, ("i", pipelineId))) return Problem(404, "Varonka topilmadi");
            // Yangi ochiq bosqich yutildi/yo'qotildi dan oldin turadi
            var pos = kind == "open"
                ? await Scalar<int>(c, tx, "select coalesce(max(position)+1, 0) from pipeline_stages where pipeline_id=@p and kind='open'", ct, ("p", pipelineId))
                : await Scalar<int>(c, tx, "select coalesce(max(position)+1, 0) from pipeline_stages where pipeline_id=@p", ct, ("p", pipelineId));
            if (kind == "open") await Exec(c, tx, "update pipeline_stages set position = position + 1 where pipeline_id=@p and kind <> 'open'", ct, ("p", pipelineId));
            await Exec(c, tx, "insert into pipeline_stages(id,org_id,pipeline_id,name,position,probability,kind,color) values (@i,@o,@p,@n,@pos,@pr,@k,@c)",
                ct, ("i", id), ("o", a.OrgId), ("p", pipelineId), ("n", name), ("pos", pos), ("pr", prob), ("k", kind), ("c", color));
            await AuditLog.Append(c, tx, "pipeline.stage_created", "pipeline", pipelineId.ToString(), new { stageId = id, name, kind }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Json($"{{\"id\":\"{id}\"}}", 201);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday nomli bosqich mavjud", "duplicate"); }
    }

    public async Task<IResult> UpdateStage(Guid pipelineId, Guid stageId, StageUpdate req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        string? name = null;
        if (req.Name is not null && (name = CleanName(req.Name)) is null) return Problem(400, "Bosqich nomi 1–100 belgi bo'lishi kerak");
        if (req.Kind is not null && !Kinds.Contains(req.Kind)) return Problem(400, "Bosqich turi: open, won yoki lost");
        if (req.Probability is < 0 or > 100) return Problem(400, "Ehtimollik 0–100 oralig'ida bo'lishi kerak");
        if (req.Color is not null && !HexColor().IsMatch(req.Color)) return Problem(400, "Rang #RRGGBB ko'rinishida bo'lishi kerak");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            var curKind = await Scalar<string?>(c, tx, "select kind from pipeline_stages where id=@s and pipeline_id=@p", ct, ("s", stageId), ("p", pipelineId));
            if (curKind is null) return Problem(404, "Bosqich topilmadi");
            if (req.Kind is not null && req.Kind != curKind)
            {
                if (await Exists(c, tx, "select 1 from deals where stage_id=@s and deleted_at is null", ct, ("s", stageId))) return Problem(409, "Bosqichda bitimlar bor — turini o'zgartirib bo'lmaydi");
            }
            await Exec(c, tx, "update pipeline_stages set name=coalesce(@n,name), probability=coalesce(@pr,probability), kind=coalesce(@k,kind), color=coalesce(@c,color) where id=@s",
                ct, ("n", name), ("pr", req.Probability), ("k", req.Kind), ("c", req.Color), ("s", stageId));
            if (!await KindsValid(c, tx, pipelineId, ct)) return Problem(409, "Varonkada kamida bitta ochiq, yutilgan va yo'qotilgan bosqich bo'lishi kerak");
            if (name is not null) await Exec(c, tx, "update deals set stage=@n where stage_id=@s", ct, ("n", name), ("s", stageId)); // matnli nusxa sinxron
            await AuditLog.Append(c, tx, "pipeline.stage_updated", "pipeline", pipelineId.ToString(), new { stageId, name, req.Probability, req.Kind }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday nomli bosqich mavjud", "duplicate"); }
    }

    public async Task<IResult> DeleteStage(Guid pipelineId, Guid stageId, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        if (!await Exists(c, tx, "select 1 from pipeline_stages where id=@s and pipeline_id=@p", ct, ("s", stageId), ("p", pipelineId))) return Problem(404, "Bosqich topilmadi");
        if (await Exists(c, tx, "select 1 from deals where stage_id=@s and deleted_at is null", ct, ("s", stageId))) return Problem(409, "Bosqichda bitimlar bor — avval ularni ko'chiring");
        try { await Exec(c, tx, "delete from pipeline_stages where id=@s", ct, ("s", stageId)); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { return Problem(409, "Bosqich o'chirilgan bitimlarga bog'langan"); }
        if (!await KindsValid(c, tx, pipelineId, ct)) return Problem(409, "Varonkada kamida bitta ochiq, yutilgan va yo'qotilgan bosqich bo'lishi kerak");
        await AuditLog.Append(c, tx, "pipeline.stage_deleted", "pipeline", pipelineId.ToString(), new { stageId }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public async Task<IResult> ReorderStages(Guid pipelineId, StageOrder req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (req.Ids is null || req.Ids.Count == 0 || req.Ids.Distinct().Count() != req.Ids.Count) return Problem(400, "Bosqichlar ro'yxati noto'g'ri");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        var have = await Scalar<long>(c, tx, "select count(*) from pipeline_stages where pipeline_id=@p", ct, ("p", pipelineId));
        var match = await Scalar<long>(c, tx, "select count(*) from pipeline_stages where pipeline_id=@p and id = any(@ids)", ct, ("p", pipelineId), ("ids", req.Ids.ToArray()));
        if (have != req.Ids.Count || match != have) return Problem(400, "Barcha bosqichlar ko'rsatilishi kerak");
        for (var i = 0; i < req.Ids.Count; i++) await Exec(c, tx, "update pipeline_stages set position=@i where id=@s", ct, ("i", i), ("s", req.Ids[i]));
        await AuditLog.Append(c, tx, "pipeline.stages_reordered", "pipeline", pipelineId.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- yo'qotish sabablari ----------
    public async Task<IResult> LossReasons(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        await Seed(c, tx, a.OrgId, ct);
        await using var q = new NpgsqlCommand("select coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'position', position) order by position, name), '[]'::jsonb)::text from loss_reasons where archived_at is null", c, tx);
        var json = (string)(await q.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        return Json(json);
    }

    public async Task<IResult> CreateLossReason(LossReasonRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var name = CleanName(req.Name);
        if (name is null) return Problem(400, "Sabab nomi 1–100 belgi bo'lishi kerak");
        var id = Guid.NewGuid();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            await Exec(c, tx, "insert into loss_reasons(id,org_id,name,position) values (@i,@o,@n,(select coalesce(max(position),0)+1 from loss_reasons where org_id=@o))", ct, ("i", id), ("o", a.OrgId), ("n", name));
            await AuditLog.Append(c, tx, "loss_reason.created", "loss_reason", id.ToString(), new { name }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Json($"{{\"id\":\"{id}\"}}", 201);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday sabab mavjud", "duplicate"); }
    }

    public async Task<IResult> UpdateLossReason(Guid id, LossReasonRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var name = CleanName(req.Name);
        if (name is null) return Problem(400, "Sabab nomi 1–100 belgi bo'lishi kerak");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            if (await ExecCount(c, tx, "update loss_reasons set name=@n where id=@i and archived_at is null", ct, ("n", name), ("i", id)) == 0) return Problem(404, "Topilmadi");
            await AuditLog.Append(c, tx, "loss_reason.updated", "loss_reason", id.ToString(), new { name }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday sabab mavjud", "duplicate"); }
    }

    public async Task<IResult> ArchiveLossReason(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        if (await ExecCount(c, tx, "update loss_reasons set archived_at=now() where id=@i and archived_at is null", ct, ("i", id)) == 0) return Problem(404, "Topilmadi");
        await AuditLog.Append(c, tx, "loss_reason.archived", "loss_reason", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- bitim bosqichini o'zgartirish ----------
    public async Task<IResult> ChangeStage(Guid id, DealStageRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("deals.write");
        var notes = req.Notes?.Trim(); if (notes is { Length: > 2000 }) return Problem(400, "Izoh juda uzun");
        var lostNote = req.LostNote?.Trim(); if (lostNote is { Length: > 1000 }) return Problem(400, "Yo'qotish izohi juda uzun");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        try
        {
            string? prevName; Guid? prevId;
            await using (var q = new NpgsqlCommand($"select stage, stage_id from deals t where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(grant, "t")} for update", c, tx))
            {
                q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
                await using var r = await q.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return Problem(404, "Topilmadi");
                prevName = r.GetString(0); prevId = r.IsDBNull(1) ? null : r.GetGuid(1);
            }
            if (prevId == req.StageId) return Problem(409, "Bitim allaqachon shu bosqichda");
            string? kind, newName;
            await using (var s = new NpgsqlCommand("select kind, name from pipeline_stages where id=@s", c, tx))
            {
                s.Parameters.AddWithValue("s", req.StageId);
                await using var r = await s.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return Problem(400, "Bosqich topilmadi");
                kind = r.GetString(0); newName = r.GetString(1);
            }
            Guid? reason = null;
            if (kind == "lost")
            {
                if (req.LostReasonId is null) return Problem(400, "Yo'qotish sababini ko'rsating", "lost_reason_required");
                if (!await Exists(c, tx, "select 1 from loss_reasons where id=@r and archived_at is null", ct, ("r", req.LostReasonId.Value))) return Problem(400, "Yo'qotish sababi topilmadi");
                reason = req.LostReasonId;
            }
            else if (req.LostReasonId is not null) return Problem(400, "Yo'qotish sababi faqat 'yo'qotildi' bosqichi uchun");

            await Exec(c, tx, "update deals set stage_id=@s, lost_reason_id=@r, lost_note=@ln, updated_at=now(), row_version=row_version+1 where id=@id",
                ct, ("s", req.StageId), ("r", reason), ("ln", kind == "lost" ? lostNote : null), ("id", id));
            await Exec(c, tx, "insert into deal_stage_history(org_id,deal_id,from_stage,to_stage,from_stage_id,to_stage_id,lost_reason_id,notes,changed_by) values (@o,@d,@f,@t,@fi,@ti,@lr,@n,@u)",
                ct, ("o", a.OrgId), ("d", id), ("f", prevName), ("t", newName), ("fi", prevId), ("ti", req.StageId), ("lr", reason), ("n", notes), ("u", a.UserId));
            await AuditLog.Append(c, tx, "deal.stage_changed", "deal", id.ToString(), new { from = prevName, to = newName, lostReasonId = reason }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { id, stage = newName, stageId = req.StageId, previousStage = prevName, outcome = kind });
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.RaiseException) { return Problem(400, e.MessageText); }
    }

    // ---------- kanban ----------
    public async Task<IResult> Kanban(Guid? pipelineId, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("deals.read");
        var scope = ScopeFilter.Where(grant, "d2");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        await Seed(c, tx, a.OrgId, ct);
        await using var q = new NpgsqlCommand($"""
            with p as (select id, name from pipelines where archived_at is null and (@p::uuid is null and is_default or id = @p::uuid))
            select coalesce(jsonb_build_object(
              'pipeline', (select jsonb_build_object('id', id, 'name', name) from p),
              'stages', (select jsonb_agg(jsonb_build_object(
                  'id', s.id, 'name', s.name, 'color', s.color, 'probability', s.probability, 'kind', s.kind, 'position', s.position,
                  'count', (select count(*) from deals d2 where d2.stage_id = s.id and d2.deleted_at is null and {scope}),
                  'total', (select coalesce(sum({Fx.Base("d2.value", "d2.currency", "d2.closed_at")}),0) from deals d2 where d2.stage_id = s.id and d2.deleted_at is null and {scope}),
                  'deals', coalesce((select jsonb_agg(to_jsonb(x)) from (
                     select d2.id, d2.title, d2.value, d2.currency, d2.stage, d2.stage_id as "stageId", d2.expected_close as "expectedClose",
                            d2.customer_id as "customerId", cu.name as "customerName", d2.outcome, d2.closed_at as "closedAt"
                     from deals d2 left join customers cu on cu.id = d2.customer_id and cu.org_id = d2.org_id
                     where d2.deleted_at is null and d2.stage_id = s.id and {scope}
                     order by d2.updated_at desc limit 50) x), '[]'::jsonb)) order by s.position)
                from pipeline_stages s where s.pipeline_id = (select id from p))
            ), jsonb_build_object())::text
            """, c, tx);
        q.Parameters.AddWithValue("p", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)pipelineId ?? DBNull.Value);
        ScopeFilter.Bind(q, grant);
        q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
        var json = (string)(await q.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        if (json.Contains("\"pipeline\": null")) return Problem(404, "Varonka topilmadi");
        return Json(json);
    }

    // ---------- varonka hisoboti ----------
    public async Task<IResult> Funnel(Guid? pipelineId, int? days, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("deals.read");
        var d = Math.Clamp(days ?? 90, 1, 3650);
        var scope = ScopeFilter.Where(grant, "t");
        var (c, tx) = await Open(a, ct); await using var _ = c; await using var __ = tx;
        await Seed(c, tx, a.OrgId, ct);
        await using var q = new NpgsqlCommand($"""
            with p as (select id, name from pipelines where archived_at is null and (@p::uuid is null and is_default or id = @p::uuid)),
            dl as (select t.id, {Fx.Base("t.value", "t.currency", "t.closed_at")} as value, t.outcome, t.created_at, t.closed_at, t.stage_id, t.lost_reason_id from deals t
                   where t.deleted_at is null and t.pipeline_id = (select id from p) and t.created_at >= now() - make_interval(days => @d) and {scope}),
            h as (select s.deal_id, s.to_stage_id, s.changed_at,
                         lead(s.changed_at) over (partition by s.deal_id order by s.changed_at, s.id) as left_at
                  from deal_stage_history s where s.deal_id in (select id from dl)),
            st as (select ps.id, ps.name, ps.position, ps.kind, ps.color, ps.probability,
                     (select count(*) from dl where dl.stage_id = ps.id) as cnt,
                     (select coalesce(sum(value),0) from dl where dl.stage_id = ps.id) as val,
                     (select count(distinct h.deal_id) from h where h.to_stage_id = ps.id) as entered,
                     (select avg(extract(epoch from (h.left_at - h.changed_at)) / 86400.0) from h where h.to_stage_id = ps.id and h.left_at is not null) as avg_days
                   from pipeline_stages ps where ps.pipeline_id = (select id from p))
            select jsonb_build_object(
              'pipeline', (select jsonb_build_object('id', id, 'name', name) from p),
              'days', @d,
              'stages', coalesce((select jsonb_agg(jsonb_build_object('id', x.id, 'name', x.name, 'kind', x.kind, 'color', x.color, 'probability', x.probability,
                   'count', x.cnt, 'value', x.val, 'entered', x.entered,
                   'conversionFromPrevious', case when x.prev_entered > 0 and x.kind = 'open' then round(x.entered::numeric / x.prev_entered, 4) end,
                   'avgDaysInStage', case when x.avg_days is null then null else round(x.avg_days::numeric, 1) end) order by x.position)
                 from (select st.*, lag(entered) over (partition by kind order by position) as prev_entered from st) x), '[]'::jsonb),
              'totals', (select jsonb_build_object(
                   'created', count(*), 'open', count(*) filter (where outcome = 'open'),
                   'won', count(*) filter (where outcome = 'won'), 'lost', count(*) filter (where outcome = 'lost'),
                   'wonValue', coalesce(sum(value) filter (where outcome = 'won'), 0),
                   'lostValue', coalesce(sum(value) filter (where outcome = 'lost'), 0),
                   'openValue', coalesce(sum(value) filter (where outcome = 'open'), 0),
                   'winRate', case when count(*) filter (where outcome in ('won','lost')) > 0
                                   then round(count(*) filter (where outcome = 'won')::numeric / count(*) filter (where outcome in ('won','lost')), 4) end,
                   'avgCycleDays', round((avg(extract(epoch from (closed_at - created_at)) / 86400.0) filter (where outcome = 'won'))::numeric, 1)) from dl),
              'lostReasons', coalesce((select jsonb_agg(jsonb_build_object('reason', r.name, 'count', r.n, 'value', r.v) order by r.n desc)
                 from (select coalesce(lr.name, 'Sababsiz') as name, count(*) as n, coalesce(sum(dl.value),0) as v
                       from dl left join loss_reasons lr on lr.id = dl.lost_reason_id where dl.outcome = 'lost' group by 1) r), '[]'::jsonb)
            )::text
            """, c, tx);
        q.Parameters.AddWithValue("p", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)pipelineId ?? DBNull.Value);
        q.Parameters.AddWithValue("d", d);
        ScopeFilter.Bind(q, grant);
        q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
        var json = (string)(await q.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        if (json.Contains("\"pipeline\": null")) return Problem(404, "Varonka topilmadi");
        return Json(json);
    }

    // ---------- yordamchilar ----------
    private static void Bind(NpgsqlCommand cmd, (string, object?)[] ps)
    {
        foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
    }
    private static async Task Exec(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string, object?)[] ps) => await ExecCount(c, tx, sql, ct, ps);
    private static async Task<int> ExecCount(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string, object?)[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx); Bind(cmd, ps); return await cmd.ExecuteNonQueryAsync(ct);
    }
    private static async Task<bool> Exists(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string, object?)[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx); Bind(cmd, ps); return await cmd.ExecuteScalarAsync(ct) is not null;
    }
    private static async Task<T> Scalar<T>(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string, object?)[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx); Bind(cmd, ps);
        var v = await cmd.ExecuteScalarAsync(ct); return v is null or DBNull ? default! : (T)v;
    }
}

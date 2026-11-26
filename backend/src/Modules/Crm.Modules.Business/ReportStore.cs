using System.Text;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>
/// Yillik hisobot (oyma-oy). Har ustun o'z ruxsati va ko'lami bilan hisoblanadi; ruxsat bo'lmasa null.
/// Reja butun korxonaga tegishli, shuning uchun faqat to'lovlarni korxona ko'lamida ko'radiganlarga qaytadi.
/// Oy chegarasi Reports:TimeZone bo'yicha (standart Asia/Tashkent).
/// </summary>
public sealed class ReportStore(NpgsqlDataSource ds, IConfiguration cfg)
{
    private static IResult Problem(int status, string title) => Results.Json(new { title, status }, statusCode: status);

    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    public async Task<IResult> Yearly(int? year, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var y = year ?? DateTime.UtcNow.Year;
        if (y is < 2000 or > 2100) return Problem(400, "Yil noto'g'ri");

        // Har ustun: (ruxsat, SQL: month -> qiymat). Ko'lam markaziy ScopeFilter'dan.
        string Monthly(string perm, string table, string dateExpr, string agg, string extra = "true")
        {
            if (!a.Can(perm)) return "null::numeric";
            return $"(select coalesce({agg}, 0) from {table} t where t.deleted_at is null and {extra} and {ScopeFilter.Where(a.Grant(perm), "t")} " +
                   $"and extract(year from {dateExpr}) = @y and extract(month from {dateExpr}) = m)";
        }
        var paid = Monthly("invoices.read", "invoices", "(t.paid_at at time zone @tz)", $"sum({Fx.Base("t.amount", "t.currency", "t.paid_at")})", "t.status = 'Paid'");
        var won = Monthly("deals.read", "deals", "(t.closed_at at time zone @tz)", $"sum({Fx.Base("t.value", "t.currency", "t.closed_at")})", "t.outcome = 'won'");
        var customers = Monthly("customers.read", "customers", "(t.created_at at time zone @tz)", "count(*)");
        var seesTarget = a.ScopeOf("invoices.read") == Scope.Org;
        var target = seesTarget ? "(select to_base(s.amount, s.currency, make_date(@y, m, 1)) from sales_targets s where s.year = @y and s.month = m)" : "null::numeric";

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            select json_agg(json_build_object('month', m, 'paid', {paid}, 'won', {won}, 'newCustomers', {customers}, 'target', {target}) order by m)::text
              from generate_series(1, 12) as m
            """, c, tx);
        q.Parameters.AddWithValue("y", y);
        q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
        q.Parameters.AddWithValue("sc_user", a.UserId);
        q.Parameters.AddWithValue("sc_teams", a.TeamIds.ToArray());
        var months = (string)(await q.ExecuteScalarAsync(ct))!;
        var canEdit = seesTarget && a.Can("org.settings") ? "true" : "false";
        return Results.Content($"{{\"year\":{y},\"canEditTargets\":{canEdit},\"months\":{months}}}", "application/json; charset=utf-8", Encoding.UTF8, 200);
    }

    private static readonly string[] Modules = ["customers", "leads", "deals", "tasks", "invoices", "products", "employees", "documents"];

    /// <summary>
    /// BI ko'rinishi: modullar holati, 30 kunlik o'zgarishlar (record_changes) va xodimlar kesimi.
    /// Har modul o'z ruxsati va ko'lami bilan; ruxsatsiz modul hisobga kirmaydi.
    /// </summary>
    public async Task<IResult> Overview(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var allowed = Modules.Where(m => a.Can(m + ".read")).ToList();
        string Scoped(string m) => ScopeFilter.Where(a.Grant(m + ".read"), "t", m == "tasks" ? "t.assignee_user_id = @sc_user" : null);

        var modules = allowed.Count == 0 ? "select null::text as key, 0::bigint as records, null::timestamptz as last where false" : string.Join(" union all ",
            allowed.Select(m => $"select '{m}' as key, count(*) filter (where t.deleted_at is null) as records, max(t.updated_at) as last from {m} t where {Scoped(m)}"));
        var changes = allowed.Count == 0 ? "select null::uuid as actor, null::timestamptz as at where false" : string.Join(" union all ",
            allowed.Select(m => $"select rc.actor_user_id as actor, rc.at from record_changes rc where rc.entity = '{m}' and rc.at >= now() - interval '60 days' and exists (select 1 from {m} t where t.id = rc.entity_id and {Scoped(m)})"));

        // Xodimlar kesimi: ustun uchun huquq bo'lmasa null
        string Col(string m, string value, string who = "t.owner_user_id", string extra = "true") =>
            a.Can(m + ".read") ? $"(select {value} from {m} t where t.deleted_at is null and {who} = u.id and {extra} and {Scoped(m)})" : "null::numeric";

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            with ch as ({changes}),
            people as (
              select u.id, u.name,
                     {Col("customers", "count(*)")} as customers,
                     {Col("leads", "count(*)")} as leads,
                     {Col("deals", "count(*)", extra: "t.outcome = 'open'")} as open_deals,
                     {Col("deals", $"coalesce(sum({Fx.Base("t.value", "t.currency", "t.closed_at")}), 0)", extra: "t.outcome = 'won'")} as won_value,
                     {Col("tasks", "count(*)", "t.assignee_user_id", "t.status <> 'DONE'")} as open_tasks,
                     {Col("invoices", $"coalesce(sum({Fx.Base("t.amount", "t.currency", "t.paid_at")}), 0)", extra: "t.status = 'Paid'")} as paid
                from memberships ms join users u on u.id = ms.user_id
               where ms.org_id = @org and ms.status = 'active'
            )
            select json_build_object(
              'changes30', (select count(*) from ch where at >= now() - interval '30 days'),
              'changesPrev30', (select count(*) from ch where at < now() - interval '30 days'),
              'activeUsers30', (select count(distinct actor) from ch where at >= now() - interval '30 days'),
              'modules', (select coalesce(json_agg(json_build_object('key', key, 'records', records, 'lastChange', last)), '[]'::json) from ({modules}) m),
              'people', (select coalesce(json_agg(json_build_object('id', id, 'name', name, 'customers', customers, 'leads', leads,
                                  'openDeals', open_deals, 'wonValue', won_value, 'openTasks', open_tasks, 'paid', paid)
                                  order by coalesce(won_value, 0) desc, coalesce(paid, 0) desc, name), '[]'::json)
                           from (select * from people where coalesce(customers, 0) + coalesce(leads, 0) + coalesce(open_deals, 0)
                                   + coalesce(won_value, 0) + coalesce(open_tasks, 0) + coalesce(paid, 0) > 0 limit 50) p)
            )::text
            """, c, tx);
        q.Parameters.AddWithValue("org", a.OrgId);
        q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
        q.Parameters.AddWithValue("sc_user", a.UserId);
        q.Parameters.AddWithValue("sc_teams", a.TeamIds.ToArray());
        var json = (string)(await q.ExecuteScalarAsync(ct))!;
        return Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, 200);
    }

    /// <summary>
    /// Keyingi 6 oy prognozi. Bitimlar: ochiq bitim summasi × bosqich ehtimoli, kutilayotgan yopilish oyi bo'yicha.
    /// Fakturalar: to'lanmaganlari muddat oyi bo'yicha. Sanasi yo'q yoki o'tib ketganlari alohida ("unscheduled", "overdueInvoices").
    /// </summary>
    public async Task<IResult> Forecast(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        const string first = "date_trunc('month', now() at time zone @tz)::date";
        var deals = a.Can("deals.read");
        var open = deals
            ? $"select {Fx.Base("t.value", "t.currency")} as value, s.probability, s.name as stage, s.position, p.name as pipeline, p.position as ppos, t.expected_close from deals t join pipeline_stages s on s.id = t.stage_id join pipelines p on p.id = s.pipeline_id where t.deleted_at is null and t.outcome = 'open' and {ScopeFilter.Where(a.Grant("deals.read"), "t")}"
            : "select 0::numeric as value, 0 as probability, ''::text as stage, 0 as position, ''::text as pipeline, 0 as ppos, null::date as expected_close where false";
        var inv = a.Can("invoices.read");
        var unpaid = inv
            ? $"select {Fx.Base("t.amount", "t.currency")} as amount, t.due_date from invoices t where t.deleted_at is null and t.status = 'Unpaid' and {ScopeFilter.Where(a.Grant("invoices.read"), "t")}"
            : "select 0::numeric as amount, null::date as due_date where false";
        var weighted = deals ? "(select coalesce(round(sum(value * probability / 100.0), 2), 0) from o where date_trunc('month', expected_close) = m)" : "null::numeric";
        var due = inv ? "(select coalesce(sum(amount), 0) from i where date_trunc('month', due_date) = m)" : "null::numeric";

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            with o as ({open}), i as ({unpaid}),
                 months as (select ({first} + make_interval(months => g))::date as m from generate_series(0, 5) g)
            select json_build_object(
              'months', (select json_agg(json_build_object('month', to_char(m, 'YYYY-MM'), 'weightedDeals', {weighted}, 'unpaidInvoices', {due}) order by m) from months),
              'stages', (select coalesce(json_agg(json_build_object('pipeline', pipeline, 'stage', stage, 'probability', probability, 'count', n, 'value', v, 'weighted', w) order by ppos, pipeline, position), '[]'::json)
                           from (select pipeline, ppos, stage, position, probability, count(*) n, sum(value) v, round(sum(value * probability / 100.0), 2) w from o group by 1,2,3,4,5) x),
              'unscheduled', (select json_build_object('count', count(*), 'weighted', coalesce(round(sum(value * probability / 100.0), 2), 0)) from o where expected_close is null or expected_close < {first}),
              'overdueInvoices', (select coalesce(sum(amount), 0) from i where due_date < {first})
            )::text
            """, c, tx);
        q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
        q.Parameters.AddWithValue("sc_user", a.UserId);
        q.Parameters.AddWithValue("sc_teams", a.TeamIds.ToArray());
        var json = (string)(await q.ExecuteScalarAsync(ct))!;
        return Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, 200);
    }

    /// <summary>amount=null rejani o'chiradi.</summary>
    public async Task<IResult> SetTarget(int year, int month, TargetRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (year is < 2000 or > 2100 || month is < 1 or > 12) return Problem(400, "Yil yoki oy noto'g'ri");
        if (req.Amount is < 0 or > 100_000_000_000_000m) return Problem(400, "Summa chegaradan tashqarida");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand(req.Amount is null
            ? "delete from sales_targets where year=@y and month=@m"
            : """
              insert into sales_targets(org_id, year, month, amount, updated_by) values (@o, @y, @m, @a, @u)
              on conflict (org_id, year, month) do update set amount = excluded.amount, currency = excluded.currency, updated_by = excluded.updated_by, updated_at = now()
              """, c, tx);
        q.Parameters.AddWithValue("y", year); q.Parameters.AddWithValue("m", month);
        if (req.Amount is { } amount)
        {
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("u", a.UserId); q.Parameters.AddWithValue("a", amount);
        }
        await q.ExecuteNonQueryAsync(ct);
        await AuditLog.Append(c, tx, "sales_target.set", "sales_target", $"{year}-{month:D2}", new { amount = req.Amount }, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}

public sealed record TargetRequest(decimal? Amount);

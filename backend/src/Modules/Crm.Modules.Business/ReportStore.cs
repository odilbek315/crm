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
        var paid = Monthly("invoices.read", "invoices", "(t.paid_at at time zone @tz)", "sum(t.amount)", "t.status = 'Paid'");
        var won = Monthly("deals.read", "deals", "(t.closed_at at time zone @tz)", "sum(t.value)", "t.outcome = 'won'");
        var customers = Monthly("customers.read", "customers", "(t.created_at at time zone @tz)", "count(*)");
        var seesTarget = a.ScopeOf("invoices.read") == Scope.Org;
        var target = seesTarget ? "(select amount from sales_targets s where s.year = @y and s.month = m)" : "null::numeric";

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

    /// <summary>amount=null rejani o'chiradi.</summary>
    public async Task<IResult> SetTarget(int year, int month, TargetRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (year is < 2000 or > 2100 || month is < 1 or > 12) return Problem(400, "Yil yoki oy noto'g'ri");
        if (req.Amount is < 0 or > 1_000_000_000_000m) return Problem(400, "Summa chegaradan tashqarida");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand(req.Amount is null
            ? "delete from sales_targets where year=@y and month=@m"
            : """
              insert into sales_targets(org_id, year, month, amount, updated_by) values (@o, @y, @m, @a, @u)
              on conflict (org_id, year, month) do update set amount = excluded.amount, updated_by = excluded.updated_by, updated_at = now()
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

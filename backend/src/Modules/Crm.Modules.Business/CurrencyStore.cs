using System.Globalization;
using System.Text;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record RateRequest(string Currency, string Date, decimal Rate);

/// <summary>
/// Valyuta kurslari (qo'lda kiritiladi). Kurs "1 birlik valyuta = N birlik asosiy valyuta" ko'rinishida, sanasi bilan saqlanadi.
/// "missing": yozuvlarda ishlatilgan, lekin asosiy valyutaga kursi yo'q kodlar — ular hisobot yig'indilariga kirmaydi.
/// </summary>
public sealed class CurrencyStore(NpgsqlDataSource ds, IConfiguration cfg)
{
    private static IResult Problem(int status, string title) => Results.Json(new { title, status }, statusCode: status);
    private static bool IsCode(string? s) => s is { Length: 3 } && s.All(char.IsAsciiLetterUpper);
    private static bool TryDate(string? s, out DateOnly d) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    public async Task<IResult> List(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            with used as (
              select currency from customers where deleted_at is null and value > 0
              union select currency from deals where deleted_at is null and value > 0
              union select currency from products where deleted_at is null and (price > 0 or cost > 0)
              union select currency from invoices where deleted_at is null and amount > 0
              union select currency from approvals where deleted_at is null and amount > 0
              union select currency from sales_targets where amount > 0
            )
            select json_build_object(
              'base', org_base_currency(),
              'rates', (select coalesce(json_agg(json_build_object('currency', currency, 'date', rate_date, 'rate', trim_scale(rate), 'source', source,
                           'locked', rate_date < (now() at time zone @tz)::date) order by currency, rate_date desc), '[]'::json)
                          from (select *, row_number() over (partition by currency order by rate_date desc) as n
                                  from exchange_rates where base_currency = org_base_currency()) r where n <= 5),
              'missing', (select coalesce(json_agg(currency order by currency), '[]'::json) from used
                           where fx_rate(currency, org_base_currency(), (now() at time zone @tz)::date) is null)
            )::text
            """, c, tx);
        q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
        return Results.Content((string)(await q.ExecuteScalarAsync(ct))!, "application/json; charset=utf-8", Encoding.UTF8, 200);
    }

    public async Task<IResult> Set(RateRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (!IsCode(req.Currency)) return Problem(400, "Valyuta kodi 3 ta lotin bosh harfi bo'lishi kerak (ISO 4217)");
        if (!TryDate(req.Date, out var date) || date.Year is < 2000 or > 2100) return Problem(400, "Sana YYYY-MM-DD bo'lishi kerak");
        if (req.Rate < 0.000000000001m || req.Rate > 1_000_000_000_000m) return Problem(400, "Kurs musbat son bo'lishi kerak");

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            insert into exchange_rates(org_id, base_currency, currency, rate_date, rate, updated_by)
            select @o, org_base_currency(), @c, @d, @r, @u where @c <> org_base_currency()
            on conflict (org_id, base_currency, currency, rate_date) do update set rate = excluded.rate, source = 'manual', updated_by = excluded.updated_by, updated_at = now()
            """, c, tx);
        q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("c", req.Currency); q.Parameters.AddWithValue("d", date);
        q.Parameters.AddWithValue("r", req.Rate); q.Parameters.AddWithValue("u", a.UserId);
        try { if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(400, "Asosiy valyutaning o'ziga kurs kiritilmaydi"); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.RaiseException) { return Problem(409, e.MessageText); }
        await AuditLog.Append(c, tx, "exchange_rate.set", "exchange_rate", $"{req.Currency}-{req.Date}", new { rate = req.Rate }, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public async Task<IResult> Delete(string currency, string date, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (!IsCode(currency) || !TryDate(date, out var d)) return Problem(400, "Valyuta yoki sana noto'g'ri");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("delete from exchange_rates where base_currency = org_base_currency() and currency = @c and rate_date = @d", c, tx);
        q.Parameters.AddWithValue("c", currency); q.Parameters.AddWithValue("d", d);
        try { if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Topilmadi"); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.RaiseException) { return Problem(409, e.MessageText); }
        await AuditLog.Append(c, tx, "exchange_rate.deleted", "exchange_rate", $"{currency}-{date}", null, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}

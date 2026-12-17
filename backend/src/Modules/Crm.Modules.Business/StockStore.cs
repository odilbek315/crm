using System.Text.Json;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record StockPolicyRequest(string Mode, string? Trigger, bool? AllowNegative, DateTimeOffset? EffectiveFrom);
public sealed record StockSyncItem(Guid? ProductId, string? Sku, decimal Stock);
public sealed record StockSyncRequest(List<StockSyncItem> Items);

/// <summary>
/// Ombor rejimi: off (avvalgidek), crm (faktura qoldiqni ko'chiradi), external (qoldiq tashqi tizimdan).
/// Siyosat tarixda effective_from bilan saqlanadi; har bir faktura yaratilgan paytdagi nusxa bo'yicha ishlaydi.
/// </summary>
public sealed class StockStore(NpgsqlDataSource ds, IPlanService plans)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json) => Results.Content(json, "application/json; charset=utf-8");
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    public static bool IsInsufficient(PostgresException e) => e.SqlState == PostgresErrorCodes.RaiseException && e.Hint == "insufficient_stock";

    // ---------- faktura bilan bog'liq (BusinessStore tranzaksiyasi ichida) ----------
    public static async Task OnInvoiceIssued(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoice, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("""
            with p as (select stock_policy_at(org_id, now()) as pol from invoices where id = @i)
            update invoices set stock_policy = p.pol from p where invoices.id = @i
            returning p.pol->>'mode', p.pol->>'trigger', (p.pol->>'allowNegative')::boolean
            """, c, tx);
        q.Parameters.AddWithValue("i", invoice);
        string mode, trigger; bool allow;
        await using (var r = await q.ExecuteReaderAsync(ct)) { await r.ReadAsync(ct); mode = r.GetString(0); trigger = r.GetString(1); allow = r.GetBoolean(2); }
        if (mode == "crm" && trigger == "issue") await Move(c, tx, invoice, allow, ct);
    }

    public static async Task OnInvoicePaid(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoice, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("""
            select coalesce((stock_policy->>'allowNegative')::boolean, false) from invoices
             where id = @i and stock_applied_at is null and stock_policy->>'mode' = 'crm' and stock_policy->>'trigger' = 'payment'
            """, c, tx);
        q.Parameters.AddWithValue("i", invoice);
        if (await q.ExecuteScalarAsync(ct) is bool allow) await Move(c, tx, invoice, allow, ct);
    }

    private static async Task Move(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoice, bool allowNegative, CancellationToken ct)
    {
        await using var m = new NpgsqlCommand("select invoice_stock_move(@i, -1, @a); update invoices set stock_applied_at = now() where id = @i", c, tx);
        m.Parameters.AddWithValue("i", invoice); m.Parameters.AddWithValue("a", allowNegative);
        await m.ExecuteNonQueryAsync(ct);
    }

    // ---------- siyosat ----------
    public async Task<IResult> Policy(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select jsonb_build_object(
              'current', stock_policy_at(app_org_id(), now()),
              'scheduled', coalesce((select jsonb_agg(jsonb_build_object('mode', mode, 'trigger', trigger_on, 'allowNegative', allow_negative, 'effectiveFrom', effective_from) order by effective_from)
                                       from stock_policies where effective_from > now()), '[]'::jsonb),
              'history', coalesce((select jsonb_agg(x order by x->>'createdAt' desc) from (
                                     select jsonb_build_object('mode', s.mode, 'trigger', s.trigger_on, 'allowNegative', s.allow_negative, 'effectiveFrom', s.effective_from,
                                                               'createdAt', s.created_at, 'createdBy', u.name) as x
                                       from stock_policies s left join users u on u.id = s.created_by
                                      where s.effective_from > '-infinity' order by s.created_at desc limit 20) h), '[]'::jsonb),
              -- "to'langanda" nusxasi bilan hali to'lanmagan fakturalar: rejim almashsa ham shu nusxa bo'yicha qoldiqni kamaytiradi
              'pendingPaymentInvoices', (select count(*) from invoices where deleted_at is null and status = 'Unpaid'
                                           and stock_applied_at is null and stock_policy->>'mode' = 'crm' and stock_policy->>'trigger' = 'payment'),
              'issuedNotPaidInvoices', (select count(*) from invoices where deleted_at is null and status = 'Unpaid' and stock_applied_at is not null)
            )::text
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> SetPolicy(StockPolicyRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (req.Mode is not ("off" or "crm" or "external")) return Problem(400, "Rejim: off, crm yoki external");
        if (req.Mode == "external" && await plans.RequireFeature(a.OrgId, "external_stock", ct) is { } block) return block.ToResult();
        var trigger = req.Trigger ?? "issue";
        if (trigger is not ("issue" or "payment")) return Problem(400, "Faktura qoldiqni qachon kamaytiradi: issue yoki payment");
        var from = req.EffectiveFrom ?? DateTimeOffset.UtcNow;
        if (from < DateTimeOffset.UtcNow.AddMinutes(-1)) return Problem(400, "Siyosatni o'tgan sana bilan kiritib bo'lmaydi");
        if (from > DateTimeOffset.UtcNow.AddYears(1)) return Problem(400, "Sana bir yildan uzoq bo'lmasin");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using (var q = new NpgsqlCommand("insert into stock_policies(org_id, mode, trigger_on, allow_negative, effective_from, created_by) values (@o,@m,@t,@n,@f,@u)", c, tx))
        {
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("m", req.Mode); q.Parameters.AddWithValue("t", trigger);
            q.Parameters.AddWithValue("n", req.AllowNegative ?? false); q.Parameters.AddWithValue("f", from.UtcDateTime); q.Parameters.AddWithValue("u", a.UserId);
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "stock.policy_changed", "organization", a.OrgId.ToString(),
            new { mode = req.Mode, trigger, allowNegative = req.AllowNegative ?? false, effectiveFrom = from }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return await Policy(h, ct);
    }

    // ---------- harakatlar ----------
    public async Task<IResult> Movements(Guid productId, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("products.read");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            select coalesce(jsonb_agg(jsonb_build_object('id', m.id, 'delta', m.delta, 'balance', m.balance, 'reason', m.reason, 'refId', m.ref_id,
                                                         'user', u.name, 'createdAt', m.created_at) order by m.created_at desc), '[]'::jsonb)::text
              from (select * from stock_movements where product_id = @p order by created_at desc limit 200) m
              left join users u on u.id = m.user_id
             where exists (select 1 from products t where t.id = @p and t.deleted_at is null and {ScopeFilter.Where(grant, "t")})
            """, c, tx);
        q.Parameters.AddWithValue("p", productId); ScopeFilter.Bind(q, grant);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    /// <summary>Tashqi ombor tizimi (ERP/WMS) qoldiqni yuboradi — API kalit orqali ham ishlaydi. Mahsulot id yoki SKU bo'yicha.</summary>
    public async Task<IResult> Sync(StockSyncRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("products.write");
        if (req.Items is null || req.Items.Count is < 1 or > 1000) return Problem(400, "1–1000 ta qator yuboring");
        if (req.Items.Any(i => i.ProductId is null && string.IsNullOrWhiteSpace(i.Sku))) return Problem(400, "Har bir qatorda productId yoki sku bo'lishi kerak");
        if (req.Items.Any(i => i.Stock is < -1_000_000_000 or > 1_000_000_000 || decimal.Round(i.Stock, 3) != i.Stock)) return Problem(400, "Qoldiq noto'g'ri (ko'pi bilan 3 kasr xona)");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using (var m = new NpgsqlCommand("select stock_policy_at(app_org_id(), now())->>'mode'", c, tx))
            if ((string?)await m.ExecuteScalarAsync(ct) != "external")
                return Problem(409, "Tashqi qoldiq faqat \"Tashqi tizim\" ombor rejimida qabul qilinadi (Sozlamalar → Ombor)", "stock_mode_not_external");
        await using (var s = new NpgsqlCommand("select set_config('app.stock_reason', 'external_sync', true)", c, tx)) await s.ExecuteNonQueryAsync(ct);
        int updated = 0; var notFound = new List<string>(); var ambiguous = new List<string>();
        foreach (var it in req.Items)
        {
            var key = it.ProductId?.ToString() ?? it.Sku!;
            await using var u = new NpgsqlCommand($"""
                with target as (select t.id from products t where t.deleted_at is null and {ScopeFilter.Where(grant, "t")}
                                  and (case when @id::uuid is not null then t.id = @id::uuid else t.sku = @sku end))
                update products p set stock = @st, updated_at = now(), row_version = p.row_version + 1
                  from target where p.id = target.id and (select count(*) from target) = 1
                returning (select count(*) from target)
                """, c, tx);
            u.Parameters.AddWithValue("id", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)it.ProductId ?? DBNull.Value);
            u.Parameters.AddWithValue("sku", NpgsqlTypes.NpgsqlDbType.Text, (object?)it.Sku ?? DBNull.Value);
            u.Parameters.AddWithValue("st", it.Stock); ScopeFilter.Bind(u, grant);
            if (await u.ExecuteScalarAsync(ct) is long) { updated++; continue; }
            await using var cnt = new NpgsqlCommand($"select count(*) from products t where t.deleted_at is null and {ScopeFilter.Where(grant, "t")} and (case when @id::uuid is not null then t.id = @id::uuid else t.sku = @sku end)", c, tx);
            cnt.Parameters.AddWithValue("id", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)it.ProductId ?? DBNull.Value);
            cnt.Parameters.AddWithValue("sku", NpgsqlTypes.NpgsqlDbType.Text, (object?)it.Sku ?? DBNull.Value); ScopeFilter.Bind(cnt, grant);
            ((long)(await cnt.ExecuteScalarAsync(ct))! == 0 ? notFound : ambiguous).Add(key);
        }
        await AuditLog.Append(c, tx, "stock.synced", "organization", a.OrgId.ToString(), new { updated, notFound = notFound.Count, ambiguous = ambiguous.Count }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { updated, notFound, ambiguous });
    }
}

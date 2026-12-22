using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record CheckoutRequest(string Plan, int Months, string Provider);

/// <summary>
/// Obuna to'lovi: korxona egasi tarif va muddatni tanlaydi → hisob → provayder sahifasi (Payme/Click).
/// Provayder bizga to'lov holatini o'z protokoli bilan yuboradi (Payme Merchant API, Click SHOP API).
/// Kalitlar konfiguratsiyada (Payments:Payme:*, Payments:Click:*); berilmasa provayder o'chiq.
/// </summary>
public sealed class BillingPayments(NpgsqlDataSource ds, IConfiguration cfg, PlanService plans, ILogger<BillingPayments> log)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private const long PaymeTimeoutMs = 12 * 60 * 60 * 1000; // Payme: yaratilgan tranzaksiya 12 soatda bajarilmasa bekor

    private string? PaymeMerchant => cfg["Payments:Payme:MerchantId"] is { Length: > 0 } m ? m : null;
    private string? PaymeKey => cfg["Payments:Payme:Key"] is { Length: > 0 } k ? k : null;
    private string PaymeAccount => cfg["Payments:Payme:AccountField"] ?? "invoice_id";
    private string? ClickService => cfg["Payments:Click:ServiceId"] is { Length: > 0 } s ? s : null;
    private string? ClickMerchant => cfg["Payments:Click:MerchantId"] is { Length: > 0 } s ? s : null;
    private string? ClickSecret => cfg["Payments:Click:SecretKey"] is { Length: > 0 } s ? s : null;
    public bool PaymeEnabled => PaymeMerchant is not null && PaymeKey is not null;
    /// <summary>Provayder so'rovlari faqat shu manzillardan qabul qilinadi (Payments:{Payme|Click}:AllowedIps — IP yoki CIDR, vergul bilan).</summary>
    public bool IpGuard(string provider) => Networks(provider).Count > 0;

    private IReadOnlyList<System.Net.IPNetwork> Networks(string provider)
    {
        var raw = cfg[$"Payments:{provider}:AllowedIps"];
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var list = new List<System.Net.IPNetwork>();
        foreach (var x in raw.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
            if (System.Net.IPNetwork.TryParse(x.Contains('/') ? x : x + (x.Contains(':') ? "/128" : "/32"), out var n)) list.Add(n);
        return list;
    }

    /// <summary>
    /// Ro'yxat berilgan bo'lsa, boshqa manzildan kelgan so'rov rad etiladi. Ro'yxat bo'sh bo'lsa: Production muhitida — rad etiladi
    /// (aniq log bilan; ataylab ochiq qoldirish uchun Payments:AllowAnyIp=true), boshqa muhitlarda — tekshiruv o'chiq (sinov).
    /// </summary>
    private bool SourceAllowed(HttpContext h, string provider)
    {
        var nets = Networks(provider);
        if (nets.Count == 0)
        {
            if (!FailClosed(cfg, IsProduction(h))) return true;
            log.LogError("{Provider} so'rovi rad etildi: Payments:{Provider}:AllowedIps bo'sh (Production). Provayder IP ro'yxatini kiriting yoki Payments:AllowAnyIp=true qiling", provider, provider);
            return false;
        }
        var ip = h.Connection.RemoteIpAddress;
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return nets.Any(n => n.Contains(ip));
    }
    private static bool IsProduction(HttpContext h) =>
        h.RequestServices.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>()?.EnvironmentName == "Production";
    /// <summary>IP ro'yxati bo'sh bo'lganda so'rov rad etiladimi.</summary>
    public static bool FailClosed(IConfiguration cfg, bool production) => production && !cfg.GetValue("Payments:AllowAnyIp", false);

    public bool ClickEnabled => ClickService is not null && ClickMerchant is not null && ClickSecret is not null;

    // ---------- korxona tomoni ----------
    public IResult Providers() => Results.Ok(new { payme = PaymeEnabled, click = ClickEnabled, uzum = false });

    public async Task<IResult> Invoices(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'number', number, 'plan', plan_code, 'months', months, 'amount', amount_uzs, 'status', status,
                     'provider', provider, 'createdAt', created_at, 'paidAt', paid_at, 'periodEnd', period_end) order by created_at desc), '[]'::jsonb)::text
              from (select * from billing_invoices order by created_at desc limit 50) b
            """, c, tx);
        return Results.Content((string)(await q.ExecuteScalarAsync(ct))!, "application/json");
    }

    public async Task<IResult> Checkout(CheckoutRequest r, HttpContext h, CancellationToken ct)
    {
        if (r.Months is < 1 or > 24) return Problem(400, "Muddat 1–24 oy");
        if (r.Provider switch { "payme" => !PaymeEnabled, "click" => !ClickEnabled, _ => true })
            return Problem(409, "Bu to'lov usuli hali ulanmagan", "provider_disabled");
        var plan = (await plans.Catalog(ct)).FirstOrDefault(p => p.Code == r.Plan);
        if (plan is null || plan.PriceMonthlyUzs is not > 0) return Problem(400, "Bu tarifni onlayn to'lab bo'lmaydi (narx belgilanmagan)", "not_purchasable");
        var amount = Math.Round(plan.PriceMonthlyUzs.Value * r.Months, 2);
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        Guid id; long number;
        await using (var q = new NpgsqlCommand("""
            update billing_invoices b set status = 'cancelled' where b.status = 'pending' and b.created_at < now() - interval '1 day'
               and not exists (select 1 from payment_transactions t where t.invoice_id = b.id and t.state = 1
                                 and t.create_time > (extract(epoch from now()) * 1000)::bigint - @ttl);
            insert into billing_invoices(org_id, plan_code, months, amount_uzs, created_by) values (@o, @p, @m, @a, @u) returning id, number
            """, c, tx))
        {
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("p", plan.Code); q.Parameters.AddWithValue("m", r.Months);
            q.Parameters.AddWithValue("a", amount); q.Parameters.AddWithValue("u", a.UserId);
            q.Parameters.AddWithValue("ttl", PaymeTimeoutMs); // faol (to'lanayotgan) tranzaksiyasi bor hisob bekor qilinmaydi
            await using var rd = await q.ExecuteReaderAsync(ct);
            await rd.ReadAsync(ct); id = rd.GetGuid(0); number = rd.GetInt64(1);
        }
        await AuditLog.Append(c, tx, "billing.checkout", "billing_invoice", id.ToString(), new { plan = plan.Code, r.Months, amount, r.Provider }, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        var back = (cfg["Auth:AppBaseUrl"] ?? "http://localhost:5173").TrimEnd('/') + "/settings?tab=billing";
        var tiyin = (long)(amount * 100);
        var url = r.Provider == "payme"
            ? $"{(cfg["Payments:Payme:CheckoutBase"] ?? "https://checkout.paycom.uz").TrimEnd('/')}/" +
              Convert.ToBase64String(Encoding.UTF8.GetBytes($"m={PaymeMerchant};ac.{PaymeAccount}={number};a={tiyin};c={back}"))
            : $"{(cfg["Payments:Click:CheckoutBase"] ?? "https://my.click.uz/services/pay").TrimEnd('/')}?service_id={ClickService}&merchant_id={ClickMerchant}" +
              $"&amount={amount.ToString("0.00", CultureInfo.InvariantCulture)}&transaction_param={number}&return_url={Uri.EscapeDataString(back)}";
        return Results.Json(new { id, number, amount, url }, statusCode: 201);
    }

    // ---------- umumiy: hisob va korxona ulanishi ----------
    private sealed record Inv(Guid Id, long Number, Guid Org, Guid User, string Status, decimal Amount);

    private async Task<Inv?> FindInvoice(long number, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select id from billing_invoices_by_number(@n)", c);
        q.Parameters.AddWithValue("n", number);
        if (await q.ExecuteScalarAsync(ct) is not Guid id) return null;
        return await LoadInvoice(id, ct);
    }

    private async Task<Inv?> LoadInvoice(Guid id, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select org_id, created_by from billing_invoice_owner(@i)", c);
        q.Parameters.AddWithValue("i", id);
        Guid org, user;
        await using (var r = await q.ExecuteReaderAsync(ct)) { if (!await r.ReadAsync(ct)) return null; org = r.GetGuid(0); user = r.GetGuid(1); }
        var (oc, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
        await using var _ = oc; await using var __ = tx;
        await using var q2 = new NpgsqlCommand("select number, status, amount_uzs from billing_invoices where id = @i", oc, tx);
        q2.Parameters.AddWithValue("i", id);
        await using var r2 = await q2.ExecuteReaderAsync(ct);
        return await r2.ReadAsync(ct) ? new(id, r2.GetInt64(0), org, user, r2.GetString(1), r2.GetDecimal(2)) : null;
    }

    // =====================================================================================
    // Payme Merchant API (JSON-RPC 2.0). Har doim HTTP 200; xato — {"error": {code, message:{ru,uz,en}, data}}.
    // =====================================================================================
    private static JsonObject Msg(string uz, string ru, string en) => new() { ["uz"] = uz, ["ru"] = ru, ["en"] = en };
    private static IResult RpcError(JsonNode? id, int code, JsonObject message, string? data = null) =>
        Results.Json(new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = message, ["data"] = data }, ["id"] = id?.DeepClone() });
    private static IResult RpcOk(JsonNode? id, JsonObject result) => Results.Json(new JsonObject { ["result"] = result, ["id"] = id?.DeepClone() });

    public async Task<IResult> Payme(HttpContext h, CancellationToken ct)
    {
        JsonObject req;
        try { req = (await JsonNode.ParseAsync(h.Request.Body, cancellationToken: ct))!.AsObject(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException)
        { return RpcError(null, -32700, Msg("JSON xato", "Ошибка разбора JSON", "Parse error")); }
        var id = req["id"];
        // Avtorizatsiya: Basic base64("Paycom:" + kalit). Kalit konstant vaqtda solishtiriladi.
        var auth = h.Request.Headers.Authorization.ToString();
        var ok = PaymeEnabled && SourceAllowed(h, "Payme") && auth.StartsWith("Basic ", StringComparison.Ordinal);
        if (ok)
        {
            string decoded;
            try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(auth[6..].Trim())); } catch (FormatException) { decoded = ""; }
            var expected = Encoding.UTF8.GetBytes("Paycom:" + PaymeKey);
            ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(decoded), expected);
        }
        if (!ok) return RpcError(id, -32504, Msg("Ruxsat yo'q", "Недостаточно привилегий", "Insufficient privileges"));
        var method = req["method"]?.GetValue<string>();
        var p = req["params"] as JsonObject ?? [];
        try
        {
            return method switch
            {
                "CheckPerformTransaction" => await PaymeCheckPerform(id, p, ct),
                "CreateTransaction" => await PaymeCreate(id, p, ct),
                "PerformTransaction" => await PaymePerform(id, p, ct),
                "CancelTransaction" => await PaymeCancel(id, p, ct),
                "CheckTransaction" => await PaymeCheck(id, p, ct),
                "GetStatement" => await PaymeStatement(id, p, ct),
                _ => RpcError(id, -32601, Msg("Metod topilmadi", "Метод не найден", "Method not found"), method),
            };
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or JsonException or NullReferenceException or KeyNotFoundException)
        {
            return RpcError(id, -32600, Msg("So'rov noto'g'ri", "Неверный запрос", "Invalid request"));
        }
        catch (PostgresException e)
        {
            log.LogError(e, "Payme {Method} bajarilmadi", method);
            return RpcError(id, -32400, Msg("Tizim xatosi", "Системная ошибка", "System error"));
        }
    }

    /// <summary>Hisobni tekshirish (CheckPerform va Create uchun umumiy). null — hammasi joyida.</summary>
    private async Task<(Inv? Inv, IResult? Error)> PaymeValidate(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var account = p["account"]?[PaymeAccount]?.ToString();
        if (account is null || !long.TryParse(account, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return (null, RpcError(id, -31050, Msg("Hisob topilmadi", "Счёт не найден", "Invoice not found"), PaymeAccount));
        var inv = await FindInvoice(number, ct);
        if (inv is null) return (null, RpcError(id, -31050, Msg("Hisob topilmadi", "Счёт не найден", "Invoice not found"), PaymeAccount));
        if (inv.Status != "pending") return (null, RpcError(id, -31051, Msg("Hisob to'langan yoki bekor qilingan", "Счёт уже оплачен или отменён", "Invoice is not payable"), PaymeAccount));
        var amount = p["amount"]!.GetValue<long>();
        if (amount != (long)(inv.Amount * 100)) return (null, RpcError(id, -31001, Msg("Summa noto'g'ri", "Неверная сумма", "Wrong amount")));
        return (inv, null);
    }

    private async Task<IResult> PaymeCheckPerform(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var (inv, err) = await PaymeValidate(id, p, ct);
        if (err is not null) return err;
        if (await ActiveTx(inv!, ct) is not null) return RpcError(id, -31099, Msg("Hisob boshqa to'lov bilan to'lanmoqda", "Счёт оплачивается другой транзакцией", "Invoice is being paid"), PaymeAccount);
        return RpcOk(id, new JsonObject { ["allow"] = true });
    }

    private sealed record Tx(long Id, Guid Org, Guid User, Guid Invoice, string External, long Amount, int State, long? ProviderTime, long Create, long Perform, long Cancel, int? Reason);

    private async Task<Tx?> FindTx(string provider, string external, CancellationToken ct)
    {
        Guid org, user;
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select org_id, created_by from payment_tx_owner(@p, @e)", c))
        {
            q.Parameters.AddWithValue("p", provider); q.Parameters.AddWithValue("e", external);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            org = r.GetGuid(0); user = r.GetGuid(1);
        }
        var (oc, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
        await using var _ = oc; await using var __ = tx;
        await using var q2 = new NpgsqlCommand("""
            select id, invoice_id, amount_tiyin, state, provider_time, create_time, perform_time, cancel_time, reason
              from payment_transactions where provider = @p and external_id = @e
            """, oc, tx);
        q2.Parameters.AddWithValue("p", provider); q2.Parameters.AddWithValue("e", external);
        await using var r2 = await q2.ExecuteReaderAsync(ct);
        if (!await r2.ReadAsync(ct)) return null;
        return new(r2.GetInt64(0), org, user, r2.GetGuid(1), external, r2.GetInt64(2), r2.GetInt32(3), r2.IsDBNull(4) ? null : r2.GetInt64(4),
            r2.GetInt64(5), r2.GetInt64(6), r2.GetInt64(7), r2.IsDBNull(8) ? null : r2.GetInt32(8));
    }

    private async Task<string?> ActiveTx(Inv inv, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(inv.Org, inv.User), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("select external_id from payment_transactions where invoice_id = @i and state = 1 and provider = 'payme' limit 1", c, tx);
        q.Parameters.AddWithValue("i", inv.Id);
        return await q.ExecuteScalarAsync(ct) as string;
    }

    /// <summary>
    /// Tranzaksiya holatini o'zgartirish (ixtiyoriy: obunani qo'llash/qaytarish) — bitta DB tranzaksiyasida.
    /// To'lovni qo'llashda hisob qator qulfi ostida qayta tekshiriladi: hisob endi "pending" bo'lmasa (bekor qilingan / boshqa
    /// to'lov bilan to'langan) — hech narsa o'zgarmaydi va false qaytadi (pul olinib, obuna berilmay qolmasligi uchun provayderga xato).
    /// </summary>
    private async Task<bool> UpdateTx(Tx t, int state, long? perform, long? cancel, int? reason, string? apply, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(t.Org, t.User), ct);
        await using var _ = c; await using var __ = tx;
        if (apply is not null and not "revert")
        {
            await using var lk = new NpgsqlCommand("select status from billing_invoices where id = @i for update", c, tx);
            lk.Parameters.AddWithValue("i", t.Invoice);
            if (await lk.ExecuteScalarAsync(ct) as string != "pending")
            {
                log.LogWarning("To'lov qo'llanmadi: hisob {Invoice} endi pending emas ({Provider} tx {Tx})", t.Invoice, apply, t.External);
                return false;
            }
        }
        await using (var q = new NpgsqlCommand("""
            update payment_transactions set state = @s, perform_time = coalesce(@pf, perform_time), cancel_time = coalesce(@cn, cancel_time), reason = coalesce(@r, reason) where id = @id
            """, c, tx))
        {
            q.Parameters.AddWithValue("s", state); q.Parameters.AddWithValue("id", t.Id);
            q.Parameters.AddWithValue("pf", NpgsqlTypes.NpgsqlDbType.Bigint, (object?)perform ?? DBNull.Value);
            q.Parameters.AddWithValue("cn", NpgsqlTypes.NpgsqlDbType.Bigint, (object?)cancel ?? DBNull.Value);
            q.Parameters.AddWithValue("r", NpgsqlTypes.NpgsqlDbType.Integer, (object?)reason ?? DBNull.Value);
            await q.ExecuteNonQueryAsync(ct);
        }
        if (apply is not null)
        {
            await using var q = new NpgsqlCommand(apply == "revert" ? "select billing_revert_payment(@i)" : "select billing_apply_payment(@i, @p)", c, tx);
            q.Parameters.AddWithValue("i", t.Invoice);
            if (apply != "revert") q.Parameters.AddWithValue("p", apply);
            await q.ExecuteNonQueryAsync(ct);
            await AuditLog.Append(c, tx, apply == "revert" ? "billing.refunded" : "billing.paid", "billing_invoice", t.Invoice.ToString(), new { provider = apply == "revert" ? null : apply, tx = t.External }, null, ct);
        }
        await tx.CommitAsync(ct);
        plans.Invalidate(t.Org);
        return true;
    }

    private static JsonObject TxResult(Tx t) => new() { ["transaction"] = t.Id.ToString(CultureInfo.InvariantCulture), ["state"] = t.State };

    private async Task<IResult> PaymeCreate(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var ext = p["id"]!.GetValue<string>(); var time = p["time"]!.GetValue<long>();
        if (await FindTx("payme", ext, ct) is { } existing)
        {
            if (existing.State != 1) return RpcError(id, -31008, Msg("Amalni bajarib bo'lmaydi", "Невозможно выполнить операцию", "Unable to perform operation"));
            if (NowMs() - existing.Create > PaymeTimeoutMs)
            {
                await UpdateTx(existing, -1, null, NowMs(), 4, null, ct);
                return RpcError(id, -31008, Msg("Tranzaksiya muddati o'tgan", "Транзакция просрочена", "Transaction expired"));
            }
            return RpcOk(id, new JsonObject { ["create_time"] = existing.Create, ["transaction"] = existing.Id.ToString(CultureInfo.InvariantCulture), ["state"] = 1 });
        }
        var (inv, err) = await PaymeValidate(id, p, ct);
        if (err is not null) return err;
        if (await ActiveTx(inv!, ct) is not null) return RpcError(id, -31099, Msg("Hisob boshqa to'lov bilan to'lanmoqda", "Счёт оплачивается другой транзакцией", "Invoice is being paid"), PaymeAccount);
        var now = NowMs();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(inv!.Org, inv.User), ct);
        await using var _ = c; await using var __ = tx;
        long txId;
        await using (var q = new NpgsqlCommand("""
            insert into payment_transactions(org_id, invoice_id, provider, external_id, amount_tiyin, state, provider_time, create_time)
            values (@o, @i, 'payme', @e, @a, 1, @t, @c) returning id
            """, c, tx))
        {
            q.Parameters.AddWithValue("o", inv.Org); q.Parameters.AddWithValue("i", inv.Id); q.Parameters.AddWithValue("e", ext);
            q.Parameters.AddWithValue("a", p["amount"]!.GetValue<long>()); q.Parameters.AddWithValue("t", time); q.Parameters.AddWithValue("c", now);
            txId = (long)(await q.ExecuteScalarAsync(ct))!;
        }
        await tx.CommitAsync(ct);
        return RpcOk(id, new JsonObject { ["create_time"] = now, ["transaction"] = txId.ToString(CultureInfo.InvariantCulture), ["state"] = 1 });
    }

    private async Task<IResult> PaymePerform(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var t = await FindTx("payme", p["id"]!.GetValue<string>(), ct);
        if (t is null) return RpcError(id, -31003, Msg("Tranzaksiya topilmadi", "Транзакция не найдена", "Transaction not found"));
        switch (t.State)
        {
            case 2: return RpcOk(id, new JsonObject { ["transaction"] = t.Id.ToString(CultureInfo.InvariantCulture), ["perform_time"] = t.Perform, ["state"] = 2 });
            case 1:
                if (NowMs() - t.Create > PaymeTimeoutMs)
                {
                    await UpdateTx(t, -1, null, NowMs(), 4, null, ct);
                    return RpcError(id, -31008, Msg("Tranzaksiya muddati o'tgan", "Транзакция просрочена", "Transaction expired"));
                }
                var now = NowMs();
                if (!await UpdateTx(t, 2, now, null, null, "payme", ct))
                    return RpcError(id, -31008, Msg("Hisob to'lab bo'lmaydi (bekor qilingan yoki to'langan)", "Счёт нельзя оплатить (отменён или оплачен)", "Invoice is not payable"));
                return RpcOk(id, new JsonObject { ["transaction"] = t.Id.ToString(CultureInfo.InvariantCulture), ["perform_time"] = now, ["state"] = 2 });
            default: return RpcError(id, -31008, Msg("Amalni bajarib bo'lmaydi", "Невозможно выполнить операцию", "Unable to perform operation"));
        }
    }

    private async Task<IResult> PaymeCancel(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var t = await FindTx("payme", p["id"]!.GetValue<string>(), ct);
        if (t is null) return RpcError(id, -31003, Msg("Tranzaksiya topilmadi", "Транзакция не найдена", "Transaction not found"));
        var reason = p["reason"]?.GetValue<int>();
        if (t.State is -1 or -2) return RpcOk(id, new JsonObject { ["transaction"] = t.Id.ToString(CultureInfo.InvariantCulture), ["cancel_time"] = t.Cancel, ["state"] = t.State });
        var now = NowMs();
        var state = t.State == 2 ? -2 : -1;
        await UpdateTx(t, state, null, now, reason, t.State == 2 ? "revert" : null, ct);
        return RpcOk(id, new JsonObject { ["transaction"] = t.Id.ToString(CultureInfo.InvariantCulture), ["cancel_time"] = now, ["state"] = state });
    }

    private async Task<IResult> PaymeCheck(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var t = await FindTx("payme", p["id"]!.GetValue<string>(), ct);
        if (t is null) return RpcError(id, -31003, Msg("Tranzaksiya topilmadi", "Транзакция не найдена", "Transaction not found"));
        return RpcOk(id, new JsonObject
        {
            ["create_time"] = t.Create,
            ["perform_time"] = t.Perform,
            ["cancel_time"] = t.Cancel,
            ["transaction"] = t.Id.ToString(CultureInfo.InvariantCulture),
            ["state"] = t.State,
            ["reason"] = t.Reason,
        });
    }

    private async Task<IResult> PaymeStatement(JsonNode? id, JsonObject p, CancellationToken ct)
    {
        var list = new JsonArray();
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select s.*, b.number from payment_statement('payme', @f, @t) s join lateral billing_invoice_number(s.invoice_id) b on true", c);
        q.Parameters.AddWithValue("f", p["from"]!.GetValue<long>()); q.Parameters.AddWithValue("t", p["to"]!.GetValue<long>());
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new JsonObject
            {
                ["id"] = r.GetString(0),
                ["time"] = r.IsDBNull(1) ? null : r.GetInt64(1),
                ["amount"] = r.GetInt64(2),
                ["account"] = new JsonObject { [PaymeAccount] = r.GetInt64(10).ToString(CultureInfo.InvariantCulture) },
                ["create_time"] = r.GetInt64(4),
                ["perform_time"] = r.GetInt64(5),
                ["cancel_time"] = r.GetInt64(6),
                ["transaction"] = r.GetInt64(7).ToString(CultureInfo.InvariantCulture),
                ["state"] = r.GetInt32(8),
                ["reason"] = r.IsDBNull(9) ? null : r.GetInt32(9),
            });
        return RpcOk(id, new JsonObject { ["transactions"] = list });
    }

    // =====================================================================================
    // Click SHOP API: Prepare (action=0) va Complete (action=1), form-urlencoded, MD5 imzo.
    // =====================================================================================
    private static IResult ClickReply(IFormCollection f, int error, string note, long? prepareId = null, long? confirmId = null)
    {
        var o = new JsonObject
        {
            ["click_trans_id"] = f["click_trans_id"].ToString(),
            ["merchant_trans_id"] = f["merchant_trans_id"].ToString(),
            ["error"] = error,
            ["error_note"] = note,
        };
        if (prepareId is not null) o["merchant_prepare_id"] = prepareId;
        if (confirmId is not null) o["merchant_confirm_id"] = confirmId;
        return Results.Json(o);
    }

    private static string Md5(string s) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(s)));

    public async Task<IResult> Click(HttpContext h, int action, CancellationToken ct)
    {
        if (!ClickEnabled || !SourceAllowed(h, "Click") || !h.Request.HasFormContentType) return Results.Json(new { error = -8, error_note = "Error in request from click" });
        var f = await h.Request.ReadFormAsync(ct);
        string F(string k) => f[k].ToString();
        if (F("service_id") != ClickService) return ClickReply(f, -8, "Error in request from click");
        if (!int.TryParse(F("action"), out var act) || act != action) return ClickReply(f, -3, "Action not found");
        var prepareParam = action == 1 ? F("merchant_prepare_id") : "";
        var expected = Md5(F("click_trans_id") + F("service_id") + ClickSecret + F("merchant_trans_id") + prepareParam + F("amount") + F("action") + F("sign_time"));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(F("sign_string").ToLowerInvariant())))
            return ClickReply(f, -1, "SIGN CHECK FAILED!");
        if (!long.TryParse(F("merchant_trans_id"), NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return ClickReply(f, -5, "User does not exist");
        var inv = await FindInvoice(number, ct);
        if (inv is null) return ClickReply(f, -5, "User does not exist");
        if (!decimal.TryParse(F("amount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount != inv.Amount)
            return ClickReply(f, -2, "Incorrect parameter amount");
        var ext = F("click_trans_id");
        if (ext.Length is < 1 or > 100) return ClickReply(f, -8, "Error in request from click");

        if (action == 0)
        {
            if (inv.Status == "paid") return ClickReply(f, -4, "Already paid");
            if (inv.Status != "pending") return ClickReply(f, -9, "Transaction cancelled");
            if (await FindTx("click", ext, ct) is { } dup) return ClickReply(f, 0, "Success", prepareId: dup.Id);
            var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(inv.Org, inv.User), ct);
            await using var _ = c; await using var __ = tx;
            await using var q = new NpgsqlCommand("""
                insert into payment_transactions(org_id, invoice_id, provider, external_id, amount_tiyin, state, create_time)
                values (@o, @i, 'click', @e, @a, 1, @c) returning id
                """, c, tx);
            q.Parameters.AddWithValue("o", inv.Org); q.Parameters.AddWithValue("i", inv.Id); q.Parameters.AddWithValue("e", ext);
            q.Parameters.AddWithValue("a", (long)(amount * 100)); q.Parameters.AddWithValue("c", NowMs());
            var pid = (long)(await q.ExecuteScalarAsync(ct))!;
            await tx.CommitAsync(ct);
            return ClickReply(f, 0, "Success", prepareId: pid);
        }

        var t = await FindTx("click", ext, ct);
        if (t is null || !long.TryParse(prepareParam, out var prep) || prep != t.Id || t.Invoice != inv.Id) return ClickReply(f, -6, "Transaction does not exist");
        if (t.State == 2) return ClickReply(f, -4, "Already paid", confirmId: t.Id);
        if (t.State == -1) return ClickReply(f, -9, "Transaction cancelled");
        if (int.TryParse(F("error"), out var clickErr) && clickErr < 0)
        {
            await UpdateTx(t, -1, null, NowMs(), clickErr, null, ct);
            return ClickReply(f, -9, "Transaction cancelled");
        }
        if (inv.Status != "pending") return ClickReply(f, inv.Status == "paid" ? -4 : -9, inv.Status == "paid" ? "Already paid" : "Transaction cancelled");
        if (!await UpdateTx(t, 2, NowMs(), null, null, "click", ct)) return ClickReply(f, -9, "Transaction cancelled");
        return ClickReply(f, 0, "Success", confirmId: t.Id);
    }
}

public static class PaymentEndpoints
{
    public static IServiceCollection AddPayments(this IServiceCollection s) => s.AddSingleton<BillingPayments>();

    public static void MapPayments(this IEndpointRouteBuilder api)
    {
        api.MapGet("/billing/providers", (BillingPayments p) => p.Providers()).RequireMember();
        api.MapGet("/billing/invoices", (HttpContext h, BillingPayments p, CancellationToken ct) => p.Invoices(h, ct)).RequirePermission("org.billing");
        api.MapPost("/billing/checkout", (CheckoutRequest r, HttpContext h, BillingPayments p, CancellationToken ct) => p.Checkout(r, h, ct)).RequirePermission("org.billing");
        // Provayderlar chaqiradi (cookie/CSRF yo'q, o'z imzosi bilan)
        api.MapPost("/public/payments/payme", (HttpContext h, BillingPayments p, CancellationToken ct) => p.Payme(h, ct)).AllowAnonymous().DisableAntiforgery();
        api.MapPost("/public/payments/click/prepare", (HttpContext h, BillingPayments p, CancellationToken ct) => p.Click(h, 0, ct)).AllowAnonymous().DisableAntiforgery();
        api.MapPost("/public/payments/click/complete", (HttpContext h, BillingPayments p, CancellationToken ct) => p.Click(h, 1, ct)).AllowAnonymous().DisableAntiforgery();
    }
}

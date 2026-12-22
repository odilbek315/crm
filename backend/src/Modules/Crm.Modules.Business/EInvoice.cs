using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record RequisitesRequest(string? Tin, string? LegalName, string? LegalAddress, string? BankAccount, string? BankMfo,
    string? VatRegCode, string? Director, string? Accountant);
public sealed record EInvoiceCreate(string? DocNumber, DateOnly? DocDate, string? ContractNumber, DateOnly? ContractDate);
public sealed record EInvoiceStatus(string Status, string? ExternalId, string? Note);

/// <summary>
/// Elektron hisob-faktura (Soliq e-faktura) tayyorlash: rekvizitlar tekshiruvi, provayderdan mustaqil JSON va holat.
/// Provayder (Didox, Faktura.uz) adapteri kalit va API hujjatlari olingach ulanadi; ungacha "manual" — eksport va qo'lda holat.
/// </summary>
public sealed class EInvoiceStore(NpgsqlDataSource ds)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private static object Db(string? s) => string.IsNullOrWhiteSpace(s) ? DBNull.Value : s.Trim();

    // Holatlar: provayder bo'lmaganda foydalanuvchi o'zi belgilaydi (Didox/Faktura.uz kabinetidan ko'rib)
    private static readonly Dictionary<string, string[]> Transitions = new()
    {
        ["draft"] = ["sent", "cancelled"],
        ["sent"] = ["signed", "rejected", "cancelled"],
        ["rejected"] = ["cancelled"],
        ["signed"] = ["cancelled"],
        ["cancelled"] = [],
    };

    // ---------- korxona rekvizitlari ----------
    public async Task<IResult> GetRequisites(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce((select jsonb_build_object('tin', tin, 'legalName', legal_name, 'legalAddress', legal_address, 'bankAccount', bank_account,
                     'bankMfo', bank_mfo, 'vatRegCode', vat_reg_code, 'director', director, 'accountant', accountant) from org_requisites), '{}'::jsonb)::text
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public static string? ValidateRequisites(string? tin, string? account, string? mfo, string? vatReg)
    {
        static bool Digits(string? s, int n) => string.IsNullOrWhiteSpace(s) || (s.Trim().Length == n && s.Trim().All(char.IsAsciiDigit));
        if (!Digits(tin, 9)) return "STIR 9 ta raqam";
        if (!Digits(account, 20)) return "Hisob raqami 20 ta raqam";
        if (!Digits(mfo, 5)) return "Bank MFO 5 ta raqam";
        if (!Digits(vatReg, 12)) return "QQS to'lovchi registratsiya kodi 12 ta raqam";
        return null;
    }

    public async Task<IResult> PutRequisites(RequisitesRequest r, HttpContext h, CancellationToken ct)
    {
        if (ValidateRequisites(r.Tin, r.BankAccount, r.BankMfo, r.VatRegCode) is { } err) return Problem(400, err);
        if ((r.LegalName?.Length ?? 0) > 300 || (r.LegalAddress?.Length ?? 0) > 500 || (r.Director?.Length ?? 0) > 200 || (r.Accountant?.Length ?? 0) > 200)
            return Problem(400, "Matn juda uzun");
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using (var q = new NpgsqlCommand("""
            insert into org_requisites(org_id, tin, legal_name, legal_address, bank_account, bank_mfo, vat_reg_code, director, accountant)
            values (@o, @tin, @n, @ad, @acc, @mfo, @vat, @dir, @accnt)
            on conflict (org_id) do update set tin = excluded.tin, legal_name = excluded.legal_name, legal_address = excluded.legal_address,
              bank_account = excluded.bank_account, bank_mfo = excluded.bank_mfo, vat_reg_code = excluded.vat_reg_code,
              director = excluded.director, accountant = excluded.accountant, updated_at = now()
            """, c, tx))
        {
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("tin", Db(r.Tin)); q.Parameters.AddWithValue("n", Db(r.LegalName));
            q.Parameters.AddWithValue("ad", Db(r.LegalAddress)); q.Parameters.AddWithValue("acc", Db(r.BankAccount)); q.Parameters.AddWithValue("mfo", Db(r.BankMfo));
            q.Parameters.AddWithValue("vat", Db(r.VatRegCode)); q.Parameters.AddWithValue("dir", Db(r.Director)); q.Parameters.AddWithValue("accnt", Db(r.Accountant));
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "org.requisites_updated", "organization", a.OrgId.ToString(), new { r.Tin }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- tekshiruv va JSON ----------
    private sealed record Issue(string Code, string Message);

    /// <summary>Faktura + rekvizitlardan e-faktura tarkibini yig'adi. Xatolar ro'yxati bo'sh bo'lsa — yuborishga tayyor.</summary>
    private static async Task<(JsonObject? Payload, List<Issue> Errors, List<Issue> Warnings)> Build(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoiceId,
        string docNumber, DateOnly docDate, string? contractNumber, DateOnly? contractDate, CancellationToken ct)
    {
        var errors = new List<Issue>(); var warnings = new List<Issue>();
        await using var q = new NpgsqlCommand("""
            select jsonb_build_object(
              'invoice', (select jsonb_build_object('currency', i.currency, 'vatMode', i.vat_mode, 'vatRate', i.vat_rate, 'amount', i.amount, 'vatAmount', i.vat_amount,
                         'toUzs', case when i.currency = 'UZS' then 1
                                       else coalesce(i.fx_rate * case when i.fx_base = 'UZS' then 1 else fx_rate(i.fx_base, 'UZS', @d) end, fx_rate(i.currency, 'UZS', @d)) end,
                         'customerId', i.customer_id) from invoices i where i.id = @id and i.deleted_at is null),
              'seller', (select to_jsonb(r) from org_requisites r),
              'orgName', (select name from organizations where id = app_org_id()),
              'buyer', (select jsonb_build_object('name', coalesce(cu.legal_name, cu.company, cu.name), 'tin', cu.tin, 'pinfl', cu.pinfl, 'address', cu.legal_address,
                         'account', cu.bank_account, 'mfo', cu.bank_mfo, 'vatRegCode', cu.vat_reg_code)
                          from invoices i join customers cu on cu.id = i.customer_id where i.id = @id),
              'items', (select coalesce(jsonb_agg(jsonb_build_object('name', coalesce(p.name, it.description), 'mxik', p.mxik_code, 'package', p.package_code,
                         'unit', p.unit_name, 'qty', it.quantity, 'price', it.unit_price, 'productId', it.product_id) order by it.line_no), '[]'::jsonb)
                          from invoice_items it left join products p on p.id = it.product_id where it.invoice_id = @id))::text
            """, c, tx);
        q.Parameters.AddWithValue("id", invoiceId); q.Parameters.AddWithValue("d", docDate);
        var src = JsonNode.Parse((string)(await q.ExecuteScalarAsync(ct))!)!.AsObject();
        if (src["invoice"] is not JsonObject inv) return (null, [new("not_found", "Faktura topilmadi")], warnings);

        string? S(JsonNode? n, string k) => n?[k] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
        var seller = src["seller"] as JsonObject; var buyer = src["buyer"] as JsonObject;
        var vatMode = S(inv, "vatMode") ?? "none";
        var vatRate = inv["vatRate"]?.GetValue<decimal>() ?? 0;
        // Sotuvchi
        if (S(seller, "tin") is null) errors.Add(new("seller_tin", "Korxona STIR kiritilmagan (Sozlamalar → Korxona → Rekvizitlar)"));
        if (S(seller, "legal_name") is null) errors.Add(new("seller_name", "Korxonaning yuridik nomi kiritilmagan"));
        if (S(seller, "legal_address") is null) errors.Add(new("seller_address", "Korxona manzili kiritilmagan"));
        if (S(seller, "bank_account") is null || S(seller, "bank_mfo") is null) errors.Add(new("seller_bank", "Korxona hisob raqami va MFO kiritilmagan"));
        if (vatMode != "none" && S(seller, "vat_reg_code") is null) errors.Add(new("seller_vat", "QQS to'lovchi registratsiya kodi kiritilmagan (QQS li faktura)"));
        if (S(seller, "director") is null) warnings.Add(new("seller_director", "Rahbar F.I.Sh. kiritilmagan"));
        // Xaridor
        if (buyer is null) errors.Add(new("buyer", "Fakturada mijoz yo'q"));
        else
        {
            if (S(buyer, "tin") is null && S(buyer, "pinfl") is null) errors.Add(new("buyer_tin", "Mijozning STIR yoki JSHSHIR kiritilmagan"));
            if (S(buyer, "address") is null) warnings.Add(new("buyer_address", "Mijoz manzili kiritilmagan"));
        }
        // Valyuta
        var rate = inv["toUzs"] is JsonValue rv && rv.TryGetValue<decimal>(out var r0) ? r0 : (decimal?)null;
        if (rate is null) errors.Add(new("currency", $"{S(inv, "currency")} → UZS kursi topilmadi (e-faktura so'mda)"));
        else if (S(inv, "currency") != "UZS") warnings.Add(new("currency", $"Faktura {S(inv, "currency")} da — so'mga {rate.Value.ToString("0.####", CultureInfo.InvariantCulture)} kursida o'tkaziladi"));
        // Qatorlar
        var items = src["items"]!.AsArray();
        if (items.Count == 0) errors.Add(new("items", "Fakturada qator yo'q"));
        var lines = new JsonArray(); decimal tDelivery = 0, tVat = 0, tTotal = 0; var n = 0;
        foreach (var it in items)
        {
            n++;
            var name = S(it, "name") ?? $"#{n}";
            if (S(it, "productId") is null) errors.Add(new("item_product", $"{n}-qator \"{name}\": katalogdagi mahsulot emas — MXIK kodi yo'q"));
            else
            {
                if (S(it, "mxik") is null) errors.Add(new("item_mxik", $"{n}-qator \"{name}\": MXIK (IKPU) kodi kiritilmagan"));
                if (S(it, "package") is null) errors.Add(new("item_package", $"{n}-qator \"{name}\": o'lchov birligi (qadoq) kodi kiritilmagan"));
            }
            var qty = it!["qty"]!.GetValue<decimal>();
            var price = Math.Round(it["price"]!.GetValue<decimal>() * (rate ?? 0), 2);
            var sum = Math.Round(qty * price, 2);
            decimal delivery, vat, total;
            switch (vatMode)
            {
                case "included": vat = Math.Round(sum * vatRate / (100 + vatRate), 2); delivery = sum - vat; total = sum; break;
                case "added": vat = Math.Round(sum * vatRate / 100, 2); delivery = sum; total = sum + vat; break;
                default: vat = 0; delivery = sum; total = sum; break;
            }
            tDelivery += delivery; tVat += vat; tTotal += total;
            lines.Add(new JsonObject
            {
                ["ordNo"] = n,
                ["name"] = name,
                ["catalogCode"] = S(it, "mxik"),
                ["packageCode"] = S(it, "package"),
                ["unitName"] = S(it, "unit"),
                ["count"] = qty,
                ["price"] = vatMode == "included" && qty != 0 ? Math.Round(delivery / qty, 2) : price,
                ["deliverySum"] = delivery,
                ["vatRate"] = vatMode == "none" ? null : vatRate,
                ["vatSum"] = vat,
                ["deliverySumWithVat"] = total,
                ["withoutVat"] = vatMode == "none",
            });
        }
        if (docNumber.Length is < 1 or > 50) errors.Add(new("doc_number", "Hujjat raqami 1–50 belgi"));
        if (string.IsNullOrWhiteSpace(contractNumber)) warnings.Add(new("contract", "Shartnoma raqami va sanasi kiritilmagan"));

        var payload = new JsonObject
        {
            ["schema"] = "crm.einvoice.v1",
            ["facturaType"] = "standard",
            ["facturaDoc"] = new JsonObject { ["number"] = docNumber, ["date"] = docDate.ToString("yyyy-MM-dd") },
            ["contractDoc"] = new JsonObject { ["number"] = contractNumber, ["date"] = contractDate?.ToString("yyyy-MM-dd") },
            ["seller"] = new JsonObject
            {
                ["tin"] = S(seller, "tin"),
                ["name"] = S(seller, "legal_name") ?? S(src, "orgName"),
                ["address"] = S(seller, "legal_address"),
                ["account"] = S(seller, "bank_account"),
                ["bankId"] = S(seller, "bank_mfo"),
                ["vatRegCode"] = S(seller, "vat_reg_code"),
                ["director"] = S(seller, "director"),
                ["accountant"] = S(seller, "accountant"),
            },
            ["buyer"] = new JsonObject
            {
                ["tin"] = S(buyer, "tin"),
                ["pinfl"] = S(buyer, "pinfl"),
                ["name"] = S(buyer, "name"),
                ["address"] = S(buyer, "address"),
                ["account"] = S(buyer, "account"),
                ["bankId"] = S(buyer, "mfo"),
                ["vatRegCode"] = S(buyer, "vatRegCode"),
            },
            ["currency"] = "UZS",
            ["products"] = lines,
            ["totals"] = new JsonObject { ["deliverySum"] = tDelivery, ["vatSum"] = tVat, ["deliverySumWithVat"] = tTotal },
        };
        return (payload, errors, warnings);
    }

    private static async Task<string> NextNumber(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select count(*) + 1 from invoice_einvoices", c, tx);
        return ((long)(await q.ExecuteScalarAsync(ct))!).ToString(CultureInfo.InvariantCulture);
    }

    private static JsonObject Issues(List<Issue> errors, List<Issue> warnings) => new()
    {
        ["ready"] = errors.Count == 0,
        ["errors"] = new JsonArray([.. errors.Select(e => (JsonNode)new JsonObject { ["code"] = e.Code, ["message"] = e.Message })]),
        ["warnings"] = new JsonArray([.. warnings.Select(e => (JsonNode)new JsonObject { ["code"] = e.Code, ["message"] = e.Message })]),
    };

    /// <summary>Holat + tekshiruv + ko'rinish. Hujjat bo'lsa — saqlangan nusxa, bo'lmasa — hozirgi ma'lumotdan yig'ilgan qoralama.</summary>
    public async Task<IResult> Get(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        if (!await Visible(c, tx, id, h, ct)) return Problem(404, "Faktura topilmadi");
        JsonObject? doc = null;
        await using (var q = new NpgsqlCommand("""
            select jsonb_build_object('provider', provider, 'status', status, 'docNumber', doc_number, 'docDate', doc_date, 'contractNumber', contract_number,
                   'contractDate', contract_date, 'externalId', external_id, 'note', note, 'payload', payload, 'createdAt', created_at, 'updatedAt', updated_at)::text
              from invoice_einvoices where invoice_id = @id
            """, c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if (await q.ExecuteScalarAsync(ct) is string s) doc = JsonNode.Parse(s)!.AsObject();
        }
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var (payload, errors, warnings) = await Build(c, tx, id, doc?["docNumber"]?.GetValue<string>() ?? await NextNumber(c, tx, ct), today, null, null, ct);
        var res = new JsonObject { ["document"] = doc, ["check"] = Issues(errors, warnings), ["preview"] = payload };
        return Json(res.ToJsonString());
    }

    /// <summary>Faktura ko'rinish huquqi (ko'lam) — invoices.read + ScopeFilter.</summary>
    private static async Task<bool> Visible(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, HttpContext h, CancellationToken ct)
    {
        var grant = h.Access().Grant("invoices.read");
        await using var q = new NpgsqlCommand($"select 1 from invoices i where i.id = @id and i.deleted_at is null and {ScopeFilter.Where(grant, "i")}", c, tx);
        q.Parameters.AddWithValue("id", id);
        ScopeFilter.Bind(q, grant);
        return await q.ExecuteScalarAsync(ct) is not null;
    }

    /// <summary>
    /// Fakturani qulflaydi (ko'lam bilan) va holatini qaytaradi; ko'rinmasa null.
    /// Qulf tartibi hamma joyda: avval invoices, keyin invoice_einvoices (bekor qilish bilan poyga bo'lmasin).
    /// </summary>
    private static async Task<string?> LockInvoice(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, HttpContext h, CancellationToken ct)
    {
        var grant = h.Access().Grant("invoices.write");
        await using var q = new NpgsqlCommand($"select i.status from invoices i where i.id = @id and i.deleted_at is null and {ScopeFilter.Where(grant, "i")} for update", c, tx);
        q.Parameters.AddWithValue("id", id);
        ScopeFilter.Bind(q, grant);
        return await q.ExecuteScalarAsync(ct) as string;
    }

    private static IResult CancelledInvoice() =>
        Problem(409, "Bekor qilingan hisob-faktura uchun e-faktura yaratib/o'zgartirib bo'lmaydi", "invoice_cancelled");

    /// <summary>E-faktura yaratish (qoralama): tekshiruvdan o'tsa, tarkib nusxasi saqlanadi.</summary>
    public async Task<IResult> Create(Guid id, EInvoiceCreate r, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        var invStatus = await LockInvoice(c, tx, id, h, ct);
        if (invStatus is null) return Problem(404, "Faktura topilmadi");
        if (invStatus == "Cancelled") return CancelledInvoice();
        await using (var lk = new NpgsqlCommand("select status from invoice_einvoices where invoice_id = @id for update", c, tx))
        {
            lk.Parameters.AddWithValue("id", id);
            if (await lk.ExecuteScalarAsync(ct) is string st && st != "draft" && st != "cancelled")
                return Problem(409, "E-faktura allaqachon yuborilgan — avval bekor qiling", "einvoice_exists");
        }
        var number = string.IsNullOrWhiteSpace(r.DocNumber) ? await NextNumber(c, tx, ct) : r.DocNumber.Trim();
        var date = r.DocDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var (payload, errors, warnings) = await Build(c, tx, id, number, date, r.ContractNumber?.Trim(), r.ContractDate, ct);
        if (errors.Count > 0 || payload is null)
            return Results.Json(new { title = "E-faktura uchun ma'lumot yetarli emas", status = 422, code = "einvoice_incomplete", check = Issues(errors, warnings) }, statusCode: 422);
        try
        {
            await using var q = new NpgsqlCommand("""
                insert into invoice_einvoices(invoice_id, org_id, provider, status, doc_number, doc_date, contract_number, contract_date, payload, created_by)
                values (@id, @o, 'manual', 'draft', @n, @d, @cn, @cd, @p::jsonb, @u)
                on conflict (invoice_id) do update set status = 'draft', doc_number = excluded.doc_number, doc_date = excluded.doc_date,
                  contract_number = excluded.contract_number, contract_date = excluded.contract_date, payload = excluded.payload,
                  external_id = null, note = null, updated_at = now()
                """, c, tx);
            q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("n", number); q.Parameters.AddWithValue("d", date);
            q.Parameters.AddWithValue("cn", Db(r.ContractNumber)); q.Parameters.AddWithValue("cd", NpgsqlTypes.NpgsqlDbType.Date, (object?)r.ContractDate ?? DBNull.Value);
            q.Parameters.AddWithValue("p", payload.ToJsonString()); q.Parameters.AddWithValue("u", a.UserId);
            await q.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Problem(409, $"{number} raqamli e-faktura allaqachon bor", "duplicate_number");
        }
        await AuditLog.Append(c, tx, "einvoice.created", "invoice", id.ToString(), new { number }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { number, check = Issues(errors, warnings) }, statusCode: 201);
    }

    public async Task<IResult> SetStatus(Guid id, EInvoiceStatus r, HttpContext h, CancellationToken ct)
    {
        if ((r.ExternalId?.Length ?? 0) > 100 || (r.Note?.Length ?? 0) > 1000) return Problem(400, "Matn juda uzun");
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        var invStatus = await LockInvoice(c, tx, id, h, ct);
        if (invStatus is null) return Problem(404, "Faktura topilmadi");
        // Bekor qilingan faktura e-fakturasini faqat bekor qilish/rad etish mumkin
        if (invStatus == "Cancelled" && r.Status is "draft" or "sent" or "signed") return CancelledInvoice();
        string from;
        await using (var q = new NpgsqlCommand("select status from invoice_einvoices where invoice_id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if (await q.ExecuteScalarAsync(ct) is not string s) return Problem(404, "E-faktura yaratilmagan");
            from = s;
        }
        if (!Transitions.TryGetValue(from, out var next) || !next.Contains(r.Status))
            return Problem(409, $"Holatni {from} → {r.Status} o'zgartirib bo'lmaydi", "bad_transition");
        await using (var q = new NpgsqlCommand("""
            update invoice_einvoices set status = @s, external_id = coalesce(@e, external_id), note = coalesce(@n, note), updated_at = now() where invoice_id = @id
            """, c, tx))
        {
            q.Parameters.AddWithValue("s", r.Status); q.Parameters.AddWithValue("e", Db(r.ExternalId)); q.Parameters.AddWithValue("n", Db(r.Note)); q.Parameters.AddWithValue("id", id);
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "einvoice.status", "invoice", id.ToString(), new { from, to = r.Status, r.ExternalId }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Saqlangan tarkibni fayl sifatida (provayder kabinetiga qo'lda yuklash yoki buxgalterga).</summary>
    public async Task<IResult> Export(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        if (!await Visible(c, tx, id, h, ct)) return Problem(404, "Faktura topilmadi");
        await using var q = new NpgsqlCommand("select doc_number, payload::text from invoice_einvoices where invoice_id = @id", c, tx);
        q.Parameters.AddWithValue("id", id);
        await using var rd = await q.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return Problem(404, "E-faktura yaratilmagan");
        var name = new string(rd.GetString(0).Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        return Results.File(Encoding.UTF8.GetBytes(rd.GetString(1)), "application/json", $"e-faktura-{(name.Length > 0 ? name : "doc")}.json");
    }
}

public static class EInvoiceEndpoints
{
    public static IServiceCollection AddEInvoice(this IServiceCollection s) => s.AddSingleton<EInvoiceStore>();

    public static void MapEInvoice(this IEndpointRouteBuilder api)
    {
        api.MapGet("/org/requisites", (HttpContext h, EInvoiceStore s, CancellationToken ct) => s.GetRequisites(h, ct)).RequireMember();
        api.MapPut("/org/requisites", (RequisitesRequest r, HttpContext h, EInvoiceStore s, CancellationToken ct) => s.PutRequisites(r, h, ct)).RequirePermission("org.settings");
        api.MapGet("/einvoice/invoices/{id:guid}", (Guid id, HttpContext h, EInvoiceStore s, CancellationToken ct) => s.Get(id, h, ct)).RequirePermission("invoices.read").RequireFeature("einvoice");
        api.MapPost("/einvoice/invoices/{id:guid}", (Guid id, EInvoiceCreate r, HttpContext h, EInvoiceStore s, CancellationToken ct) => s.Create(id, r, h, ct)).RequirePermission("invoices.write").RequireFeature("einvoice");
        api.MapPatch("/einvoice/invoices/{id:guid}/status", (Guid id, EInvoiceStatus r, HttpContext h, EInvoiceStore s, CancellationToken ct) => s.SetStatus(id, r, h, ct)).RequirePermission("invoices.write").RequireFeature("einvoice");
        api.MapGet("/einvoice/invoices/{id:guid}/export", (Guid id, HttpContext h, EInvoiceStore s, CancellationToken ct) => s.Export(id, h, ct)).RequirePermission("invoices.read").RequireFeature("einvoice");
    }
}

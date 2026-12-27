using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>Resurs qatlamiga sig'maydigan biznes amallar.</summary>
public sealed class BusinessStore(NpgsqlDataSource ds, IAccessService acl, IConfiguration cfg, IPlanService plans)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    // ---------- bitimlar ----------
    public async Task<IResult> DealHistory(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("deals.read");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            select coalesce(jsonb_agg(to_jsonb(r) order by r."changedAt" desc), '[]'::jsonb)::text from (
              select s.from_stage as "fromStage", s.to_stage as "toStage", s.notes, s.changed_at as "changedAt", u.name as "changedByName", lr.name as "lostReason"
              from deal_stage_history s left join users u on u.id = s.changed_by left join loss_reasons lr on lr.id = s.lost_reason_id and lr.org_id = s.org_id
              where s.deal_id = @id and exists (select 1 from deals t where t.id = s.deal_id and t.deleted_at is null and {ScopeFilter.Where(grant, "t")})
            ) r
            """, c, tx);
        q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    // ---------- hisob-fakturalar ----------
    public async Task<IResult> CreateInvoice(InvoiceRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (!DateOnly.TryParseExact(req.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due)) return Problem(400, "dueDate YYYY-MM-DD bo'lishi kerak");
        if (req.Items is null || req.Items.Count is < 1 or > 200) return Problem(400, "Hisob-fakturada 1–200 qator bo'lishi kerak");
        if (req.Items.Any(i => i.Quantity <= 0 || i.Quantity > 1_000_000 || i.UnitPrice is < 0 or > 100_000_000_000_000m)) return Problem(400, "Miqdor yoki narx noto'g'ri");
        if (req.Items.Any(i => i.ProductId is null && string.IsNullOrWhiteSpace(i.Description))) return Problem(400, "Mahsulotsiz qatorda tavsif kerak");
        if (req.Items.Any(i => i.ProductId is null && i.UnitPrice is null)) return Problem(400, "Mahsulotsiz qatorda narx kerak");
        if (req.Items.Any(i => i.Description is { Length: > 500 })) return Problem(400, "Tavsif juda uzun");

        if (req.Currency is { } code && !(code.Length == 3 && code.All(char.IsAsciiLetterUpper))) return Problem(400, "Valyuta kodi 3 ta lotin bosh harfi bo'lishi kerak (ISO 4217)");

        if (req.VatMode is not (null or "none" or "included" or "added")) return Problem(400, "QQS rejimi: none, included yoki added");

        var id = Guid.NewGuid();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        try
        {
            if (!await ResourceEngine.CustomerReadable(c, tx, a, req.CustomerId, ct)) return Problem(400, "Mijoz topilmadi yoki sizga ko'rinmaydi", "bad_reference");
            await using (var ins = new NpgsqlCommand("insert into invoices(id,org_id,owner_user_id,team_id,customer_id,due_date,currency) values (@id,@o,@u,@t,@c,@d,@cur)", c, tx))
            {
                ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("o", a.OrgId); ins.Parameters.AddWithValue("u", a.UserId);
                ins.Parameters.AddWithValue("t", (object?)a.TeamId ?? DBNull.Value); ins.Parameters.AddWithValue("c", req.CustomerId); ins.Parameters.AddWithValue("d", due);
                ins.Parameters.AddWithValue("cur", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Currency ?? DBNull.Value); // bo'sh bo'lsa trigger asosiy valyutani qo'yadi
                await ins.ExecuteNonQueryAsync(ct);
            }
            foreach (var it in req.Items)
            {
                // Mahsulot ko'rsatilsa, narx va tavsif bazadan olinadi (aniq narx berilsa ruxsat). Mahsulot narxi boshqa valyutada
                // bo'lsa bugungi kurs bilan faktura valyutasiga o'giriladi (to'g'ridan-to'g'ri yoki asosiy valyuta orqali).
                const string day = "(now() at time zone @tz)::date";
                await using var line = new NpgsqlCommand($"""
                    insert into invoice_items(org_id, invoice_id, product_id, description, quantity, unit_price)
                    select @o, @i, p.id, coalesce(nullif(@desc,''), p.name), @q,
                           round(coalesce(@price, p.price * coalesce(fx_rate(p.currency, i.currency, {day}),
                                 fx_rate(p.currency, org_base_currency(), {day}) / fx_rate(i.currency, org_base_currency(), {day}))), currency_digits(i.currency))
                      from products p, invoices i where p.id=@p and p.org_id=@o and p.deleted_at is null and i.id=@i
                    """, c, tx);
                if (it.ProductId is null)
                    line.CommandText = "insert into invoice_items(org_id, invoice_id, product_id, description, quantity, unit_price) select @o,@i,null,@desc,@q,round(@price, currency_digits(currency)) from invoices where id=@i";
                else line.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent");
                line.Parameters.AddWithValue("o", a.OrgId); line.Parameters.AddWithValue("i", id);
                line.Parameters.AddWithValue("desc", (object?)it.Description?.Trim() ?? "");
                line.Parameters.AddWithValue("q", it.Quantity);
                line.Parameters.AddWithValue("price", NpgsqlTypes.NpgsqlDbType.Numeric, (object?)it.UnitPrice ?? DBNull.Value);
                if (it.ProductId is { } pid) line.Parameters.AddWithValue("p", pid);
                if (await line.ExecuteNonQueryAsync(ct) == 0) return Problem(400, "Mahsulot topilmadi", "bad_reference");
            }
            // Jami va QQS serverda: rejim so'rovda berilmasa korxona sozlamasidan, stavka doim sozlamadan. "included" — narx ichidan
            // ajratiladi, "added" — ustiga qo'shiladi. amount = to'lanadigan summa.
            await using (var total = new NpgsqlCommand("""
                with s as (select coalesce(sum(round(quantity * unit_price, currency_digits(i.currency))), 0) as lines, currency_digits(i.currency) as d
                             from invoices i left join invoice_items it on it.invoice_id = i.id where i.id = @i group by i.currency),
                     o as (select coalesce(@mode, settings->>'vat_mode', 'none') as mode, coalesce((settings->>'vat_rate')::numeric, 12) as rate
                             from organizations where id = @o),
                     v as (select lines, mode, case when mode = 'none' then 0 else rate end as rate,
                                  case mode when 'included' then round(lines * rate / (100 + rate), d)
                                            when 'added' then round(lines * rate / 100, d) else 0 end as vat
                             from s, o)
                update invoices set vat_mode = v.mode, vat_rate = v.rate, vat_amount = v.vat,
                       amount = v.lines + case when v.mode = 'added' then v.vat else 0 end
                  from v where invoices.id = @i
                """, c, tx))
            {
                total.Parameters.AddWithValue("i", id); total.Parameters.AddWithValue("o", a.OrgId);
                total.Parameters.AddWithValue("mode", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.VatMode ?? DBNull.Value);
                await total.ExecuteNonQueryAsync(ct);
            }
            await StockStore.OnInvoiceIssued(c, tx, id, ct); // siyosat nusxasi; "chiqarilganda" rejimida qoldiq kamayadi
            await using (var hook = new NpgsqlCommand("select webhook_emit('invoice.created', (select to_jsonb(i) - 'org_id' - 'row_version' - 'deleted_at' from invoices i where i.id = @i))", c, tx))
            { hook.Parameters.AddWithValue("i", id); await hook.ExecuteNonQueryAsync(ct); }
            await AuditLog.Append(c, tx, "invoice.created", "invoice", id.ToString(), new { items = req.Items.Count, customerId = req.CustomerId }, Ip(h), ct);
            await tx.CommitAsync(ct);
            return Json(JsonSerializer.Serialize(new { id }), 201);
        }
        catch (PostgresException e) when (StockStore.IsInsufficient(e))
        {
            return Problem(409, e.MessageText, "insufficient_stock");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.NotNullViolation && e.ColumnName == "unit_price")
        {
            return Problem(400, "Mahsulot valyutasi uchun kurs kiritilmagan (Sozlamalar → Korxona)", "missing_rate");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return Problem(400, "Mijoz topilmadi", "bad_reference"); // boshqa korxona mijozi ham shu yerga tushadi
        }
    }

    public async Task<IResult> InvoiceItems(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("invoices.read");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            select coalesce(jsonb_agg(to_jsonb(r)), '[]'::jsonb)::text from (
              select i.id, i.product_id as "productId", i.description, i.quantity, i.unit_price as "unitPrice", round(i.quantity*i.unit_price, currency_digits(v.currency)) as "lineTotal"
              from invoice_items i join invoices v on v.id=i.invoice_id where i.invoice_id=@id
                and exists (select 1 from invoices t where t.id=i.invoice_id and t.deleted_at is null and {ScopeFilter.Where(grant, "t")})
            ) r
            """, c, tx);
        q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> PayInvoice(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("invoices.write");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var scope = ScopeFilter.Where(grant, "t");
        await using var u = new NpgsqlCommand($"update invoices t set status='Paid', paid_at=now(), updated_at=now(), row_version=row_version+1 where t.id=@id and t.deleted_at is null and t.status='Unpaid' and {scope}", c, tx);
        u.Parameters.AddWithValue("id", id); ScopeFilter.Bind(u, grant);
        if (await u.ExecuteNonQueryAsync(ct) == 0)
        {
            return await InvoiceStatus(c, tx, id, grant, ct) switch
            {
                null => Problem(404, "Topilmadi"),
                "Cancelled" => Problem(409, "Bekor qilingan hisob-fakturani to'lab bo'lmaydi", "invoice_cancelled"),
                _ => Problem(409, "Hisob-faktura allaqachon to'langan", "invoice_paid"),
            };
        }
        try { await StockStore.OnInvoicePaid(c, tx, id, ct); } // "to'langanda" rejimida qoldiq shu yerda kamayadi
        catch (PostgresException e) when (StockStore.IsInsufficient(e)) { return Problem(409, e.MessageText, "insufficient_stock"); }
        await AuditLog.Append(c, tx, "invoice.paid", "invoice", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<string?> InvoiceStatus(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, AccessGrant grant, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand($"select t.status from invoices t where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(grant, "t")}", c, tx);
        q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
        return await q.ExecuteScalarAsync(ct) as string;
    }

    /// <summary>
    /// Bekor qilish: faqat to'lanmagan faktura. Qoldiq ko'chirilgan bo'lsa omborga qaytariladi.
    /// Soliq tizimiga yuborilgan/imzolangan e-faktura bo'lsa avval uni bekor qilish kerak.
    /// </summary>
    public async Task<IResult> CancelInvoice(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("invoices.write");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var scope = ScopeFilter.Where(grant, "t");
        await using (var lk = new NpgsqlCommand($"select t.status, t.stock_applied_at is not null from invoices t where t.id=@id and t.deleted_at is null and {scope} for update", c, tx))
        {
            lk.Parameters.AddWithValue("id", id); ScopeFilter.Bind(lk, grant);
            string status; bool stockApplied;
            await using (var r = await lk.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct)) return Problem(404, "Topilmadi");
                status = r.GetString(0); stockApplied = r.GetBoolean(1);
            }
            if (status == "Paid") return Problem(409, "To'langan hisob-fakturani bekor qilib bo'lmaydi", "invoice_paid");
            if (status == "Cancelled") return Problem(409, "Hisob-faktura allaqachon bekor qilingan", "invoice_cancelled");
            await using (var e = new NpgsqlCommand("select exists(select 1 from invoice_einvoices where invoice_id=@id and status in ('sent','signed'))", c, tx))
            {
                e.Parameters.AddWithValue("id", id);
                if ((bool)(await e.ExecuteScalarAsync(ct))!) return Problem(409, "Avval e-fakturani bekor qiling", "einvoice_active");
            }
            // Qoralama e-faktura faktura bilan birga bekor bo'ladi (faktura qatori yuqorida qulflangan: invoices → invoice_einvoices)
            await using (var d = new NpgsqlCommand("update invoice_einvoices set status='cancelled', updated_at=now() where invoice_id=@id and status='draft'", c, tx))
            {
                d.Parameters.AddWithValue("id", id);
                await d.ExecuteNonQueryAsync(ct);
            }
            if (stockApplied)
            {
                await using var m = new NpgsqlCommand("select invoice_stock_move(@id, 1, true); update invoices set stock_applied_at = null where id = @id", c, tx);
                m.Parameters.AddWithValue("id", id);
                await m.ExecuteNonQueryAsync(ct);
            }
        }
        await using (var u = new NpgsqlCommand("update invoices set status='Cancelled', updated_at=now(), row_version=row_version+1 where id=@id", c, tx))
        {
            u.Parameters.AddWithValue("id", id);
            await u.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "invoice.cancelled", "invoice", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- lidni aylantirish ----------
    /// <summary>Mijoz (va xohlansa bitim) yaratib, lidni "Converted" qiladi: hammasi bitta tranzaksiyada. Egasi va jamoasi liddan olinadi.</summary>
    public async Task<IResult> ConvertLead(Guid id, ConvertRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("leads.write");
        var title = req.DealTitle?.Trim();
        var withDeal = !string.IsNullOrEmpty(title);
        if (!a.Can("customers.write") || (withDeal && !a.Can("deals.write"))) return Problem(403, "Ruxsat yo'q", "forbidden");
        if (title?.Length > 200) return Problem(400, "Bitim nomi 200 belgidan oshmasin");
        if (req.Value is < 0 or > 100_000_000_000_000m) return Problem(400, "Summa noto'g'ri");
        if (req.Currency is { Length: > 0 } code && !(code.Length == 3 && code.All(char.IsAsciiLetterUpper))) return Problem(400, "Valyuta kodi noto'g'ri");

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        string status;
        await using (var q = new NpgsqlCommand($"select status from leads t where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(grant, "t")} for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
            if (await q.ExecuteScalarAsync(ct) is not string s) return Problem(404, "Topilmadi");
            status = s;
        }
        if (status == "Converted") return Problem(409, "Lid allaqachon aylantirilgan", "already_converted");
        if (await plans.CheckLimit(a.OrgId, "customers", ct: ct) is { } block) return block.ToResult();
        await using (var em = new NpgsqlCommand("select email is null from leads where id=@id", c, tx))
        {
            em.Parameters.AddWithValue("id", id);
            if (await em.ExecuteScalarAsync(ct) is true) return Problem(400, "Lidda email yo'q — mijozga aylantirishdan oldin email kiriting", "email_required");
        }

        var customerId = Guid.NewGuid();
        Guid? dealId = withDeal ? Guid.NewGuid() : null;
        try
        {
            await using (var q = new NpgsqlCommand("""
                insert into customers(id, org_id, owner_user_id, team_id, name, email, phone, company, status)
                select @c, org_id, owner_user_id, team_id, name, email, phone, company, 'Active' from leads where id=@id
                """, c, tx))
            { q.Parameters.AddWithValue("c", customerId); q.Parameters.AddWithValue("id", id); await q.ExecuteNonQueryAsync(ct); }

            if (dealId is { } d)
            {
                await using (var seed = new NpgsqlCommand("select seed_sales_defaults(@o)", c, tx))
                { seed.Parameters.AddWithValue("o", a.OrgId); await seed.ExecuteNonQueryAsync(ct); }
                await using var q = new NpgsqlCommand("""
                    insert into deals(id, org_id, owner_user_id, team_id, title, value, currency, customer_id)
                    select @d, org_id, owner_user_id, team_id, @t, @v, @cur, @c from leads where id=@id
                    """, c, tx);
                q.Parameters.AddWithValue("d", d); q.Parameters.AddWithValue("t", title!); q.Parameters.AddWithValue("v", req.Value ?? 0m);
                q.Parameters.AddWithValue("cur", NpgsqlTypes.NpgsqlDbType.Text, string.IsNullOrEmpty(req.Currency) ? DBNull.Value : req.Currency); // null: asosiy valyuta (trigger)
                q.Parameters.AddWithValue("c", customerId); q.Parameters.AddWithValue("id", id);
                await q.ExecuteNonQueryAsync(ct);
            }
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Problem(409, "Bu email bilan mijoz allaqachon mavjud", "duplicate");
        }
        await using (var u = new NpgsqlCommand("update leads set status='Converted', converted_customer_id=@cust, converted_deal_id=@deal, row_version=row_version+1, updated_at=now() where id=@id", c, tx))
        {
            u.Parameters.AddWithValue("id", id); u.Parameters.AddWithValue("cust", customerId);
            u.Parameters.AddWithValue("deal", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)dealId ?? DBNull.Value);
            await u.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "lead.converted", "lead", id.ToString(), new { customerId, dealId }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Json(JsonSerializer.Serialize(new { customerId, dealId }), 201);
    }

    // ---------- tasdiqlash ----------
    public async Task<IResult> Decide(Guid id, DecisionRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("approvals.decide");
        if (req.Status is not ("Approved" or "Rejected")) return Problem(400, "Status Approved yoki Rejected bo'lishi kerak");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var scope = ScopeFilter.Where(grant, "t");
        Guid? requester; string? status;
        await using (var q = new NpgsqlCommand($"select owner_user_id, status from approvals t where t.id=@id and t.deleted_at is null and {scope} for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return Problem(404, "Topilmadi");
            requester = r.IsDBNull(0) ? null : r.GetGuid(0); status = r.GetString(1);
        }
        if (requester == a.UserId) return Problem(403, "O'z so'rovingizni o'zingiz tasdiqlay olmaysiz", "self_approval");
        if (status != "Pending") return Problem(409, "Qaror allaqachon qabul qilingan");
        await using (var u = new NpgsqlCommand("update approvals set status=@s, decided_by=@u, decided_at=now(), updated_at=now(), row_version=row_version+1 where id=@id", c, tx))
        { u.Parameters.AddWithValue("s", req.Status); u.Parameters.AddWithValue("u", a.UserId); u.Parameters.AddWithValue("id", id); await u.ExecuteNonQueryAsync(ct); }
        await AuditLog.Append(c, tx, "approval.decided", "approval", id.ToString(), new { status = req.Status }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- barcha korxonalardagi vazifalar ----------
    /// <summary>
    /// Har a'zolik bo'yicha ALOHIDA tranzaksiya, o'sha korxonaning ruxsati va sozlamasi bilan; natija faqat ko'rsatishda birlashtiriladi.
    /// Ma'lumot ko'chirilmaydi, korxonalar chegarasi buzilmaydi.
    /// </summary>
    public async Task<IResult> MyTasks(ClaimsPrincipal u, CancellationToken ct)
    {
        if (!Guid.TryParse(u.FindFirstValue("sub"), out var uid)) return Problem(401, "Autentifikatsiya kerak");
        // a'zoliklar ro'yxati (foydalanuvchi kontekstida)
        var orgs = new List<(Guid Id, string Name, bool Enabled)>();
        var (c0, t0) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(null, uid), ct);
        await using (c0) await using (t0)
        {
            await using var q = new NpgsqlCommand("select m.org_id, o.name, coalesce((o.settings->>'cross_org_tasks_enabled')::boolean, true) from memberships m join organizations o on o.id=m.org_id where m.user_id=@u and m.status='active' and o.deleted_at is null order by o.name", c0, t0);
            q.Parameters.AddWithValue("u", uid);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) orgs.Add((r.GetGuid(0), r.GetString(1), r.GetBoolean(2)));
        }
        var parts = new List<string>();
        foreach (var (orgId, orgName, enabled) in orgs.Where(o => o.Enabled))
        {
            var a = await acl.Get(orgId, uid, ct);
            // Korxona MFA talab qilsa-yu, foydalanuvchida MFA bo'lmasa — o'sha korxona vazifalari ko'rsatilmaydi (markaziy siyosat)
            if (a is null || a.MfaBlocked || !a.Can("tasks.read")) continue;
            var (c, tx) = await Open(a, ct);
            await using var _ = c; await using var __ = tx;
            await using var q = new NpgsqlCommand("""
                select coalesce(jsonb_agg(to_jsonb(r) order by r."dueDate" nulls last), '[]'::jsonb)::text from (
                  select t.id, t.title, t.status, t.priority, t.due_date as "dueDate", @org::text as "orgId", @orgName as "orgName"
                  from tasks t where t.deleted_at is null and t.assignee_user_id = @me and t.status <> 'DONE'
                  order by t.due_date nulls last limit 200) r
                """, c, tx);
            q.Parameters.AddWithValue("me", uid); q.Parameters.AddWithValue("org", orgId.ToString()); q.Parameters.AddWithValue("orgName", orgName);
            var arr = (string)(await q.ExecuteScalarAsync(ct))!;
            foreach (var el in JsonDocument.Parse(arr).RootElement.EnumerateArray()) parts.Add(el.GetRawText());
        }
        return Json("{\"items\":[" + string.Join(",", parts) + "]}");
    }

    // ---------- moliyaviy statistika ----------
    public async Task<IResult> FinanceStats(HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var g = a.Grant("invoices.read");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var scope = ScopeFilter.Where(g, "t");
        await using var q = new NpgsqlCommand($"""
            select jsonb_build_object(
              'totalRevenue', coalesce(sum({Fx.Base("amount", "currency", "paid_at")}) filter (where status='Paid'),0),
              'outstandingReceivables', coalesce(sum({Fx.Base("amount", "currency", "paid_at")}) filter (where status='Unpaid'),0),
              'paidCount', count(*) filter (where status='Paid'),
              'unpaidCount', count(*) filter (where status='Unpaid'),
              'overdueCount', count(*) filter (where status='Unpaid' and due_date < current_date),
              'cancelledCount', count(*) filter (where status='Cancelled'),
              'totalInvoicesCount', count(*) filter (where status<>'Cancelled'),
              'paidRatio', case when count(*) filter (where status<>'Cancelled') = 0 then 0 else round(100.0 * count(*) filter (where status='Paid') / count(*) filter (where status<>'Cancelled'), 1) end,
              'cashFlow', coalesce((select jsonb_agg(jsonb_build_object('month', to_char(m, 'YYYY-MM'), 'income',
                  coalesce((select sum({Fx.Base("i.amount", "i.currency", "i.paid_at")}) from invoices i where i.deleted_at is null and i.status='Paid' and date_trunc('month', i.paid_at) = m and {ScopeFilter.Where(g, "i")}), 0),
                  -- kutilayotgan tushum: to'lanmagan fakturalar to'lov muddati oyida; muddati o'tganlari joriy oyda (pul o'tmishda kelmaydi)
                  'pending', coalesce((select sum({Fx.Base("i.amount", "i.currency", "i.paid_at")}) from invoices i where i.deleted_at is null and i.status='Unpaid'
                      and greatest(date_trunc('month', coalesce(i.due_date::timestamptz, i.created_at)), date_trunc('month', now())) = m and {ScopeFilter.Where(g, "i")}), 0)) order by m)
                  from generate_series(date_trunc('month', now()) - interval '5 months', date_trunc('month', now()) + interval '2 months', interval '1 month') m), '[]'::jsonb)
            )::text from invoices t where t.deleted_at is null and {scope}
            """, c, tx);
        ScopeFilter.Bind(q, g);
        var tz = cfg["Reports:TimeZone"] ?? "Asia/Tashkent";
        q.Parameters.AddWithValue("tz", tz);
        var stats = JsonDocument.Parse((string)(await q.ExecuteScalarAsync(ct))!).RootElement;
        decimal valuation = 0;
        if (a.Can("products.read"))
        {
            await using var p = new NpgsqlCommand($"select coalesce(sum({Fx.Base("cost * stock", "currency")}),0) from products where deleted_at is null and kind = 'goods'", c, tx);
            p.Parameters.AddWithValue("tz", tz);
            valuation = (decimal)(await p.ExecuteScalarAsync(ct))!;
        }
        var d = new Dictionary<string, object?>();
        foreach (var pr in stats.EnumerateObject()) d[pr.Name] = pr.Value.Clone();
        d["inventoryValuation"] = valuation;
        return Results.Ok(d);
    }

    // ---------- analitika ----------
    public async Task<IResult> Dashboard(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        var result = new Dictionary<string, object?>();

        async Task<string> Q(string sql, AccessGrant g)
        {
            await using var q = new NpgsqlCommand(sql, c, tx); ScopeFilter.Bind(q, g);
            q.Parameters.AddWithValue("tz", cfg["Reports:TimeZone"] ?? "Asia/Tashkent"); // "bugun" va "bu oy" chegarasi
            return (string)(await q.ExecuteScalarAsync(ct))!;
        }
        object? Raw(string s) => JsonDocument.Parse(s).RootElement.Clone();

        if (a.Can("customers.read"))
        {
            var g = a.Grant("customers.read");
            result["customers"] = Raw(await Q($"select jsonb_build_object('count', count(*), 'totalValue', coalesce(sum({Fx.Base("value", "currency")}),0))::text from customers t where t.deleted_at is null and {ScopeFilter.Where(g, "t")}", g));
        }
        if (a.Can("leads.read"))
        {
            var g = a.Grant("leads.read");
            result["leads"] = Raw(await Q($"select coalesce(jsonb_object_agg(status, n), '{{}}'::jsonb)::text from (select status, count(*) n from leads t where t.deleted_at is null and {ScopeFilter.Where(g, "t")} group by status) x", g));
        }
        if (a.Can("deals.read"))
        {
            var g = a.Grant("deals.read");
            result["deals"] = Raw(await Q($"select jsonb_build_object('open', count(*) filter (where outcome='open'), 'openValue', coalesce(sum({Fx.Base("value", "currency", "closed_at")}) filter (where outcome='open'),0), 'wonValue', coalesce(sum({Fx.Base("value", "currency", "closed_at")}) filter (where outcome='won'),0), 'lostCount', count(*) filter (where outcome='lost'))::text from deals t where t.deleted_at is null and {ScopeFilter.Where(g, "t")}", g));
        }
        if (a.Can("tasks.read"))
        {
            var g = a.Grant("tasks.read");
            result["tasks"] = Raw(await Q($"select coalesce(jsonb_object_agg(status, n), '{{}}'::jsonb)::text from (select status, count(*) n from tasks t where t.deleted_at is null and ({ScopeFilter.Where(g, "t", "t.assignee_user_id = @sc_user")}) group by status) x", g));
        }
        if (a.Can("invoices.read"))
        {
            var g = a.Grant("invoices.read");
            result["invoices"] = Raw(await Q($"select jsonb_build_object('paid', coalesce(sum({Fx.Base("amount", "currency", "paid_at")}) filter (where status='Paid'),0), 'unpaid', coalesce(sum({Fx.Base("amount", "currency", "paid_at")}) filter (where status='Unpaid'),0), 'overdue', count(*) filter (where status='Unpaid' and due_date < current_date))::text from invoices t where t.deleted_at is null and {ScopeFilter.Where(g, "t")}", g));
        }
        // Panel kartalari: faqat haqiqiy yozuvlardan. Ruxsat bo'lmagan bo'lim javobga kiritilmaydi.
        const string today = "(now() at time zone @tz)::date";
        const string thisMonth = "date_trunc('month', now() at time zone @tz)";
        string LastMonths(int n, string value) =>
            $"(select jsonb_agg({value} order by m.start) from (select {thisMonth} - make_interval(months => g) as start from generate_series(0, {n - 1}) g) m)";

        if (a.Can("customers.read"))
        {
            var g = a.Grant("customers.read"); var scope = ScopeFilter.Where(g, "t");
            var trend = LastMonths(6, $"(select count(*) from customers t where t.deleted_at is null and {scope} and date_trunc('month', t.created_at at time zone @tz) = m.start)");
            result["customerTrend"] = Raw(await Q($"select {trend}::text", g));
            result["topCustomers"] = Raw(await Q($"select coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'value', value) order by value desc, name), '[]'::jsonb)::text from (select t.id, t.name, {Fx.Base("t.value", "t.currency")} as value from customers t where t.deleted_at is null and t.value > 0 and {scope} order by value desc nulls last, t.name limit 5) x", g));
        }
        if (a.Can("leads.read"))
        {
            var g = a.Grant("leads.read");
            result["leadsLast7Days"] = Raw(await Q($"select count(*)::text from leads t where t.deleted_at is null and t.created_at >= now() - interval '7 days' and {ScopeFilter.Where(g, "t")}", g));
        }
        if (a.Can("tasks.read"))
        {
            var g = a.Grant("tasks.read");
            result["tasksToday"] = Raw(await Q($"select jsonb_build_object('total', count(*), 'done', count(*) filter (where t.status = 'DONE'))::text from tasks t where t.deleted_at is null and (t.due_date at time zone @tz)::date = {today} and ({ScopeFilter.Where(g, "t", "t.assignee_user_id = @sc_user")})", g));
        }
        if (a.Can("invoices.read"))
        {
            var g = a.Grant("invoices.read");
            var paidBase = Fx.Base("t.amount", "t.currency", "t.paid_at");
            var paid = $"from invoices t where t.deleted_at is null and t.status = 'Paid' and {ScopeFilter.Where(g, "t")}";
            var at = "(t.paid_at at time zone @tz)";
            var trend = LastMonths(7, $"(select coalesce(sum({paidBase}), 0) {paid} and date_trunc('month', {at}) = m.start)");
            // O'sish bir xil davrlar bilan: oyning 1-kunidan bugungacha va o'tgan oyning 1-kunidan shu sanagacha
            result["revenue"] = Raw(await Q($"""
                select jsonb_build_object(
                  'thisMonth', (select coalesce(sum({paidBase}), 0) {paid} and {at} >= {thisMonth}),
                  'previousSamePeriod', (select coalesce(sum({paidBase}), 0) {paid} and {at} >= {thisMonth} - interval '1 month'
                                           and {at} < least((now() at time zone @tz) - interval '1 month', {thisMonth})),
                  'months', {trend})::text
                """, g));
        }
        if (a.Can("deals.read"))
        {
            var g = a.Grant("deals.read");
            result["topSellers"] = Raw(await Q($"""
                select coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'wonValue', v, 'wonCount', n) order by v desc, name), '[]'::jsonb)::text
                  from (select u.id, u.name, coalesce(sum({Fx.Base("t.value", "t.currency", "t.closed_at")}), 0) v, count(*) n from deals t join users u on u.id = t.owner_user_id
                         where t.deleted_at is null and t.outcome = 'won' and {ScopeFilter.Where(g, "t")}
                         group by u.id, u.name order by v desc, u.name limit 5) x
                """, g));
        }
        return Results.Ok(result);
    }
}

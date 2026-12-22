using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record LeadSourceRequest(string? Code, string? Name, string? Kind, bool? IsActive);
public sealed record SpendRequest(string Source, string Month, decimal Amount, string? Note);
public sealed record WebFormRequest(string? Name, string[]? Fields, string? Source, string? SuccessMessage, string? RedirectUrl, string[]? AllowedOrigins, bool? IsActive);

/// <summary>Lid manbalari: kanallar, reklama xarajati, sayt formalari va manbalar hisoboti (lid narxi).</summary>
public sealed partial class LeadSourceStore(NpgsqlDataSource ds, IConfiguration cfg, IPlanService plans)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    public static readonly string[] Kinds = ["website", "web_form", "telegram", "instagram", "facebook", "whatsapp", "phone", "referral", "event", "ads", "other"];
    public static readonly string[] FormFields = ["name", "email", "phone", "company", "message"];
    [GeneratedRegex("^[a-z0-9_]{2,40}$")] private static partial Regex CodeRx();

    private static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in ToLatin(name.ToLowerInvariant()))
            sb.Append(ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : '_');
        var s = Regex.Replace(sb.ToString(), "_+", "_").Trim('_');
        if (s.Length > 30) s = s[..30];
        return s.Length >= 2 ? s : "src_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
    }

    private static readonly Dictionary<char, string> Cyr = new()
    {
        ['а'] = "a",
        ['б'] = "b",
        ['в'] = "v",
        ['г'] = "g",
        ['д'] = "d",
        ['е'] = "e",
        ['ё'] = "yo",
        ['ж'] = "j",
        ['з'] = "z",
        ['и'] = "i",
        ['й'] = "y",
        ['к'] = "k",
        ['л'] = "l",
        ['м'] = "m",
        ['н'] = "n",
        ['о'] = "o",
        ['п'] = "p",
        ['р'] = "r",
        ['с'] = "s",
        ['т'] = "t",
        ['у'] = "u",
        ['ф'] = "f",
        ['х'] = "x",
        ['ц'] = "ts",
        ['ч'] = "ch",
        ['ш'] = "sh",
        ['щ'] = "sh",
        ['ы'] = "i",
        ['э'] = "e",
        ['ю'] = "yu",
        ['я'] = "ya",
        ['ў'] = "o",
        ['қ'] = "q",
        ['ғ'] = "g",
        ['ҳ'] = "h",
    };
    private static string ToLatin(string s) => string.Concat(s.Select(ch => Cyr.TryGetValue(ch, out var l) ? l : ch.ToString()));

    // ---------- manbalar ----------
    public async Task<IResult> Sources(HttpContext h, CancellationToken ct)
    {
        var (c, tx) = await Open(h.Access(), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'code', code, 'name', name, 'kind', kind, 'isActive', is_active, 'isSystem', is_system)
                                      order by is_active desc, name), '[]'::jsonb)::text from lead_sources
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> CreateSource(LeadSourceRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var name = req.Name?.Trim();
        if (name is not { Length: >= 1 and <= 100 }) return Problem(400, "Nomi 1–100 belgi bo'lishi kerak");
        var code = string.IsNullOrWhiteSpace(req.Code) ? Slug(name) : req.Code.Trim();
        if (!CodeRx().IsMatch(code)) return Problem(400, "Kod: 2–40 ta kichik lotin harfi, raqam yoki _");
        var kind = req.Kind ?? "other";
        if (!Kinds.Contains(kind)) return Problem(400, "Noma'lum kanal turi");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("insert into lead_sources(org_id, code, name, kind) values (@o,@c,@n,@k) on conflict (org_id, code) do nothing returning id", c, tx);
        q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("c", code); q.Parameters.AddWithValue("n", name); q.Parameters.AddWithValue("k", kind);
        if (await q.ExecuteScalarAsync(ct) is not Guid id) return Problem(409, "Bunday kodli manba mavjud", "duplicate");
        await AuditLog.Append(c, tx, "lead_source.created", "lead_source", id.ToString(), new { code, name, kind }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id, code }, statusCode: 201);
    }

    public async Task<IResult> UpdateSource(Guid id, LeadSourceRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var name = req.Name?.Trim();
        if (name is { Length: 0 or > 100 }) return Problem(400, "Nomi 1–100 belgi bo'lishi kerak");
        if (req.Kind is { } k && !Kinds.Contains(k)) return Problem(400, "Noma'lum kanal turi");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("update lead_sources set name=coalesce(@n,name), kind=coalesce(@k,kind), is_active=coalesce(@a,is_active) where id=@id", c, tx);
        q.Parameters.AddWithValue("id", id);
        q.Parameters.AddWithValue("n", NpgsqlTypes.NpgsqlDbType.Text, (object?)name ?? DBNull.Value);
        q.Parameters.AddWithValue("k", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Kind ?? DBNull.Value);
        q.Parameters.AddWithValue("a", NpgsqlTypes.NpgsqlDbType.Boolean, (object?)req.IsActive ?? DBNull.Value);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Topilmadi");
        await AuditLog.Append(c, tx, "lead_source.updated", "lead_source", id.ToString(), new { name, req.Kind, req.IsActive }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- reklama xarajati ----------
    public async Task<IResult> Spend(int? year, HttpContext h, CancellationToken ct)
    {
        var y = year ?? DateTime.UtcNow.Year;
        if (y is < 2000 or > 2100) return Problem(400, "Yil noto'g'ri");
        var (c, tx) = await Open(h.Access(), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('source', source, 'month', to_char(month, 'YYYY-MM'), 'amount', amount, 'note', note) order by month, source), '[]'::jsonb)::text
              from ad_spend where month >= make_date(@y, 1, 1) and month < make_date(@y + 1, 1, 1)
            """, c, tx);
        q.Parameters.AddWithValue("y", y);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> PutSpend(SpendRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (string.IsNullOrWhiteSpace(req.Source) || req.Source.Length > 100) return Problem(400, "Manba ko'rsatilishi kerak");
        if (!DateOnly.TryParseExact(req.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)) return Problem(400, "Oy YYYY-MM ko'rinishida bo'lsin");
        if (req.Amount is < 0 or > 100_000_000_000_000m) return Problem(400, "Summa noto'g'ri");
        if (req.Note is { Length: > 500 }) return Problem(400, "Izoh juda uzun");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = req.Amount == 0
            ? new NpgsqlCommand("delete from ad_spend where source=@s and month=@m", c, tx)
            : new NpgsqlCommand("""
                insert into ad_spend(org_id, source, month, amount, note, created_by) values (@o,@s,@m,@a,@n,@u)
                on conflict (org_id, source, month) do update set amount=excluded.amount, note=excluded.note, updated_at=now()
                """, c, tx);
        q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("s", req.Source.Trim()); q.Parameters.AddWithValue("m", month);
        q.Parameters.AddWithValue("a", req.Amount); q.Parameters.AddWithValue("u", a.UserId);
        q.Parameters.AddWithValue("n", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Note ?? DBNull.Value);
        await q.ExecuteNonQueryAsync(ct);
        await AuditLog.Append(c, tx, "ad_spend.set", "ad_spend", $"{req.Source}:{req.Month}", new { req.Amount }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- hisobot ----------
    public async Task<IResult> Report(string? from, string? to, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var lg = a.Grant("leads.read");
        var today = LocalDate.Today(cfg["Reports:TimeZone"]);
        var f = from is null ? new DateOnly(today.Year, today.Month, 1) : DateOnly.TryParseExact(from, "yyyy-MM-dd", out var x) ? x : (DateOnly?)null;
        var t = to is null ? today : DateOnly.TryParseExact(to, "yyyy-MM-dd", out var y) ? y : (DateOnly?)null;
        if (f is null || t is null || t < f || t.Value.DayNumber - f.Value.DayNumber > 732) return Problem(400, "Sana oralig'i noto'g'ri (YYYY-MM-DD, 2 yilgacha)");
        var deals = a.Can("deals.read");
        var dealScope = deals ? ScopeFilter.Where(a.Grant("deals.read"), "d") : "false";
        var tz = cfg["Reports:TimeZone"] ?? "Asia/Tashkent";
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            with l as (
              select coalesce(nullif(t.source, ''), '') as src, t.status, t.converted_customer_id, t.utm_campaign
                from leads t
               where t.deleted_at is null and {ScopeFilter.Where(lg, "t")}
                 and t.created_at >= (@f::date)::timestamp at time zone @tz and t.created_at < (@t::date + 1)::timestamp at time zone @tz),
            agg as (select src, count(*) as leads, count(*) filter (where status = 'Converted') as converted from l group by src),
            won as (select l.src, count(distinct d.id) as won_deals, sum({Fx.Base("d.value", "d.currency", "d.closed_at")}) as won_value
                      from l join deals d on d.customer_id = l.converted_customer_id and d.deleted_at is null and d.outcome = 'won' and {dealScope}
                     group by l.src),
            sp as (select source as src, sum(amount) as spend from ad_spend
                    where month >= date_trunc('month', @f::date) and month <= date_trunc('month', @t::date) group by source),
            rows as (
              select coalesce(agg.src, sp.src) as src, coalesce(agg.leads, 0) as leads, coalesce(agg.converted, 0) as converted,
                     coalesce(won.won_deals, 0) as won_deals, coalesce(won.won_value, 0) as won_value, sp.spend
                from agg full join sp on sp.src = agg.src left join won on won.src = coalesce(agg.src, sp.src))
            select jsonb_build_object(
              'from', @f::date, 'to', @t::date,
              'rows', coalesce((select jsonb_agg(jsonb_build_object(
                  'source', r.src, 'name', coalesce(ls.name, nullif(r.src, '')), 'kind', ls.kind,
                  'leads', r.leads, 'converted', r.converted,
                  'conversionRate', case when r.leads > 0 then round(100.0 * r.converted / r.leads, 1) end,
                  'wonDeals', r.won_deals, 'wonValue', r.won_value, 'spend', r.spend,
                  'costPerLead', case when r.leads > 0 and r.spend is not null then round(r.spend / r.leads, 2) end,
                  'costPerConversion', case when r.converted > 0 and r.spend is not null then round(r.spend / r.converted, 2) end,
                  'roi', case when r.spend > 0 then round(100.0 * (r.won_value - r.spend) / r.spend, 1) end)
                order by r.leads desc, r.src)
                from rows r left join lead_sources ls on ls.code = r.src or (ls.code <> r.src and lower(ls.name) = lower(r.src) and not exists (select 1 from lead_sources z where z.code = r.src))), '[]'::jsonb),
              'campaigns', coalesce((select jsonb_agg(jsonb_build_object('source', src, 'campaign', utm_campaign, 'leads', n, 'converted', conv) order by n desc)
                from (select src, utm_campaign, count(*) as n, count(*) filter (where status = 'Converted') as conv from l where utm_campaign is not null group by 1, 2 order by 3 desc limit 50) cc), '[]'::jsonb),
              'totals', (select jsonb_build_object('leads', coalesce(sum(leads), 0), 'converted', coalesce(sum(converted), 0), 'spend', sum(spend), 'wonValue', coalesce(sum(won_value), 0)) from rows),
              'dealsVisible', @deals
            )::text
            """, c, tx);
        q.Parameters.AddWithValue("f", f.Value); q.Parameters.AddWithValue("t", t.Value); q.Parameters.AddWithValue("tz", tz);
        q.Parameters.AddWithValue("deals", deals);
        ScopeFilter.Bind(q, lg);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    // ---------- sayt formalari ----------
    public async Task<IResult> Forms(HttpContext h, CancellationToken ct)
    {
        var (c, tx) = await Open(h.Access(), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'publicKey', public_key, 'source', source, 'fields', fields,
                     'successMessage', success_message, 'redirectUrl', redirect_url, 'allowedOrigins', allowed_origins, 'isActive', is_active,
                     'submissions', submissions, 'lastSubmissionAt', last_submission_at, 'createdAt', created_at) order by created_at desc), '[]'::jsonb)::text
              from web_forms
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    private static string? ValidateForm(WebFormRequest req, bool create)
    {
        if ((create || req.Name is not null) && req.Name?.Trim() is not { Length: >= 1 and <= 100 }) return "Forma nomi 1–100 belgi bo'lishi kerak";
        if (req.Fields is { } fs && (fs.Length == 0 || fs.Any(x => !FormFields.Contains(x)) || !(fs.Contains("email") || fs.Contains("phone")))) return "Maydonlar: name, email, phone, company, message (email yoki telefon shart)";
        if (req.Source is { } s && !CodeRx().IsMatch(s)) return "Manba kodi noto'g'ri";
        if (req.SuccessMessage is { Length: > 500 }) return "Xabar juda uzun";
        if (req.RedirectUrl is { Length: > 0 } r && (!r.StartsWith("https://", StringComparison.Ordinal) || r.Length > 500 || !Uri.TryCreate(r, UriKind.Absolute, out _))) return "Qaytish manzili https:// bilan boshlansin";
        if (req.AllowedOrigins is { } o && (o.Length > 20 || o.Any(x => !Uri.TryCreate(x, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || u.PathAndQuery != "/"))) return "Ruxsat etilgan saytlar: https://domen.uz ko'rinishida (yo'lsiz), 20 tagacha";
        return null;
    }

    public async Task<IResult> CreateForm(WebFormRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (await plans.RequireFeature(a.OrgId, "lead_sources", ct) is { } block) return block.ToResult();
        if (ValidateForm(req, true) is { } err) return Problem(400, err);
        var key = TokenBase64(24);
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            insert into web_forms(org_id, name, public_key, source, fields, success_message, redirect_url, allowed_origins, created_by)
            values (@o,@n,@k,@s,@f,@m,@r,@ao,@u) returning id
            """, c, tx);
        q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("n", req.Name!.Trim()); q.Parameters.AddWithValue("k", key);
        q.Parameters.AddWithValue("s", req.Source ?? "web_form"); q.Parameters.AddWithValue("f", req.Fields ?? ["name", "email", "phone", "message"]);
        q.Parameters.AddWithValue("m", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.SuccessMessage ?? DBNull.Value);
        q.Parameters.AddWithValue("r", NpgsqlTypes.NpgsqlDbType.Text, string.IsNullOrEmpty(req.RedirectUrl) ? DBNull.Value : req.RedirectUrl);
        q.Parameters.AddWithValue("ao", (req.AllowedOrigins ?? []).Select(x => x.TrimEnd('/')).ToArray()); q.Parameters.AddWithValue("u", a.UserId);
        var id = (Guid)(await q.ExecuteScalarAsync(ct))!;
        await AuditLog.Append(c, tx, "web_form.created", "web_form", id.ToString(), new { req.Name }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id, publicKey = key }, statusCode: 201);
    }

    public async Task<IResult> UpdateForm(Guid id, WebFormRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (ValidateForm(req, false) is { } err) return Problem(400, err);
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            update web_forms set name=coalesce(@n,name), fields=coalesce(@f,fields), source=coalesce(@s,source),
                   success_message=coalesce(@m,success_message), redirect_url=case when @r::text is null then redirect_url else nullif(@r,'') end,
                   allowed_origins=coalesce(@ao,allowed_origins), is_active=coalesce(@a,is_active)
             where id=@id
            """, c, tx);
        q.Parameters.AddWithValue("id", id);
        q.Parameters.AddWithValue("n", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Name?.Trim() ?? DBNull.Value);
        q.Parameters.AddWithValue("f", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Fields ?? DBNull.Value);
        q.Parameters.AddWithValue("s", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Source ?? DBNull.Value);
        q.Parameters.AddWithValue("m", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.SuccessMessage ?? DBNull.Value);
        q.Parameters.AddWithValue("r", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.RedirectUrl ?? DBNull.Value);
        q.Parameters.AddWithValue("ao", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, (object?)req.AllowedOrigins?.Select(x => x.TrimEnd('/')).ToArray() ?? DBNull.Value);
        q.Parameters.AddWithValue("a", NpgsqlTypes.NpgsqlDbType.Boolean, (object?)req.IsActive ?? DBNull.Value);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Topilmadi");
        await AuditLog.Append(c, tx, "web_form.updated", "web_form", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public async Task<IResult> DeleteForm(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("delete from web_forms where id=@id", c, tx);
        q.Parameters.AddWithValue("id", id);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Topilmadi");
        await AuditLog.Append(c, tx, "web_form.deleted", "web_form", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public static string TokenBase64(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Tashqaridan keladigan lidlar (sayt formasi, Telegram) uchun umumiy yozish: korxona egasi nomidan, korxona konteksti ichida.</summary>
public sealed class InboundLeads(NpgsqlDataSource ds)
{
    public sealed record Inbound(string Name, string? Email, string? Phone, string? Company, string Source, string? Message, string MessageTitle,
        Dictionary<string, string?>? Utm = null, string? Referrer = null, string? LandingPage = null, string? ExternalRef = null);

    /// <returns>Lid id va yangi yaratilganmi.</returns>
    public async Task<(Guid Id, bool Created)> Upsert(Guid org, Guid owner, Inbound x, CancellationToken ct, string? ip = null, string action = "lead.inbound")
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, owner), ct);
        await using var _ = c; await using var __ = tx;
        Guid? existing = null;
        // Takroriy yuborish: tashqi identifikator bo'yicha, yoki 10 daqiqa ichida shu email/telefon bilan
        await using (var f = new NpgsqlCommand("""
            select id from leads where deleted_at is null and (
                (@ext::text is not null and external_ref = @ext)
             or (@ext::text is null and source = @src and created_at > now() - interval '10 minutes'
                 and ((@e::citext is not null and email = @e::citext) or (@p::text is not null and phone = @p))))
            order by created_at desc limit 1
            """, c, tx))
        {
            f.Parameters.AddWithValue("ext", NpgsqlTypes.NpgsqlDbType.Text, (object?)x.ExternalRef ?? DBNull.Value);
            f.Parameters.AddWithValue("src", x.Source);
            f.Parameters.AddWithValue("e", NpgsqlTypes.NpgsqlDbType.Text, (object?)x.Email ?? DBNull.Value);
            f.Parameters.AddWithValue("p", NpgsqlTypes.NpgsqlDbType.Text, (object?)x.Phone ?? DBNull.Value);
            existing = await f.ExecuteScalarAsync(ct) as Guid?;
        }
        Guid id;
        if (existing is { } e)
        {
            id = e;
            await using var u = new NpgsqlCommand("""
                update leads set phone = coalesce(phone, @p), email = coalesce(email, @e::citext), updated_at = now(), row_version = row_version + 1
                 where id = @id and ((phone is null and @p::text is not null) or (email is null and @e::text is not null))
                """, c, tx);
            u.Parameters.AddWithValue("id", id);
            u.Parameters.AddWithValue("p", NpgsqlTypes.NpgsqlDbType.Text, (object?)x.Phone ?? DBNull.Value);
            u.Parameters.AddWithValue("e", NpgsqlTypes.NpgsqlDbType.Text, (object?)x.Email ?? DBNull.Value);
            await u.ExecuteNonQueryAsync(ct);
        }
        else
        {
            await using var ins = new NpgsqlCommand("""
                insert into leads(org_id, owner_user_id, name, email, phone, company, source, status, utm_source, utm_medium, utm_campaign, utm_term, utm_content, referrer, landing_page, external_ref, public_intake)
                values (@o, @u, @n, @e::citext, @p, @c, @s, 'New', @us, @um, @uc, @ut, @uco, @r, @lp, @ext, true) returning id
                """, c, tx);
            ins.Parameters.AddWithValue("o", org); ins.Parameters.AddWithValue("u", owner); ins.Parameters.AddWithValue("n", x.Name); ins.Parameters.AddWithValue("s", x.Source);
            void P(string n, string? v) => ins.Parameters.AddWithValue(n, NpgsqlTypes.NpgsqlDbType.Text, (object?)v ?? DBNull.Value);
            P("e", x.Email); P("p", x.Phone); P("c", x.Company); P("r", x.Referrer); P("lp", x.LandingPage); P("ext", x.ExternalRef);
            P("us", x.Utm?.GetValueOrDefault("utm_source")); P("um", x.Utm?.GetValueOrDefault("utm_medium")); P("uc", x.Utm?.GetValueOrDefault("utm_campaign"));
            P("ut", x.Utm?.GetValueOrDefault("utm_term")); P("uco", x.Utm?.GetValueOrDefault("utm_content"));
            id = (Guid)(await ins.ExecuteScalarAsync(ct))!;
            await AuditLog.Append(c, tx, action, "lead", id.ToString(), new { source = x.Source }, ip, ct);
        }
        if (!string.IsNullOrWhiteSpace(x.Message))
        {
            await using var act = new NpgsqlCommand("insert into activities(org_id, entity, entity_id, kind, title, body) values (@o, 'leads', @id, 'note', @t, @b)", c, tx);
            act.Parameters.AddWithValue("o", org); act.Parameters.AddWithValue("id", id); act.Parameters.AddWithValue("t", x.MessageTitle);
            act.Parameters.AddWithValue("b", x.Message.Length > 5000 ? x.Message[..5000] : x.Message);
            await act.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (id, existing is null);
    }
}

/// <summary>Ommaviy (autentifikatsiyasiz) kirish nuqtalari: sayt formasi va Telegram webhook.</summary>
public static partial class PublicLeadEndpoints
{
    public const string PublicPrefix = "/api/v1/public";
    [GeneratedRegex(@"^[+0-9 ()\-]{5,30}$")] private static partial Regex PhoneRx();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRx();

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);

    private static string? Clean(string? s, int max) { var t = s?.Trim(); return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t; }

    public static void MapPublicLeads(this IEndpointRouteBuilder api)
    {
        api.MapMethods("/public/forms/{key}", ["OPTIONS"], (string key, HttpContext h) => { Cors(h, null); h.Response.Headers["Access-Control-Max-Age"] = "86400"; return Results.NoContent(); })
            .AllowAnonymous().ExcludeFromDescription();
        api.MapPost("/public/forms/{key}", SubmitForm).AllowAnonymous().RequireRateLimiting("public").DisableAntiforgery();
        // Telegram hamma botlar uchun bir xil IP'lardan yuboradi: umumiy IP chegarasi bir korxona botini boshqasiga bog'lab qo'yardi.
        // Shuning uchun webhooklar o'z chegarasida — har bir hook alohida (PublicWebhooks:RateLimitPerMinute).
        api.MapPost("/public/telegram/{hook}", TelegramBot.Webhook).AllowAnonymous().RequireRateLimiting("public-webhook").ExcludeFromDescription();
    }

    private static void Cors(HttpContext h, string[]? allowed)
    {
        var origin = h.Request.Headers.Origin.ToString();
        if (origin.Length == 0) return;
        if (allowed is { Length: > 0 } && !allowed.Contains(origin, StringComparer.OrdinalIgnoreCase)) return;
        h.Response.Headers["Access-Control-Allow-Origin"] = origin;
        h.Response.Headers["Vary"] = "Origin";
        h.Response.Headers["Access-Control-Allow-Methods"] = "POST, OPTIONS";
        h.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type";
    }

    private static async Task<IResult> SubmitForm(string key, HttpContext h, NpgsqlDataSource ds, InboundLeads inbound, IPlanService plans, ICaptchaVerifier captcha, CancellationToken ct)
    {
        if (key.Length is < 20 or > 64) return Problem(404, "Forma topilmadi");
        Dictionary<string, string?> v = new(StringComparer.OrdinalIgnoreCase);
        var isForm = h.Request.HasFormContentType;
        try
        {
            if (isForm) foreach (var (k, val) in await h.Request.ReadFormAsync(ct)) v[k] = val.ToString();
            else
            {
                using var doc = await JsonDocument.ParseAsync(h.Request.Body, cancellationToken: ct);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return Problem(400, "JSON obyekt kutilgan");
                foreach (var p in doc.RootElement.EnumerateObject()) v[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
            }
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or BadHttpRequestException) { return Problem(400, "So'rov o'qilmadi"); }
        if (v.Count > 30) return Problem(400, "Maydonlar juda ko'p");

        Guid formId, org, owner; string source; string[] fields; string? success, redirect; string[] origins; bool active;
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select form_id, org_id, owner_user_id, source, fields, success_message, redirect_url, allowed_origins, is_active from web_form_lookup(@k)", c))
        {
            q.Parameters.AddWithValue("k", key);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct) || r.IsDBNull(2)) return Problem(404, "Forma topilmadi");
            formId = r.GetGuid(0); org = r.GetGuid(1); owner = r.GetGuid(2); source = r.GetString(3); fields = r.GetFieldValue<string[]>(4);
            success = r.IsDBNull(5) ? null : r.GetString(5); redirect = r.IsDBNull(6) ? null : r.GetString(6); origins = r.GetFieldValue<string[]>(7); active = r.GetBoolean(8);
        }
        Cors(h, origins);
        var origin = h.Request.Headers.Origin.ToString();
        if (origin.Length > 0 && origins.Length > 0 && !origins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return Problem(403, "Bu saytdan yuborishga ruxsat yo'q");
        if (!active) return Problem(404, "Forma o'chirilgan");
        if (await plans.RequireFeature(org, "lead_sources", ct) is { } block) return block.ToResult();

        var message = success ?? "Rahmat! Tez orada siz bilan bog'lanamiz.";
        IResult Done() => isForm
            ? redirect is not null ? Results.Redirect(redirect) : Results.Content($"<!doctype html><meta charset=utf-8><title>OK</title><p>{System.Net.WebUtility.HtmlEncode(message)}</p>", "text/html; charset=utf-8")
            : Results.Ok(new { ok = true, message });
        // Spam tuzog'i: ko'rinmas "website" maydoni to'ldirilgan bo'lsa — jim qabul qilamiz, lid yaratilmaydi
        if (!string.IsNullOrEmpty(v.GetValueOrDefault("website"))) return Done();
        // Ixtiyoriy CAPTCHA (Captcha:WebForms=true va Turnstile kalitlari berilganda): vidjet "cf-turnstile-response" maydonini qo'shadi
        if (!await captcha.Verify("web_form", v.GetValueOrDefault("cf-turnstile-response") ?? v.GetValueOrDefault("captchaToken"), h.Connection.RemoteIpAddress?.ToString(), ct))
            return Problem(400, "CAPTCHA tekshiruvidan o'ting", "captcha_required");

        var email = Clean(v.GetValueOrDefault("email"), 254);
        var phone = Clean(v.GetValueOrDefault("phone"), 30);
        if (email is not null && !EmailRx().IsMatch(email)) return Problem(400, "Email noto'g'ri");
        if (phone is not null && !PhoneRx().IsMatch(phone)) return Problem(400, "Telefon raqami noto'g'ri");
        if (email is null && phone is null) return Problem(400, "Email yoki telefon kiriting");
        if (!fields.Contains("email")) email = null;
        if (!fields.Contains("phone")) phone = null;
        if (email is null && phone is null) return Problem(400, "Email yoki telefon kiriting");
        var name = Clean(v.GetValueOrDefault("name"), 200) ?? email ?? phone!;
        var utm = new[] { "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content" }.ToDictionary(k => k, k => Clean(v.GetValueOrDefault(k), 200));
        var x = new InboundLeads.Inbound(name, email, phone, fields.Contains("company") ? Clean(v.GetValueOrDefault("company"), 200) : null, source,
            fields.Contains("message") ? Clean(v.GetValueOrDefault("message"), 5000) : null, "Sayt formasi xabari", utm,
            Clean(v.GetValueOrDefault("referrer"), 1000), Clean(v.GetValueOrDefault("page"), 1000));
        await inbound.Upsert(org, owner, x, ct, h.Connection.RemoteIpAddress?.ToString(), "lead.web_form");
        var (cc, ctx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, owner), ct);
        await using (cc) await using (ctx)
        {
            await using var u = new NpgsqlCommand("update web_forms set submissions = submissions + 1, last_submission_at = now() where id = @id", cc, ctx);
            u.Parameters.AddWithValue("id", formId);
            await u.ExecuteNonQueryAsync(ct);
            await ctx.CommitAsync(ct);
        }
        return Done();
    }

    public static void MapLeadSources(this IEndpointRouteBuilder api)
    {
        api.MapPublicLeads();
        api.MapTelephony();
        api.MapImport();
        api.MapGet("/lead-sources", (HttpContext h, LeadSourceStore s, CancellationToken ct) => s.Sources(h, ct)).RequirePermission("leads.read");
        api.MapPost("/lead-sources", (LeadSourceRequest r, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.CreateSource(r, h, ct)).RequirePermission("leads.write");
        api.MapPatch("/lead-sources/{id:guid}", (Guid id, LeadSourceRequest r, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.UpdateSource(id, r, h, ct)).RequirePermission("leads.write");
        api.MapGet("/lead-sources/report", (string? from, string? to, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.Report(from, to, h, ct))
            .RequirePermission("leads.read").RequireFeature("lead_sources");
        api.MapGet("/lead-sources/spend", (int? year, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.Spend(year, h, ct)).RequirePermission("analytics.read");
        api.MapPut("/lead-sources/spend", (SpendRequest r, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.PutSpend(r, h, ct))
            .RequirePermission("integrations.manage").RequireFeature("lead_sources");
        api.MapGet("/web-forms", (HttpContext h, LeadSourceStore s, CancellationToken ct) => s.Forms(h, ct)).RequirePermission("integrations.manage");
        api.MapPost("/web-forms", (WebFormRequest r, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.CreateForm(r, h, ct)).RequirePermission("integrations.manage");
        api.MapPatch("/web-forms/{id:guid}", (Guid id, WebFormRequest r, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.UpdateForm(id, r, h, ct)).RequirePermission("integrations.manage");
        api.MapDelete("/web-forms/{id:guid}", (Guid id, HttpContext h, LeadSourceStore s, CancellationToken ct) => s.DeleteForm(id, h, ct)).RequirePermission("integrations.manage");
        api.MapPost("/integrations/telegram_bot/connect", (HttpContext h, TelegramBot b, CancellationToken ct) => b.Connect(h, ct)).RequirePermission("integrations.manage");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{20,64}$")] private static partial Regex HookShape();

    public static IServiceCollection AddLeadSources(this IServiceCollection s)
    {
        s.AddSingleton<LeadSourceStore>();
        s.AddSingleton<InboundLeads>();
        s.AddSingleton<TelegramBot>();
        s.AddSingleton<IIntegrationTester>(sp => sp.GetRequiredService<TelegramBot>());
        s.AddOptions<RateLimiterOptions>().Configure<IConfiguration>((o, cfg) =>
        {
            var perMinute = cfg.GetValue("PublicForms:RateLimitPerMinute", 30);
            o.AddPolicy("public", http => RateLimitPartition.GetFixedWindowLimiter(
                "pub:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            var hookPerMinute = cfg.GetValue("PublicWebhooks:RateLimitPerMinute", 300);
            // Yaroqli ko'rinishdagi hook — o'z bo'lagida; yaroqsizi (tasodifiy/uzun) — IP bo'yicha umumiy bo'lakda
            o.AddPolicy("public-webhook", http => RateLimitPartition.GetFixedWindowLimiter(
                http.Request.RouteValues.TryGetValue("hook", out var hk) && hk is string hs && HookShape().IsMatch(hs)
                    ? "hook:" + hs : "hook-ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = hookPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        return s;
    }
}

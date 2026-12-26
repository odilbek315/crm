using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record SubscriptionSet(string Plan, string Status, DateTimeOffset? TrialEndsAt, DateTimeOffset? PaidUntil, string? Note);
public sealed record SettingUpdate(JsonElement Value);
public sealed record PlanUpdate(string? Name, JsonElement? Limits, string[]? Features, decimal? PriceMonthlyUzs, bool? IsPublic);

/// <summary>
/// Platforma administratori: barcha korxonalar, tariflar, tizim holati. Kirish — Platform:AdminEmails dagi email
/// + yoqilgan 2FA (aks holda 403). Korxona ma'lumotlarining ichiga kirmaydi — faqat hisoblagichlar va obuna.
/// </summary>
public sealed class PlatformStore(NpgsqlDataSource ds, IConfiguration cfg, IPlanService plans)
{
    private static readonly DateTime Started = DateTime.UtcNow;
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();

    private HashSet<string> Admins => (cfg["Platform:AdminEmails"] ?? "")
        .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(e => e.ToLowerInvariant()).ToHashSet();

    /// <summary>(admin?, 2FA yoqilganmi?) — joriy foydalanuvchi uchun.</summary>
    public async Task<(bool Admin, bool Mfa, Guid User)> Check(HttpContext h, CancellationToken ct)
    {
        if (!Guid.TryParse(h.User.FindFirstValue("sub"), out var uid)) return (false, false, Guid.Empty);
        var admins = Admins;
        if (admins.Count == 0) return (false, false, uid);
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select email, mfa from platform_user_flags(@u)", c);
        q.Parameters.AddWithValue("u", uid);
        await using var r = await q.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (false, false, uid);
        return (admins.Contains(r.GetString(0).ToLowerInvariant()), r.GetBoolean(1), uid);
    }

    public async Task<IResult> Me(HttpContext h, CancellationToken ct)
    {
        var (admin, mfa, _) = await Check(h, ct);
        return Results.Ok(new { admin, mfaRequired = admin && !mfa });
    }

    private static async Task<string> Json(NpgsqlCommand q, CancellationToken ct) => (string)(await q.ExecuteScalarAsync(ct))!;
    private static IResult Content(string json) => Results.Content(json, "application/json; charset=utf-8");

    public async Task<IResult> Orgs(string? q, int? limit, int? offset, CancellationToken ct)
    {
        if (q is { Length: > 100 }) return Problem(400, "Qidiruv juda uzun");
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            select jsonb_build_object('total', coalesce(max(total), 0), 'items', coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'createdAt', created_at,
                     'plan', plan_code, 'status', status, 'trialEndsAt', trial_ends_at, 'paidUntil', paid_until, 'members', members, 'customers', customers,
                     'leads', leads, 'deals', deals, 'lastActivity', last_activity) order by created_at desc), '[]'::jsonb))::text
              from platform_orgs(@q, @l, @o)
            """, c);
        cmd.Parameters.AddWithValue("q", NpgsqlTypes.NpgsqlDbType.Text, string.IsNullOrWhiteSpace(q) ? DBNull.Value : q.Trim());
        cmd.Parameters.AddWithValue("l", Math.Clamp(limit ?? 50, 1, 200)); cmd.Parameters.AddWithValue("o", Math.Max(0, offset ?? 0));
        return Content(await Json(cmd, ct));
    }

    public async Task<IResult> Members(Guid org, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('userId', user_id, 'name', name, 'email', email, 'isOwner', is_owner, 'status', status, 'mfa', mfa, 'joinedAt', joined_at)), '[]'::jsonb)::text
              from platform_org_members(@o)
            """, c);
        cmd.Parameters.AddWithValue("o", org);
        return Content(await Json(cmd, ct));
    }

    public async Task<IResult> SetSubscription(Guid org, SubscriptionSet r, HttpContext h, Guid admin, CancellationToken ct)
    {
        if (r.Status is not ("trial" or "active" or "canceled")) return Problem(400, "Holat: trial, active yoki canceled");
        if (r.Status == "trial" && r.TrialEndsAt is null) return Problem(400, "Sinov uchun tugash sanasi kerak");
        if ((r.Note?.Length ?? 0) > 500) return Problem(400, "Izoh juda uzun");
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("select platform_set_subscription(@a, @o, @p, @s, @t, @pu, @n, @ip)", c);
        cmd.Parameters.AddWithValue("a", admin); cmd.Parameters.AddWithValue("o", org); cmd.Parameters.AddWithValue("p", r.Plan); cmd.Parameters.AddWithValue("s", r.Status);
        cmd.Parameters.AddWithValue("t", NpgsqlTypes.NpgsqlDbType.TimestampTz, (object?)r.TrialEndsAt?.UtcDateTime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("pu", NpgsqlTypes.NpgsqlDbType.TimestampTz, (object?)r.PaidUntil?.UtcDateTime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("n", NpgsqlTypes.NpgsqlDbType.Text, (object?)r.Note ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ip", NpgsqlTypes.NpgsqlDbType.Text, (object?)Ip(h) ?? DBNull.Value);
        try { await cmd.ExecuteNonQueryAsync(ct); }
        catch (PostgresException e) when (e.SqlState is "22023" or PostgresErrorCodes.ForeignKeyViolation) { return Problem(400, "Tarif yoki korxona topilmadi"); }
        plans.Invalidate(org);
        return Results.NoContent();
    }

    public async Task<IResult> Plans(CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('code', code, 'name', name, 'rank', rank, 'limits', limits, 'features', to_jsonb(features),
                     'priceMonthlyUzs', price, 'isPublic', is_public, 'orgs', orgs)), '[]'::jsonb)::text from platform_plans()
            """, c);
        return Content(await Json(cmd, ct));
    }

    public async Task<IResult> UpdatePlan(string code, PlanUpdate r, HttpContext h, Guid admin, CancellationToken ct)
    {
        if (r.Name is { } n && n.Trim().Length is < 1 or > 50) return Problem(400, "Nomi 1–50 belgi");
        if (r.PriceMonthlyUzs is < 0 or > 1_000_000_000) return Problem(400, "Narx noto'g'ri");
        if (r.Features is { } fs && fs.Any(f => !PlanService.FeatureNames.ContainsKey(f))) return Problem(400, "Noma'lum imkoniyat");
        if (r.Limits is { } l && (l.ValueKind != JsonValueKind.Object || l.EnumerateObject().Any(p => !PlanService.LimitNames.ContainsKey(p.Name)
            || !(p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var v) && v >= 0))))
            return Problem(400, "Limitlar: {\"users\": 3, ...} — faqat ma'lum limitlar, manfiy emas (yo'q = cheksiz)");
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("select platform_update_plan(@a, @c, @n, @l::jsonb, @f, @p, @pub, @ip)", c);
        cmd.Parameters.AddWithValue("a", admin); cmd.Parameters.AddWithValue("c", code);
        cmd.Parameters.AddWithValue("n", NpgsqlTypes.NpgsqlDbType.Text, (object?)r.Name?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("l", NpgsqlTypes.NpgsqlDbType.Text, (object?)r.Limits?.GetRawText() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("f", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, (object?)r.Features?.Distinct().ToArray() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("p", NpgsqlTypes.NpgsqlDbType.Numeric, (object?)r.PriceMonthlyUzs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("pub", NpgsqlTypes.NpgsqlDbType.Boolean, (object?)r.IsPublic ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ip", NpgsqlTypes.NpgsqlDbType.Text, (object?)Ip(h) ?? DBNull.Value);
        try { await cmd.ExecuteNonQueryAsync(ct); }
        catch (PostgresException e) when (e.SqlState == "22023") { return Problem(404, "Tarif topilmadi"); }
        plans.InvalidateAll();
        return Results.NoContent();
    }

    /// <summary>Platforma sozlamalari: faqat ma'lum kalitlar, har biri o'z chegarasi bilan.</summary>
    internal static readonly Dictionary<string, (int Min, int Max)> SettingRanges = new()
    {
        ["orgs.max_per_user"] = (1, 50), // bir foydalanuvchi egalik qila oladigan korxonalar soni
    };

    public async Task<IResult> Settings(CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("select coalesce(jsonb_agg(jsonb_build_object('key', key, 'value', value, 'updatedAt', updated_at) order by key), '[]')::text from platform_settings_list()", c);
        return Content(await Json(cmd, ct));
    }

    public async Task<IResult> SetSetting(string key, SettingUpdate r, HttpContext h, Guid admin, CancellationToken ct)
    {
        if (!SettingRanges.TryGetValue(key, out var range)) return Problem(404, "Sozlama topilmadi");
        if (r.Value.ValueKind != JsonValueKind.Number || !r.Value.TryGetInt32(out var v) || v < range.Min || v > range.Max)
            return Problem(400, $"Qiymat {range.Min}–{range.Max} oralig'idagi butun son bo'lishi kerak");
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("select platform_set_setting(@a, @k, @v::jsonb, @ip)", c);
        cmd.Parameters.AddWithValue("a", admin); cmd.Parameters.AddWithValue("k", key);
        cmd.Parameters.AddWithValue("v", v.ToString(System.Globalization.CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("ip", NpgsqlTypes.NpgsqlDbType.Text, (object?)Ip(h) ?? DBNull.Value);
        try { await cmd.ExecuteNonQueryAsync(ct); }
        catch (PostgresException e) when (e.SqlState == "22023") { return Problem(404, "Sozlama topilmadi"); }
        return Results.NoContent();
    }

    public async Task<IResult> Health(BillingPayments pay, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("select platform_health()::text", c);
        var db = System.Text.Json.Nodes.JsonNode.Parse(await Json(cmd, ct)); // javob yozilguncha yashashi kerak (JsonDocument emas)
        var p = Process.GetCurrentProcess();
        return Results.Ok(new
        {
            db,
            process = new
            {
                startedAt = Started,
                uptimeSeconds = (long)(DateTime.UtcNow - Started).TotalSeconds,
                memoryMb = p.WorkingSet64 / 1024 / 1024,
                gcHeapMb = GC.GetTotalMemory(false) / 1024 / 1024,
                threads = p.Threads.Count,
                version = typeof(PlatformStore).Assembly.GetName().Version?.ToString(),
            },
            providers = new { payme = pay.PaymeEnabled, click = pay.ClickEnabled, paymeIpGuard = pay.IpGuard("Payme"), clickIpGuard = pay.IpGuard("Click") },
        });
    }

    /// <summary>O'chirish kutilayotgan (va yaqinda tozalangan) korxonalar.</summary>
    public async Task<IResult> OrgDeletions(CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'status', status, 'requestedAt', requested_at, 'purgeAfter', purge_after,
                     'requestedBy', requested_by_email, 'purgedAt', purged_at)), '[]'::jsonb)::text from platform_org_deletions(200)
            """, c);
        return Content(await Json(cmd, ct));
    }

    public async Task<IResult> Audit(CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'admin', admin_email, 'action', action, 'orgId', org_id, 'orgName', org_name, 'data', data, 'ip', ip, 'at', created_at)
                     order by id desc), '[]'::jsonb)::text from platform_audit_list(200)
            """, c);
        return Content(await Json(cmd, ct));
    }
}

public static class PlatformEndpoints
{
    public static IServiceCollection AddPlatform(this IServiceCollection s) => s.AddSingleton<PlatformStore>();

    public static void MapPlatform(this IEndpointRouteBuilder api)
    {
        api.MapGet("/platform/me", (HttpContext h, PlatformStore s, CancellationToken ct) => s.Me(h, ct)).RequireAuthorization();
        var g = api.MapGroup("/platform").RequireAuthorization();
        // Har bir so'rovda: admin ro'yxatida va 2FA yoqilgan bo'lishi shart
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var h = ctx.HttpContext;
            var (admin, mfa, uid) = await h.RequestServices.GetRequiredService<PlatformStore>().Check(h, h.RequestAborted);
            if (!admin) return Results.Json(new { title = "Ruxsat yo'q", status = 403 }, statusCode: 403);
            if (!mfa) return Results.Json(new { title = "Platforma admini uchun ikki bosqichli kirish (2FA) majburiy", status = 403, code = "mfa_required" }, statusCode: 403);
            h.Items["platform_admin"] = uid;
            return await next(ctx);
        });
        static Guid Admin(HttpContext h) => (Guid)h.Items["platform_admin"]!;
        g.MapGet("/orgs", (string? q, int? limit, int? offset, PlatformStore s, CancellationToken ct) => s.Orgs(q, limit, offset, ct));
        g.MapGet("/orgs/{id:guid}/members", (Guid id, PlatformStore s, CancellationToken ct) => s.Members(id, ct));
        g.MapPut("/orgs/{id:guid}/subscription", (Guid id, SubscriptionSet r, HttpContext h, PlatformStore s, CancellationToken ct) => s.SetSubscription(id, r, h, Admin(h), ct));
        g.MapGet("/plans", (PlatformStore s, CancellationToken ct) => s.Plans(ct));
        g.MapPatch("/plans/{code}", (string code, PlanUpdate r, HttpContext h, PlatformStore s, CancellationToken ct) => s.UpdatePlan(code, r, h, Admin(h), ct));
        g.MapGet("/health", (PlatformStore s, BillingPayments p, CancellationToken ct) => s.Health(p, ct));
        g.MapGet("/audit", (PlatformStore s, CancellationToken ct) => s.Audit(ct));
        g.MapGet("/org-deletions", (PlatformStore s, CancellationToken ct) => s.OrgDeletions(ct));
        g.MapGet("/settings", (PlatformStore s, CancellationToken ct) => s.Settings(ct));
        g.MapPut("/settings/{key}", (string key, SettingUpdate r, HttpContext h, PlatformStore s, CancellationToken ct) => s.SetSetting(key, r, h, Admin(h), ct));
    }
}

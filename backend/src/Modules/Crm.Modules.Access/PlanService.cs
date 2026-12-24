using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Crm.Modules.Access;

public sealed record PlanInfo(string Code, string Name, int Rank, Dictionary<string, long> Limits, string[] Features, decimal? PriceMonthlyUzs);

/// <summary>Tariflar: bazadagi plans/org_subscriptions dan o'qiladi, qisqa muddat keshlanadi.</summary>
public sealed class PlanService(NpgsqlDataSource ds) : IPlanService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<Guid, (OrgPlan Plan, DateTime Expires)> _cache = new();
    private (PlanInfo[] Plans, DateTime Expires) _catalog = ([], DateTime.MinValue);

    public static readonly Dictionary<string, string> FeatureNames = new()
    {
        ["ai"] = "AI yordamchi",
        ["custom_roles"] = "O'z rollaringiz",
        ["import"] = "Excel/CSV import",
        ["automation"] = "Avtomatlashtirish",
        ["lead_sources"] = "Lid manbalari (Telegram, sayt formasi)",
        ["telephony"] = "IP telefoniya",
        ["sms"] = "SMS xabarnomalar",
        ["ai_own_key"] = "O'z AI kalitingiz",
        ["api"] = "REST API va webhooklar",
        ["social"] = "Ijtimoiy tarmoqlar (Instagram, Facebook, WhatsApp)",
        ["einvoice"] = "Elektron faktura (Didox, Faktura.uz)",
        ["erp"] = "ERP integratsiyasi",
        ["external_stock"] = "Tashqi ombor tizimi",
        ["marketplace"] = "Marketplace",
    };
    public static readonly Dictionary<string, string> LimitNames = new() { ["users"] = "foydalanuvchilar", ["customers"] = "mijozlar", ["pipelines"] = "varonkalar", ["storage_mb"] = "fayl joyi (MB)" };
    public static readonly Dictionary<string, int> TierRank = new() { ["free"] = 0, ["standard"] = 1, ["business"] = 2 };

    public async Task<PlanInfo[]> Catalog(CancellationToken ct = default)
    {
        if (_catalog.Expires > DateTime.UtcNow) return _catalog.Plans;
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select code, name, rank, limits::text, features, price_monthly_uzs from plans where is_public order by sort, rank", c);
        await using var r = await q.ExecuteReaderAsync(ct);
        var list = new List<PlanInfo>();
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetString(0), r.GetString(1), r.GetInt32(2), Limits(r.GetString(3)), r.GetFieldValue<string[]>(4), r.IsDBNull(5) ? null : r.GetDecimal(5)));
        _catalog = ([.. list], DateTime.UtcNow.AddMinutes(5));
        return _catalog.Plans;
    }

    private static Dictionary<string, long> Limits(string json)
    {
        var d = new Dictionary<string, long>();
        using var doc = JsonDocument.Parse(json);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var v)) d[p.Name] = v;
        return d;
    }

    public async Task<OrgPlan> Get(Guid orgId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(orgId, out var e) && e.Expires > DateTime.UtcNow) return e.Plan;
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select org_plan(@o)::text", c);
        q.Parameters.AddWithValue("o", orgId);
        using var doc = JsonDocument.Parse((string)(await q.ExecuteScalarAsync(ct))!);
        var j = doc.RootElement;
        var plan = new OrgPlan(j.GetProperty("code").GetString()!, j.GetProperty("name").GetString()!, j.GetProperty("rank").GetInt32(),
            j.GetProperty("status").GetString()!, j.GetProperty("subscribedPlan").GetString()!,
            j.GetProperty("trialEndsAt").ValueKind == JsonValueKind.Null ? null : j.GetProperty("trialEndsAt").GetDateTimeOffset().UtcDateTime,
            Limits(j.GetProperty("limits").GetRawText()), j.GetProperty("features").EnumerateArray().Select(x => x.GetString()!).ToHashSet(),
            j.TryGetProperty("paidUntil", out var pu) && pu.ValueKind != JsonValueKind.Null ? pu.GetDateTimeOffset().UtcDateTime : null);
        _cache[orgId] = (plan, DateTime.UtcNow.Add(Ttl));
        return plan;
    }

    public async Task<Dictionary<string, long>> Usage(Guid orgId, CancellationToken ct = default)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var q = new NpgsqlCommand("select org_usage(@o)::text", c);
        q.Parameters.AddWithValue("o", orgId);
        return Limits((string)(await q.ExecuteScalarAsync(ct))!);
    }

    private async Task<string?> LowestPlanWith(Func<PlanInfo, bool> ok, CancellationToken ct) =>
        (await Catalog(ct)).OrderBy(p => p.Rank).FirstOrDefault(ok)?.Name;

    public async Task<PlanBlock?> RequireFeature(Guid orgId, string feature, CancellationToken ct = default)
    {
        var plan = await Get(orgId, ct);
        if (plan.Has(feature)) return null;
        var required = await LowestPlanWith(p => p.Features.Contains(feature), ct);
        var name = FeatureNames.GetValueOrDefault(feature, feature);
        return new("plan_required", required is null ? $"\"{name}\" imkoniyati tarifingizda yo'q" : $"\"{name}\" imkoniyati \"{required}\" tarifidan boshlab mavjud", feature, null, required);
    }

    public async Task<PlanBlock?> RequireTier(Guid orgId, string tier, CancellationToken ct = default)
    {
        var plan = await Get(orgId, ct);
        var need = TierRank.GetValueOrDefault(tier, 0);
        if (plan.Rank >= need) return null;
        var required = await LowestPlanWith(p => p.Rank >= need, ct);
        return new("plan_required", $"Bu integratsiya \"{required}\" tarifidan boshlab mavjud", null, null, required);
    }

    public async Task<PlanBlock?> CheckLimit(Guid orgId, string limit, int adding = 1, string? usageKey = null, CancellationToken ct = default)
    {
        var plan = await Get(orgId, ct);
        if (plan.Limit(limit) is not { } max) return null;
        var used = (await Usage(orgId, ct)).GetValueOrDefault(usageKey ?? limit);
        if (used + adding <= max) return null;
        var bigger = await LowestPlanWith(p => p.Rank > plan.Rank && (!p.Limits.TryGetValue(limit, out var m) || m >= used + adding), ct);
        return new("plan_limit", $"\"{plan.Name}\" tarifida {LimitNames.GetValueOrDefault(limit, limit)} soni {max} tadan oshmaydi", null, limit, bigger);
    }

    public void Invalidate(Guid orgId) => _cache.TryRemove(orgId, out _);
    public void InvalidateAll() { _cache.Clear(); _catalog = ([], DateTime.MinValue); }
}

public static class PlanExtensions
{
    public static IResult ToResult(this PlanBlock b) =>
        Results.Json(new { title = b.Title, status = 402, code = b.Code, feature = b.Feature, limit = b.Limit, requiredPlan = b.RequiredPlan }, statusCode: 402);

    /// <summary>Endpoint tarif imkoniyatini talab qiladi (RequirePermission/RequireMember dan keyin qo'yiladi).</summary>
    public static RouteHandlerBuilder RequireFeature(this RouteHandlerBuilder b, string feature) =>
        b.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue("org"), out var org))
                return Results.Json(new { title = "Korxona tanlanmagan", status = 403 }, statusCode: 403);
            var block = await http.RequestServices.GetRequiredService<IPlanService>().RequireFeature(org, feature, http.RequestAborted);
            return block is null ? await next(ctx) : block.ToResult();
        });

    public static RouteGroupBuilder RequireFeature(this RouteGroupBuilder g, string feature) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue("org"), out var org))
                return Results.Json(new { title = "Korxona tanlanmagan", status = 403 }, statusCode: 403);
            var block = await http.RequestServices.GetRequiredService<IPlanService>().RequireFeature(org, feature, http.RequestAborted);
            return block is null ? await next(ctx) : block.ToResult();
        });

    public static void MapBilling(this IEndpointRouteBuilder api)
    {
        // Tarif, foydalanish va tariflar jadvali (har bir a'zo ko'radi; o'zgartirish — platforma administratori, 9-bosqich)
        api.MapGet("/billing", async (HttpContext h, PlanService plans, CancellationToken ct) =>
        {
            var a = h.Access();
            var plan = await plans.Get(a.OrgId, ct);
            return Results.Ok(new
            {
                plan = new { plan.Code, plan.Name, plan.Rank, plan.Status, plan.SubscribedPlan, plan.TrialEndsAt, plan.PaidUntil, limits = plan.Limits, features = plan.Features.Order() },
                usage = await plans.Usage(a.OrgId, ct),
                plans = await plans.Catalog(ct),
                featureNames = PlanService.FeatureNames,
            });
        }).RequireMember();
    }
}

using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.RateLimiting;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Crm.Modules.Business;

// =====================================================================================================
// API kalitlari
// =====================================================================================================

/// <summary>API kalitga berilishi mumkin bo'lgan doiralar: faqat biznes ma'lumotlari. Boshqaruv (a'zolar, rollar, sozlamalar,
/// integratsiyalar, audit) kalit bilan bajarilmaydi.</summary>
public static class ApiScopes
{
    public static readonly string[] Allowed =
    [
        "customers.read", "customers.write", "customers.delete",
        "leads.read", "leads.write", "leads.delete",
        "deals.read", "deals.write", "deals.delete",
        "tasks.read", "tasks.write", "tasks.delete",
        "products.read", "products.write", "products.delete",
        "invoices.read", "invoices.write",
        "documents.read", "documents.write", "documents.delete",
        "employees.read", "analytics.read",
    ];
}

public sealed class ApiKeyAuthOptions : AuthenticationSchemeOptions;

/// <summary>
/// Noto'g'ri API kalit urinishlari IP bo'yicha sanaladi (ApiKeys:FailedPerMinutePerIp). Umumiy kalit chegarasi tekshirilmagan
/// prefiksga bog'langan — hujumchi har so'rovda boshqa prefiks yuborib uni chetlab o'tardi; bu chegara esa IP'ga bog'liq.
/// </summary>
public sealed class ApiKeyFailureThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _ip;
    public ApiKeyFailureThrottle(IConfiguration cfg)
    {
        var limit = Math.Max(1, cfg.GetValue("ApiKeys:FailedPerMinutePerIp", 20));
        _ip = PartitionedRateLimiter.Create<string, string>(k => RateLimitPartition.GetFixedWindowLimiter(k,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    }
    public bool Blocked(string? ip) => _ip.GetStatistics("ip:" + (ip ?? "unknown"))?.CurrentAvailablePermits <= 0;
    public void Failed(string? ip) { using var _ = _ip.AttemptAcquire("ip:" + (ip ?? "unknown")); }
    public void Dispose() => _ip.Dispose();
}

/// <summary>"Authorization: Bearer crm_&lt;id&gt;_&lt;sir&gt;" ni tekshiradi. Kalit bazada faqat xesh ko'rinishida.</summary>
public sealed class ApiKeyAuthHandler(IOptionsMonitor<ApiKeyAuthOptions> o, ILoggerFactory lf, UrlEncoder enc, IServiceProvider sp)
    : AuthenticationHandler<ApiKeyAuthOptions>(o, lf, enc)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var h = Request.Headers.Authorization.ToString();
        const string bearer = "Bearer ";
        if (!h.StartsWith(bearer + AuthSchemes.ApiKeyPrefix, StringComparison.Ordinal)) return AuthenticateResult.NoResult();
        var key = h[bearer.Length..].Trim();
        var ip = Context.Connection.RemoteIpAddress?.ToString();
        var throttle = sp.GetService<ApiKeyFailureThrottle>();
        if (throttle?.Blocked(ip) == true) { Context.Items[ThrottledKey] = true; return AuthenticateResult.Fail("throttled"); }
        if (key.Length is < 20 or > 200) { throttle?.Failed(ip); return AuthenticateResult.Fail("invalid api key"); }
        if (sp.GetService<NpgsqlDataSource>() is not { } ds) return AuthenticateResult.Fail("no database");
        await using var c = await ds.OpenConnectionAsync(Context.RequestAborted);
        await using var q = new NpgsqlCommand("select id, org_id, created_by, scopes from api_key_authenticate(@h)", c);
        q.Parameters.AddWithValue("h", SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        await using var r = await q.ExecuteReaderAsync(Context.RequestAborted);
        if (!await r.ReadAsync(Context.RequestAborted)) { throttle?.Failed(ip); return AuthenticateResult.Fail("invalid api key"); }
        var claims = new List<Claim>
        {
            new("sub", r.GetGuid(2).ToString()),
            new("org", r.GetGuid(1).ToString()),
            new(AuthSchemes.KeyClaim, r.GetGuid(0).ToString()),
        };
        claims.AddRange(r.GetFieldValue<string[]>(3).Select(s => new Claim(AuthSchemes.ScopeClaim, s)));
        // Tarif tushirilgan bo'lsa (masalan, sinov tugagan) — API kalitlar ishlamaydi
        if (sp.GetService<IPlanService>() is { } plans && await plans.RequireFeature(r.GetGuid(1), "api", Context.RequestAborted) is { } block)
        {
            Context.Items[PlanBlockKey] = block;
            return AuthenticateResult.Fail("plan");
        }
        var id = new ClaimsIdentity(claims, AuthSchemes.ApiKey, "sub", null);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id), AuthSchemes.ApiKey));
    }

    private const string PlanBlockKey = "crm.apikey.plan_block";
    private const string ThrottledKey = "crm.apikey.throttled";

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Items.ContainsKey(ThrottledKey))
        {
            Response.StatusCode = 429;
            Response.Headers.RetryAfter = "60";
            return Response.WriteAsJsonAsync(new { title = "Noto'g'ri API kalit bilan juda ko'p urinish. Birozdan keyin qayta urining", status = 429, code = "api_key_throttled" });
        }
        if (Context.Items[PlanBlockKey] is PlanBlock b)
        {
            Response.StatusCode = 402;
            return Response.WriteAsJsonAsync(new { title = b.Title, status = 402, code = b.Code, feature = b.Feature, requiredPlan = b.RequiredPlan });
        }
        Response.StatusCode = 401;
        return Response.WriteAsJsonAsync(new { title = "API kalit yaroqsiz yoki bekor qilingan", status = 401, code = "invalid_api_key" });
    }
}

// =====================================================================================================
// Katalog (Marketplace) va ulanishlar
// =====================================================================================================

/// <summary>Ulanish maydoni. Secret=true bo'lsa shifrlanadi va hech qachon qaytarilmaydi.</summary>
public sealed record CatalogField(string Name, bool Secret = false, bool Required = true, string Kind = "text");

/// <summary>Katalog elementi. Status: available — ulash mumkin; builtin — tizimda o'zi bor (sozlash shart emas); planned — rejada.
/// Tier: qaysi tarifdan boshlab (tarif tizimi 4-bosqichda bog'lanadi).</summary>
public sealed record CatalogItem(string Id, string Category, string Name, string Status, string Tier, CatalogField[] Fields);

public static class IntegrationCatalog
{
    public static readonly CatalogItem[] All =
    [
        // AI (mijozning o'z kaliti) — 2-bosqich
        new("ai_gemini", "ai", "Google Gemini", "available", "business", [new("apiKey", Secret: true), new("model", Required: false)]),
        new("ai_openai", "ai", "OpenAI", "available", "business", [new("apiKey", Secret: true), new("model", Required: false)]),
        new("ai_claude", "ai", "Anthropic Claude", "available", "business", [new("apiKey", Secret: true), new("model", Required: false)]),
        // Lid manbalari — 5-bosqich
        new("telegram_bot", "leads", "Telegram bot", "available", "standard", [new("botToken", Secret: true), new("greeting", Required: false, Kind: "textarea"), new("thanks", Required: false, Kind: "textarea")]),
        new("web_form", "leads", "Sayt formasi va UTM", "builtin", "standard", []),
        new("instagram", "leads", "Instagram", "planned", "business", []),
        new("facebook_leads", "leads", "Facebook lid-formalari", "planned", "business", []),
        new("whatsapp", "leads", "WhatsApp Business", "planned", "business", []),
        // Telefoniya — 6-bosqich
        new("pbx", "telephony", "IP telefoniya (3CX, Asterisk, bulutli ATS)", "available", "standard",
            [new("originateUrl", Required: false), new("allowedIps", Required: false), new("autoLead", Required: false, Kind: "bool"),
             new("missedTask", Required: false, Kind: "bool"), new("webhookToken", Secret: true, Required: false), new("originateToken", Secret: true, Required: false)]),
        // Bildirishnomalar — 7-bosqich
        new("sms_eskiz", "notifications", "SMS (Eskiz)", "available", "standard", [new("email"), new("password", Secret: true), new("from", Required: false)]),
        // Elektron faktura — 8-bosqich
        new("didox", "einvoice", "Didox", "planned", "business", []),
        new("faktura_uz", "einvoice", "Faktura.uz", "planned", "business", []),
        // Ombor va ERP
        new("external_stock", "erp", "Tashqi ombor dasturi (qoldiq tashqaridan)", "planned", "business", []),
        new("erp_module4", "erp", "Module4 ERP", "planned", "business", []),
        new("marketplace", "marketplace", "Marketplace", "planned", "business", []),
        // Ichki imkoniyatlar (alohida sozlash shart emas)
        new("rest_api", "developer", "REST API va API kalitlari", "builtin", "business", []),
        new("webhooks", "developer", "Webhooklar", "builtin", "business", []),
    ];

    public static CatalogItem? Find(string id) => All.FirstOrDefault(x => x.Id == id);
}

/// <summary>Ulanishni tekshiruvchi (provayder bo'yicha). Tekshiruvchi yo'q provayderda holat "unchecked" qoladi.</summary>
public interface IIntegrationTester
{
    string Provider { get; }
    /// <returns>null — muvaffaqiyat; aks holda foydalanuvchiga ko'rsatiladigan xato (sirsiz).</returns>
    Task<string?> Test(IReadOnlyDictionary<string, string> config, IReadOnlyDictionary<string, string> secrets, CancellationToken ct);
}

public sealed record IntegrationSave(bool? Enabled, Dictionary<string, string>? Config, Dictionary<string, string>? Secrets);
public sealed record ApiKeyCreate(string Name, string[] Scopes, int? ExpiresInDays);
public sealed record WebhookCreate(string Url, string[] Events);
public sealed record WebhookPatch(string? Url, string[]? Events, bool? Enabled);

/// <summary>Ulanishlar, API kalitlari, webhooklar va jurnal. Hammasi korxona konteksti (RLS) ichida.</summary>
public sealed class IntegrationStore(NpgsqlDataSource ds, ISecretProtector protector, IEnumerable<IIntegrationTester> testers, IConfiguration cfg, IPlanService plans)
{
    public const string SecretPurpose = "integration";
    public const string WebhookPurpose = "webhook";

    public static readonly string[] WebhookEvents =
    [
        "customer.created", "customer.updated", "customer.deleted",
        "lead.created", "lead.updated", "lead.deleted",
        "deal.created", "deal.updated", "deal.deleted", "deal.won", "deal.lost",
        "invoice.created", "invoice.updated", "invoice.deleted", "invoice.paid",
        "task.created", "task.updated", "task.deleted",
        "product.created", "product.updated", "product.deleted",
    ];

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    // ---------- katalog ----------
    public IResult Catalog() => Results.Ok(IntegrationCatalog.All.Select(x => new
    {
        x.Id,
        x.Category,
        x.Name,
        x.Status,
        x.Tier,
        fields = x.Fields.Select(f => new { f.Name, f.Secret, f.Required, f.Kind }),
        testable = testers.Any(t => t.Provider == x.Id),
    }));

    // ---------- ulanishlar ----------
    public async Task<IResult> List(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('provider', provider, 'enabled', enabled, 'config', config, 'secretHint', secret_hint,
                     'hasSecret', secret_enc is not null, 'status', status, 'lastError', last_error, 'lastCheckedAt', last_checked_at,
                     'updatedAt', updated_at) order by provider), '[]'::jsonb)::text
              from integrations
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> Save(string provider, IntegrationSave req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var item = IntegrationCatalog.Find(provider);
        if (item is null) return Problem(404, "Bunday integratsiya yo'q");
        if (item.Status != "available") return Problem(409, "Bu integratsiya hali ulanmaydi (rejada)", "not_available");
        if (req.Enabled != false && await plans.RequireTier(a.OrgId, item.Tier, ct) is { } block) return block.ToResult();
        var config = req.Config ?? [];
        var secrets = req.Secrets ?? [];
        foreach (var (k, v) in config)
        {
            var f = item.Fields.FirstOrDefault(x => x.Name == k && !x.Secret);
            if (f is null) return Problem(400, $"Noma'lum maydon: {k}");
            if (v is null || v.Length > 500) return Problem(400, $"{k} juda uzun");
        }
        foreach (var (k, v) in secrets)
        {
            if (!item.Fields.Any(x => x.Name == k && x.Secret)) return Problem(400, $"Noma'lum maxfiy maydon: {k}");
            if (string.IsNullOrWhiteSpace(v) || v.Length > 2000) return Problem(400, $"{k} noto'g'ri");
        }

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        // mavjud sirlar bilan birlashtiriladi: bo'sh qoldirilgan maxfiy maydon eski qiymatini saqlaydi
        var merged = new Dictionary<string, string>();
        await using (var q = new NpgsqlCommand("select secret_enc from integrations where provider=@p for update", c, tx))
        {
            q.Parameters.AddWithValue("p", provider);
            if (await q.ExecuteScalarAsync(ct) is byte[] old)
                merged = JsonSerializer.Deserialize<Dictionary<string, string>>(protector.Unprotect(SecretPurpose, a.OrgId, old)) ?? [];
        }
        foreach (var (k, v) in secrets) merged[k] = v.Trim();
        var missing = item.Fields.Where(f => f.Required && (f.Secret ? !merged.ContainsKey(f.Name) : !config.ContainsKey(f.Name) || string.IsNullOrWhiteSpace(config[f.Name]))).Select(f => f.Name).ToList();
        if (missing.Count > 0) return Problem(400, "To'ldirilmagan maydonlar: " + string.Join(", ", missing), "missing_fields");

        var first = item.Fields.FirstOrDefault(f => f.Secret && merged.ContainsKey(f.Name));
        var hint = first is null ? null : "…" + merged[first.Name][^Math.Min(4, merged[first.Name].Length)..];
        await using (var up = new NpgsqlCommand("""
            insert into integrations(org_id, provider, enabled, config, secret_enc, secret_hint, created_by, status)
            values (@o, @p, coalesce(@e, true), @cfg::jsonb, @s, @hint, @u, 'unchecked')
            on conflict (org_id, provider) do update set enabled = coalesce(@e, integrations.enabled), config = excluded.config,
              secret_enc = excluded.secret_enc, secret_hint = excluded.secret_hint, status = 'unchecked', last_error = null,
              updated_at = now(), row_version = integrations.row_version + 1
            """, c, tx))
        {
            up.Parameters.AddWithValue("o", a.OrgId); up.Parameters.AddWithValue("p", provider);
            up.Parameters.AddWithValue("e", NpgsqlTypes.NpgsqlDbType.Boolean, (object?)req.Enabled ?? DBNull.Value);
            up.Parameters.AddWithValue("cfg", JsonSerializer.Serialize(config));
            up.Parameters.AddWithValue("s", NpgsqlTypes.NpgsqlDbType.Bytea, merged.Count == 0 ? DBNull.Value : protector.Protect(SecretPurpose, a.OrgId, JsonSerializer.SerializeToUtf8Bytes(merged)));
            up.Parameters.AddWithValue("hint", (object?)hint ?? DBNull.Value);
            up.Parameters.AddWithValue("u", a.UserId);
            await up.ExecuteNonQueryAsync(ct);
        }
        // Auditga sir yozilmaydi: faqat qaysi maydonlar o'zgargani
        await AuditLog.Append(c, tx, "integration.saved", "integration", provider, new { config = config.Keys, secretsChanged = secrets.Keys, req.Enabled }, Ip(h), ct);
        await Log(c, tx, a.OrgId, provider, "info", "Sozlamalar saqlandi", ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public async Task<IResult> Remove(string provider, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var d = new NpgsqlCommand("delete from integrations where provider=@p", c, tx);
        d.Parameters.AddWithValue("p", provider);
        if (await d.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Ulanish topilmadi");
        await AuditLog.Append(c, tx, "integration.removed", "integration", provider, null, Ip(h), ct);
        await Log(c, tx, a.OrgId, provider, "info", "Ulanish o'chirildi (kalitlar o'chirildi)", ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Saqlangan sozlamalar bilan provayderga sinov so'rovi. Natija holatga yoziladi.</summary>
    public async Task<IResult> Test(string provider, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var tester = testers.FirstOrDefault(t => t.Provider == provider);
        if (tester is null) return Problem(409, "Bu integratsiya uchun tekshiruv yo'q", "not_testable");
        var conn = await Load(a.OrgId, a.UserId, provider, ct);
        if (conn is null) return Problem(404, "Avval sozlamalarni saqlang");
        string? error;
        try { error = await tester.Test(conn.Value.Config, conn.Value.Secrets, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { error = "Xizmatga ulanib bo'lmadi"; }
        await SetStatus(a.OrgId, a.UserId, provider, error, ct);
        return Results.Ok(new { ok = error is null, error });
    }

    /// <summary>Bitta maxfiy maydonni server tomonida o'rnatish (masalan, generatsiya qilingan token) — chaqiruvchining tranzaksiyasida.</summary>
    public async Task SetSecret(NpgsqlConnection c, NpgsqlTransaction tx, Guid org, string provider, string key, string value, CancellationToken ct)
    {
        var merged = new Dictionary<string, string>();
        await using (var q = new NpgsqlCommand("select secret_enc from integrations where provider=@p for update", c, tx))
        {
            q.Parameters.AddWithValue("p", provider);
            if (await q.ExecuteScalarAsync(ct) is byte[] old)
                merged = JsonSerializer.Deserialize<Dictionary<string, string>>(protector.Unprotect(SecretPurpose, org, old)) ?? [];
        }
        merged[key] = value;
        var item = IntegrationCatalog.Find(provider);
        var first = item?.Fields.FirstOrDefault(f => f.Secret && merged.ContainsKey(f.Name));
        var hint = first is null ? null : "…" + merged[first.Name][^Math.Min(4, merged[first.Name].Length)..];
        await using var up = new NpgsqlCommand("update integrations set secret_enc = @s, secret_hint = @hint, updated_at = now(), row_version = row_version + 1 where provider = @p", c, tx);
        up.Parameters.AddWithValue("p", provider);
        up.Parameters.AddWithValue("s", protector.Protect(SecretPurpose, org, JsonSerializer.SerializeToUtf8Bytes(merged)));
        up.Parameters.AddWithValue("hint", (object?)hint ?? DBNull.Value);
        await up.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Boshqa modullar uchun: yoqilgan ulanish sozlamalari va ochilgan sirlar (faqat server ichida).</summary>
    public async Task<(Dictionary<string, string> Config, Dictionary<string, string> Secrets)?> Load(Guid org, Guid user, string provider, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("select config::text, secret_enc from integrations where provider=@p and enabled", c, tx);
        q.Parameters.AddWithValue("p", provider);
        await using var r = await q.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var config = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(0)) ?? [];
        var secrets = r.IsDBNull(1) ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(protector.Unprotect(SecretPurpose, org, r.GetFieldValue<byte[]>(1))) ?? [];
        return (config, secrets);
    }

    public async Task SetStatus(Guid org, Guid user, string provider, string? error, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
        await using var _ = c; await using var __ = tx;
        await using (var u = new NpgsqlCommand("update integrations set status=@s, last_error=@e, last_checked_at=now() where provider=@p", c, tx))
        {
            u.Parameters.AddWithValue("s", error is null ? "ok" : "error"); u.Parameters.AddWithValue("e", (object?)error ?? DBNull.Value);
            u.Parameters.AddWithValue("p", provider);
            await u.ExecuteNonQueryAsync(ct);
        }
        await Log(c, tx, org, provider, error is null ? "info" : "error", error ?? "Tekshiruv muvaffaqiyatli", ct);
        await tx.CommitAsync(ct);
    }

    private static async Task Log(NpgsqlConnection c, NpgsqlTransaction tx, Guid org, string source, string level, string message, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("insert into integration_log(org_id, source, level, message) values (@o,@s,@l,left(@m,1000))", c, tx);
        q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("s", source); q.Parameters.AddWithValue("l", level); q.Parameters.AddWithValue("m", message);
        await q.ExecuteNonQueryAsync(ct);
    }

    public async Task<IResult> LogList(string? source, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'source', source, 'level', level, 'message', message, 'at', at) order by id desc), '[]'::jsonb)::text
              from (select * from integration_log where @s::text is null or source = @s order by id desc limit 100) x
            """, c, tx);
        q.Parameters.AddWithValue("s", NpgsqlTypes.NpgsqlDbType.Text, (object?)source ?? DBNull.Value);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    // ---------- API kalitlari ----------
    public IResult Scopes(HttpContext h) => Results.Ok(ApiScopes.Allowed.Where(h.Access().Can));

    public async Task<IResult> ApiKeys(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', k.id, 'name', k.name, 'prefix', 'crm_' || k.key_id || '_…', 'scopes', k.scopes,
                     'createdByName', u.name, 'createdAt', k.created_at, 'expiresAt', k.expires_at, 'lastUsedAt', k.last_used_at, 'revokedAt', k.revoked_at)
                     order by k.revoked_at nulls first, k.created_at desc), '[]'::jsonb)::text
              from api_keys k left join users u on u.id = k.created_by
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> CreateApiKey(ApiKeyCreate req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var name = req.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 100) return Problem(400, "Kalit nomi 1–100 belgi bo'lsin");
        var scopes = (req.Scopes ?? []).Distinct().ToArray();
        if (scopes.Length == 0) return Problem(400, "Kamida bitta ruxsat tanlang");
        if (scopes.Any(s => !ApiScopes.Allowed.Contains(s))) return Problem(400, "Bu ruxsat API kalitga berilmaydi");
        if (scopes.Any(s => !a.Can(s))) return Problem(403, "O'zingizda yo'q huquqni kalitga bera olmaysiz", "escalation");
        if (req.ExpiresInDays is < 1 or > 3650) return Problem(400, "Amal muddati 1–3650 kun");

        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
        var keyId = new string(Enumerable.Range(0, 12).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var key = $"{AuthSchemes.ApiKeyPrefix}{keyId}_{secret}";
        var id = Guid.NewGuid();

        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using (var q = new NpgsqlCommand("""
            insert into api_keys(id, org_id, name, key_id, key_hash, scopes, created_by, expires_at)
            values (@id, @o, @n, @k, @h, @s, @u, case when @d::int is null then null else now() + make_interval(days => @d::int) end)
            """, c, tx))
        {
            q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("n", name);
            q.Parameters.AddWithValue("k", keyId); q.Parameters.AddWithValue("h", SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            q.Parameters.AddWithValue("s", scopes); q.Parameters.AddWithValue("u", a.UserId);
            q.Parameters.AddWithValue("d", NpgsqlTypes.NpgsqlDbType.Integer, (object?)req.ExpiresInDays ?? DBNull.Value);
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "api_key.created", "api_key", id.ToString(), new { name, scopes, keyId }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id, key, prefix = $"{AuthSchemes.ApiKeyPrefix}{keyId}_…" }, statusCode: 201); // kalit faqat shu javobda ko'rinadi
    }

    public async Task<IResult> RevokeApiKey(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("update api_keys set revoked_at = now() where id=@id and revoked_at is null", c, tx);
        q.Parameters.AddWithValue("id", id);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Kalit topilmadi yoki allaqachon bekor qilingan");
        await AuditLog.Append(c, tx, "api_key.revoked", "api_key", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---------- webhooklar ----------
    private string? ValidateUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 500 || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return "Manzil noto'g'ri";
        var allowPrivate = cfg.GetValue("Webhooks:AllowPrivateNetworks", false);
        if (u.Scheme != Uri.UriSchemeHttps && !(allowPrivate && u.Scheme == Uri.UriSchemeHttp)) return "Faqat https:// manzil qabul qilinadi";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "Manzilda login/parol bo'lmasin";
        if (!allowPrivate && (u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(u.Host, out var ip) && WebhookNetwork.IsPrivate(ip))))
            return "Ichki tarmoq manzillariga yuborilmaydi";
        return null;
    }

    public IResult Events() => Results.Ok(WebhookEvents);

    public async Task<IResult> Webhooks(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'url', url, 'events', events, 'enabled', enabled, 'createdAt', created_at,
                     'lastStatus', last_status, 'lastDeliveryAt', last_delivery_at, 'failureCount', failure_count) order by created_at), '[]'::jsonb)::text
              from webhooks
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> CreateWebhook(WebhookCreate req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (ValidateUrl(req.Url) is { } err) return Problem(400, err);
        var events = (req.Events ?? []).Distinct().ToArray();
        if (events.Length == 0 || events.Any(e => !WebhookEvents.Contains(e))) return Problem(400, "Hodisalar noto'g'ri");
        var secret = "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var id = Guid.NewGuid();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using (var n = new NpgsqlCommand("select count(*) from webhooks", c, tx))
            if ((long)(await n.ExecuteScalarAsync(ct))! >= 20) return Problem(409, "Webhooklar soni 20 tadan oshmasin");
        await using (var q = new NpgsqlCommand("insert into webhooks(id, org_id, url, events, secret_enc, created_by) values (@id,@o,@url,@ev,@s,@u)", c, tx))
        {
            q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("url", req.Url.Trim());
            q.Parameters.AddWithValue("ev", events); q.Parameters.AddWithValue("s", protector.Protect(WebhookPurpose, a.OrgId, Encoding.UTF8.GetBytes(secret)));
            q.Parameters.AddWithValue("u", a.UserId);
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "webhook.created", "webhook", id.ToString(), new { url = req.Url.Trim(), events }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id, secret }, statusCode: 201); // imzo kaliti faqat shu javobda
    }

    public async Task<IResult> PatchWebhook(Guid id, WebhookPatch req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (req.Url is not null && ValidateUrl(req.Url) is { } err) return Problem(400, err);
        if (req.Events is not null && (req.Events.Length == 0 || req.Events.Any(e => !WebhookEvents.Contains(e)))) return Problem(400, "Hodisalar noto'g'ri");
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            update webhooks set url = coalesce(@url, url), events = coalesce(@ev, events), enabled = coalesce(@en, enabled),
                   failure_count = case when @en then 0 else failure_count end
             where id = @id
            """, c, tx);
        q.Parameters.AddWithValue("id", id);
        q.Parameters.AddWithValue("url", NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Url?.Trim() ?? DBNull.Value);
        q.Parameters.AddWithValue("ev", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, (object?)req.Events?.Distinct().ToArray() ?? DBNull.Value);
        q.Parameters.AddWithValue("en", NpgsqlTypes.NpgsqlDbType.Boolean, (object?)req.Enabled ?? DBNull.Value);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Webhook topilmadi");
        await AuditLog.Append(c, tx, "webhook.updated", "webhook", id.ToString(), new { req.Url, req.Events, req.Enabled }, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public async Task<IResult> DeleteWebhook(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("delete from webhooks where id=@id", c, tx);
        q.Parameters.AddWithValue("id", id);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Webhook topilmadi");
        await AuditLog.Append(c, tx, "webhook.deleted", "webhook", id.ToString(), null, Ip(h), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Sinov hodisasi (ping) navbatga qo'yiladi — fon jarayoni bir necha soniyada yuboradi.</summary>
    public async Task<IResult> PingWebhook(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("select webhook_ping(@id)", c, tx);
        q.Parameters.AddWithValue("id", id);
        if (await q.ExecuteScalarAsync(ct) is not true) return Problem(404, "Webhook topilmadi");
        await tx.CommitAsync(ct);
        return Results.Accepted();
    }

    public async Task<IResult> Deliveries(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'event', event, 'status', status, 'attempts', attempts, 'lastStatus', last_status,
                     'lastError', last_error, 'createdAt', created_at, 'deliveredAt', delivered_at, 'nextAttemptAt', next_attempt_at) order by created_at desc), '[]'::jsonb)::text
              from (select * from webhook_deliveries where webhook_id = @id order by created_at desc limit 50) x
            """, c, tx);
        q.Parameters.AddWithValue("id", id);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }
}

// =====================================================================================================
// Webhook yuborish
// =====================================================================================================

public static class WebhookNetwork
{
    /// <summary>Ichki, xizmat va maxsus manzillar (SSRF: webhook ichki tarmoqqa yo'naltirilmasin).</summary>
    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 0 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || b[0] >= 224
                || (b[0] == 192 && b[1] == 0 && b[2] == 0) || (b[0] == 198 && (b[1] == 18 || b[1] == 19));
        }
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal) return true;
        var v6 = ip.GetAddressBytes();
        // Ichki IPv4'ni o'z ichiga oluvchi o'tish manzillari: NAT64 (64:ff9b::/96, 64:ff9b:1::/48), 6to4 (2002::/16),
        // Teredo (2001::/32), IPv4-compatible (::/96) va hujjatlar diapazoni (2001:db8::/32) — hammasi rad etiladi
        if (v6[0] == 0x00 && v6[1] == 0x64 && v6[2] == 0xff && v6[3] == 0x9b) return true;
        if (v6[0] == 0x20 && v6[1] == 0x02) return true;
        if (v6[0] == 0x20 && v6[1] == 0x01 && v6[2] == 0x00 && v6[3] == 0x00) return true;
        if (v6[0] == 0x20 && v6[1] == 0x01 && v6[2] == 0x0d && v6[3] == 0xb8) return true;
        if (v6.Take(12).All(x => x == 0)) return true;
        return false;
    }

    /// <summary>DNS javobi ham tekshiriladi (DNS rebinding): ulanish aynan tekshirilgan manzilga ochiladi.</summary>
    public static SocketsHttpHandler Handler(bool allowPrivate) => new()
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = async (ctx, ct) =>
        {
            var addrs = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var target = addrs.FirstOrDefault(a => allowPrivate || !IsPrivate(a))
                ?? throw new HttpRequestException("Ichki tarmoq manzillariga yuborilmaydi");
            var s = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(new IPEndPoint(target, ctx.DnsEndPoint.Port), ct); return new NetworkStream(s, ownsSocket: true); }
            catch { s.Dispose(); throw; }
        },
    };

    public static string Sign(string secret, long timestamp, string body)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        return $"t={timestamp},v1={Convert.ToHexStringLower(mac)}";
    }
}

/// <summary>
/// Navbatdagi webhooklarni yuboradi (so'rov oqimidan tashqarida). Imzo: X-CRM-Signature = "t=&lt;unix&gt;,v1=HMAC-SHA256(secret, t + '.' + body)".
/// Xato bo'lsa qayta uriniladi (1m, 5m, 30m, 2s, 6s). Webhooks:PollSeconds=0 — avtomatik yuborish o'chiq (testlar RunOnce chaqiradi).
/// </summary>
public sealed class WebhookDispatcher(IServiceProvider sp, IConfiguration cfg, IHttpClientFactory http, ILogger<WebhookDispatcher> log) : BackgroundService
{
    private sealed record Item(Guid Id, Guid OrgId, Guid WebhookId, string Url, byte[] SecretEnc, string Event, string Payload, int Attempts);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Webhooks:PollSeconds", 5);
        if (seconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Webhook navbatini o'qib bo'lmadi"); }
        }
    }

    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var protector = sp.GetRequiredService<ISecretProtector>();
        var items = new List<Item>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select id, org_id, webhook_id, url, secret_enc, event, payload::text, attempts from claim_webhook_deliveries(20)", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                items.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetString(3), r.GetFieldValue<byte[]>(4), r.GetString(5), r.GetString(6), r.GetInt32(7)));

        var ok = 0;
        foreach (var d in items)
        {
            int status = 0; string? error = null;
            try
            {
                var secret = Encoding.UTF8.GetString(protector.Unprotect(IntegrationStore.WebhookPurpose, d.OrgId, d.SecretEnc));
                using var req = new HttpRequestMessage(HttpMethod.Post, d.Url) { Content = new StringContent(d.Payload, Encoding.UTF8, "application/json") };
                req.Headers.Add("X-CRM-Event", d.Event);
                req.Headers.Add("X-CRM-Delivery", d.Id.ToString());
                req.Headers.Add("X-CRM-Signature", WebhookNetwork.Sign(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), d.Payload));
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var res = await http.CreateClient("webhooks").SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                status = (int)res.StatusCode;
                if (!res.IsSuccessStatusCode) error = $"HTTP {status}";
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                error = e is TaskCanceledException ? "Javob kutish vaqti tugadi (10 s)" : "Ulanib bo'lmadi: " + e.Message;
            }
            await using var c = await ds.OpenConnectionAsync(ct);
            await using var fin = new NpgsqlCommand("select finish_webhook_delivery(@id, @ok, @st, @err)", c);
            fin.Parameters.AddWithValue("id", d.Id); fin.Parameters.AddWithValue("ok", error is null);
            fin.Parameters.AddWithValue("st", NpgsqlTypes.NpgsqlDbType.Integer, status == 0 ? DBNull.Value : status);
            fin.Parameters.AddWithValue("err", NpgsqlTypes.NpgsqlDbType.Text, (object?)error ?? DBNull.Value);
            await fin.ExecuteNonQueryAsync(ct);
            if (error is null) ok++;
        }
        return ok;
    }
}

// =====================================================================================================
// Ro'yxatdan o'tkazish va endpointlar
// =====================================================================================================

public static class IntegrationsSetup
{
    public static IServiceCollection AddIntegrations(this IServiceCollection s, IConfiguration cfg)
    {
        s.AddAuthentication().AddScheme<ApiKeyAuthOptions, ApiKeyAuthHandler>(AuthSchemes.ApiKey, null);
        s.AddSingleton<IntegrationStore>();
        s.AddHttpClient("webhooks").ConfigurePrimaryHttpMessageHandler(() => WebhookNetwork.Handler(cfg.GetValue("Webhooks:AllowPrivateNetworks", false)));
        s.AddSingleton<WebhookDispatcher>();
        s.AddHostedService(sp => sp.GetRequiredService<WebhookDispatcher>());
        // API kalit bo'yicha so'rovlar chegarasi (kalitning ochiq qismi bo'yicha; cookie so'rovlariga ta'sir qilmaydi)
        var perMinute = cfg.GetValue("ApiKeys:RateLimitPerMinute", 120);
        s.AddSingleton<ApiKeyFailureThrottle>();
        s.Configure<RateLimiterOptions>(o =>
        {
            o.RejectionStatusCode = 429;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            {
                var h = ctx.Request.Headers.Authorization.ToString();
                const string p = "Bearer " + AuthSchemes.ApiKeyPrefix;
                return h.StartsWith(p, StringComparison.Ordinal) && h.Length >= p.Length + 12
                    ? RateLimitPartition.GetFixedWindowLimiter("key:" + h.Substring(p.Length, 12), _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                    : RateLimitPartition.GetNoLimiter("cookie");
            });
        });
        return s;
    }

    public static void MapIntegrations(this IEndpointRouteBuilder api)
    {
        const string manage = "integrations.manage";
        // Katalog hamma a'zoga ko'rinadi (Marketplace sahifasi), boshqaruv — integrations.manage
        api.MapGet("/integrations/catalog", (IntegrationStore s) => s.Catalog()).RequireMember();
        api.MapGet("/integrations", (HttpContext h, IntegrationStore s, CancellationToken ct) => s.List(h, ct)).RequirePermission(manage);
        api.MapPut("/integrations/{provider}", (string provider, IntegrationSave r, HttpContext h, IntegrationStore s, CancellationToken ct) => s.Save(provider, r, h, ct)).RequirePermission(manage);
        api.MapDelete("/integrations/{provider}", (string provider, HttpContext h, IntegrationStore s, CancellationToken ct) => s.Remove(provider, h, ct)).RequirePermission(manage);
        api.MapPost("/integrations/{provider}/test", (string provider, HttpContext h, IntegrationStore s, CancellationToken ct) => s.Test(provider, h, ct)).RequirePermission(manage);
        api.MapGet("/integrations/log", (string? source, HttpContext h, IntegrationStore s, CancellationToken ct) => s.LogList(source, h, ct)).RequirePermission(manage);

        api.MapGet("/developer/scopes", (HttpContext h, IntegrationStore s) => s.Scopes(h)).RequirePermission(manage);
        api.MapGet("/developer/api-keys", (HttpContext h, IntegrationStore s, CancellationToken ct) => s.ApiKeys(h, ct)).RequirePermission(manage);
        api.MapPost("/developer/api-keys", (ApiKeyCreate r, HttpContext h, IntegrationStore s, CancellationToken ct) => s.CreateApiKey(r, h, ct)).RequirePermission(manage).RequireFeature("api");
        api.MapDelete("/developer/api-keys/{id:guid}", (Guid id, HttpContext h, IntegrationStore s, CancellationToken ct) => s.RevokeApiKey(id, h, ct)).RequirePermission(manage);

        api.MapGet("/developer/webhook-events", (IntegrationStore s) => s.Events()).RequirePermission(manage);
        api.MapGet("/developer/webhooks", (HttpContext h, IntegrationStore s, CancellationToken ct) => s.Webhooks(h, ct)).RequirePermission(manage);
        api.MapPost("/developer/webhooks", (WebhookCreate r, HttpContext h, IntegrationStore s, CancellationToken ct) => s.CreateWebhook(r, h, ct)).RequirePermission(manage).RequireFeature("api");
        api.MapPatch("/developer/webhooks/{id:guid}", (Guid id, WebhookPatch r, HttpContext h, IntegrationStore s, CancellationToken ct) => s.PatchWebhook(id, r, h, ct)).RequirePermission(manage).RequireFeature("api");
        api.MapDelete("/developer/webhooks/{id:guid}", (Guid id, HttpContext h, IntegrationStore s, CancellationToken ct) => s.DeleteWebhook(id, h, ct)).RequirePermission(manage);
        api.MapPost("/developer/webhooks/{id:guid}/ping", (Guid id, HttpContext h, IntegrationStore s, CancellationToken ct) => s.PingWebhook(id, h, ct)).RequirePermission(manage).RequireFeature("api");
        api.MapGet("/developer/webhooks/{id:guid}/deliveries", (Guid id, HttpContext h, IntegrationStore s, CancellationToken ct) => s.Deliveries(id, h, ct)).RequirePermission(manage);
    }
}

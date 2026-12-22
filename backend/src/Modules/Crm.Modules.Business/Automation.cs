using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Business;

public sealed record RuleRequest(string? Name, bool? Enabled, string? Trigger, JsonElement? Conditions, JsonElement? Actions);

/// <summary>Avtomatlashtirish qoidalari: hodisa → shartlar (hammasi bajarilsa) → amallar.</summary>
public sealed class AutomationStore(NpgsqlDataSource ds)
{
    public static readonly string[] Triggers = ["lead.created", "customer.created", "deal.created", "deal.stage_changed", "deal.won", "deal.lost", "invoice.paid", "call.missed"];
    public static readonly string[] Ops = ["eq", "neq", "contains", "gt", "gte", "lt", "lte", "empty", "not_empty"];
    public static readonly string[] ActionTypes = ["create_task", "assign", "set_status", "notify", "send_sms"];
    /// <summary>Har hodisada shartga qo'yiladigan maydonlar (yozuvning ustunlari).</summary>
    public static readonly Dictionary<string, string[]> FieldsByEntity = new()
    {
        ["leads"] = ["name", "email", "phone", "company", "source", "status", "score", "utm_source", "utm_campaign", "owner_user_id"],
        ["customers"] = ["name", "email", "phone", "company", "status", "value", "owner_user_id"],
        ["deals"] = ["title", "value", "currency", "pipeline_id", "stage_id", "previous_stage_id", "outcome", "owner_user_id"],
        ["invoices"] = ["number", "total", "currency", "customer_id", "owner_user_id"],
        ["calls"] = ["direction", "client_number", "ext", "user_id", "lead_created"],
    };
    public static string EntityOf(string trigger) => trigger.Split('.')[0] switch { "lead" => "leads", "customer" => "customers", "deal" => "deals", "invoice" => "invoices", _ => "calls" };

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);

    public IResult Meta() => Results.Ok(new { triggers = Triggers, ops = Ops, actions = ActionTypes, fields = Triggers.ToDictionary(t => t, t => FieldsByEntity[EntityOf(t)]) });

    /// <summary>Qoida tuzilishini tekshirish (saqlashdan oldin). Xato bo'lsa — foydalanuvchiga matn.</summary>
    public static string? Validate(string trigger, JsonElement conditions, JsonElement actions)
    {
        if (!Triggers.Contains(trigger)) return "Hodisa noto'g'ri";
        var ent = EntityOf(trigger);
        if (conditions.ValueKind != JsonValueKind.Array || conditions.GetArrayLength() > 10) return "Shartlar ro'yxati noto'g'ri (10 tagacha)";
        foreach (var c in conditions.EnumerateArray())
        {
            var f = Str(c, "field"); var op = Str(c, "op");
            if (f is null || !FieldsByEntity[ent].Contains(f)) return $"Shart maydoni noto'g'ri: {f}";
            if (op is null || !Ops.Contains(op)) return $"Shart amali noto'g'ri: {op}";
            if (op is not ("empty" or "not_empty") && (Str(c, "value") is not { Length: <= 200 })) return "Shart qiymati kerak (200 belgigacha)";
        }
        if (actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() is < 1 or > 10) return "Kamida bitta amal kerak (10 tagacha)";
        foreach (var a in actions.EnumerateArray())
        {
            var type = Str(a, "type");
            switch (type)
            {
                case "create_task":
                    if (Str(a, "title") is not { Length: >= 1 and <= 200 }) return "Vazifa nomi 1–200 belgi";
                    if (a.TryGetProperty("dueInHours", out var d) && (d.ValueKind != JsonValueKind.Number || d.GetInt32() is < 0 or > 720)) return "Muddat 0–720 soat";
                    if (Str(a, "priority") is { } p && p is not ("LOW" or "MEDIUM" or "HIGH")) return "Muhimlik: LOW, MEDIUM, HIGH";
                    if (Str(a, "assignee") is not null && Assignee(a) is null) return "Ijrochi: owner (yozuv mas'uli) yoki xodim id";
                    break;
                case "assign":
                    if (ent is not ("leads" or "customers" or "deals")) return "Taqsimlash faqat lid, mijoz va bitim uchun";
                    if (!a.TryGetProperty("userIds", out var u) || u.ValueKind != JsonValueKind.Array || u.GetArrayLength() is < 1 or > 50
                        || u.EnumerateArray().Any(x => !Guid.TryParse(x.GetString(), out _))) return "Taqsimlash uchun 1–50 xodim tanlang";
                    break;
                case "set_status":
                    var allowed = ent switch
                    {
                        "leads" => new[] { "New", "Contacted", "Qualified", "Proposal Sent", "Negotiation", "Won", "Lost", "Unqualified" },
                        "customers" => ["Active", "Inactive", "Lead", "Churned"],
                        _ => [],
                    };
                    if (allowed.Length == 0) return "Holatni o'zgartirish faqat lid va mijoz uchun";
                    if (!allowed.Contains(Str(a, "value"))) return $"Holat: {string.Join(", ", allowed)}";
                    break;
                case "notify":
                    if (Str(a, "text") is not { Length: >= 1 and <= 300 }) return "Xabar matni 1–300 belgi";
                    if (Str(a, "to") is not null && Assignee(a, "to") is null) return "Kimga: owner (yozuv mas'uli) yoki xodim id";
                    break;
                case "send_sms":
                    if (ent is "invoices") return "SMS faqat lid, mijoz, bitim mijozi va qo'ng'iroq raqamiga";
                    if (Str(a, "text") is not { Length: >= 1 and <= 480 }) return "SMS matni 1–480 belgi";
                    break;
                default: return $"Noma'lum amal: {type}";
            }
        }
        return null;
    }

    internal static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v)
        ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Null or JsonValueKind.Undefined => null, _ => v.ToString() } : null;
    internal static string? Assignee(JsonElement a, string key = "assignee") =>
        Str(a, key) is { } s && (s == "owner" || Guid.TryParse(s, out _)) ? s : null;

    public async Task<IResult> List(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'enabled', enabled, 'trigger', trigger, 'conditions', conditions, 'actions', actions,
                     'runCount', run_count, 'lastRunAt', last_run_at, 'createdAt', created_at) order by created_at), '[]'::jsonb)::text from automation_rules
            """, c, tx);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> Save(Guid? id, RuleRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        string trigger; JsonElement conds, acts; string name;
        if (id is { } rid)
        {
            await using var q = new NpgsqlCommand("select name, trigger, conditions::text, actions::text from automation_rules where id = @id for update", c, tx);
            q.Parameters.AddWithValue("id", rid);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return Problem(404, "Qoida topilmadi");
            name = req.Name?.Trim() ?? r.GetString(0); trigger = req.Trigger ?? r.GetString(1);
            conds = req.Conditions ?? JsonDocument.Parse(r.GetString(2)).RootElement; acts = req.Actions ?? JsonDocument.Parse(r.GetString(3)).RootElement;
        }
        else
        {
            name = req.Name?.Trim() ?? ""; trigger = req.Trigger ?? "";
            conds = req.Conditions ?? JsonDocument.Parse("[]").RootElement; acts = req.Actions ?? JsonDocument.Parse("[]").RootElement;
        }
        if (name.Length is < 1 or > 100) return Problem(400, "Qoida nomi 1–100 belgi");
        if (Validate(trigger, conds, acts) is { } err) return Problem(400, err);
        await using (var q = id is null
            ? new NpgsqlCommand("insert into automation_rules(org_id, name, enabled, trigger, conditions, actions, created_by) values (@o, @n, coalesce(@e, true), @t, @c::jsonb, @a::jsonb, @u) returning id", c, tx)
            : new NpgsqlCommand("update automation_rules set name = @n, enabled = coalesce(@e, enabled), trigger = @t, conditions = @c::jsonb, actions = @a::jsonb, updated_at = now() where id = @id returning id", c, tx))
        {
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("n", name); q.Parameters.AddWithValue("t", trigger);
            q.Parameters.AddWithValue("e", NpgsqlTypes.NpgsqlDbType.Boolean, (object?)req.Enabled ?? DBNull.Value);
            q.Parameters.AddWithValue("c", conds.GetRawText()); q.Parameters.AddWithValue("a", acts.GetRawText()); q.Parameters.AddWithValue("u", a.UserId);
            if (id is not null) q.Parameters.AddWithValue("id", id.Value);
            id = (Guid)(await q.ExecuteScalarAsync(ct))!;
        }
        await AuditLog.Append(c, tx, "automation.saved", "automation_rule", id.ToString()!, new { name, trigger, req.Enabled }, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        return Results.Json(new { id }, statusCode: req.Trigger is not null && h.Request.Method == "POST" ? 201 : 200);
    }

    public async Task<IResult> Delete(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("delete from automation_rules where id = @id", c, tx);
        q.Parameters.AddWithValue("id", id);
        if (await q.ExecuteNonQueryAsync(ct) == 0) return Problem(404, "Qoida topilmadi");
        await AuditLog.Append(c, tx, "automation.deleted", "automation_rule", id.ToString(), null, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public async Task<IResult> Runs(Guid? ruleId, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('id', x.id, 'ruleId', x.rule_id, 'rule', (select name from automation_rules r where r.id = x.rule_id),
                     'entity', x.entity, 'entityId', x.entity_id, 'status', x.status, 'message', x.message, 'at', x.created_at) order by x.id desc), '[]'::jsonb)::text
              from (select * from automation_runs where @r::uuid is null or rule_id = @r order by id desc limit 100) x
            """, c, tx);
        q.Parameters.AddWithValue("r", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)ruleId ?? DBNull.Value);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }
}

/// <summary>SMS (Eskiz.uz): korxonaning o'z hisobi. Token ~30 kun yashaydi — xotirada saqlanadi, 401 bo'lsa qayta olinadi.</summary>
public sealed class EskizSms(IHttpClientFactory http, IConfiguration cfg, IServiceProvider sp) : IIntegrationTester
{
    public const string ProviderId = "sms_eskiz";
    public const string HttpClientName = "eskiz";
    public string Provider => ProviderId;
    private string ApiBase => (cfg["Eskiz:ApiBase"] ?? "https://notify.eskiz.uz/api").TrimEnd('/');
    private readonly ConcurrentDictionary<string, (string Token, DateTime Until)> _tokens = new();

    private async Task<(string? Token, string? Error)> Login(string email, string password, bool force, CancellationToken ct)
    {
        var key = email + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(password)))[..16];
        if (!force && _tokens.TryGetValue(key, out var t) && t.Until > DateTime.UtcNow) return (t.Token, null);
        using var client = http.CreateClient(HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(15);
        using var res = await client.PostAsync($"{ApiBase}/auth/login", new MultipartFormDataContent { { new StringContent(email), "email" }, { new StringContent(password), "password" } }, ct);
        if (!res.IsSuccessStatusCode) return (null, res.StatusCode == System.Net.HttpStatusCode.Unauthorized ? "Eskiz: login yoki parol noto'g'ri" : $"Eskiz: {(int)res.StatusCode}");
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var token = doc.RootElement.GetProperty("data").GetProperty("token").GetString();
            if (string.IsNullOrEmpty(token)) return (null, "Eskiz: token olinmadi");
            _tokens[key] = (token, DateTime.UtcNow.AddDays(25));
            return (token, null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return (null, "Eskiz javobi o'qilmadi"); }
    }

    public async Task<string?> Test(IReadOnlyDictionary<string, string> config, IReadOnlyDictionary<string, string> secrets, CancellationToken ct)
    {
        if (!config.TryGetValue("email", out var email) || !secrets.TryGetValue("password", out var pw)) return "Email va parol kiritilmagan";
        try { return (await Login(email, pw, true, ct)).Error; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return "Eskiz'ga ulanib bo'lmadi"; }
    }

    /// <summary>SMS yuborish. Raqam: 998XXXXXXXXX (9 raqamli mahalliy raqamga 998 qo'shiladi). Xato bo'lsa — matn.</summary>
    public async Task<string?> Send(Guid org, Guid user, string phone, string text, CancellationToken ct)
    {
        var conn = await sp.GetRequiredService<IntegrationStore>().Load(org, user, ProviderId, ct);
        if (conn is null || !conn.Value.Config.TryGetValue("email", out var email) || !conn.Value.Secrets.TryGetValue("password", out var pw)) return "SMS (Eskiz) ulanmagan";
        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 9) digits = "998" + digits;
        if (digits.Length != 12 || !digits.StartsWith("998", StringComparison.Ordinal)) return $"SMS faqat O'zbekiston raqamiga: {phone}";
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var (token, err) = await Login(email, pw, attempt > 0, ct);
                if (token is null) return err;
                using var client = http.CreateClient(HttpClientName);
                client.Timeout = TimeSpan.FromSeconds(15);
                using var msg = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/message/sms/send")
                {
                    Content = new MultipartFormDataContent
                    {
                        { new StringContent(digits), "mobile_phone" }, { new StringContent(text), "message" },
                        { new StringContent(conn.Value.Config.GetValueOrDefault("from") is { Length: > 0 } f ? f : "4546"), "from" },
                    },
                };
                msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var res = await client.SendAsync(msg, ct);
                if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized && attempt == 0) continue;
                return res.IsSuccessStatusCode ? null : $"Eskiz: {(int)res.StatusCode} {Trim(await res.Content.ReadAsStringAsync(ct))}";
            }
            return "Eskiz: avtorizatsiya xatosi";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return "Eskiz'ga ulanib bo'lmadi"; }
    }

    private static string Trim(string s) => s.Length > 200 ? s[..200] : s;
}

/// <summary>Hodisalar navbatini o'qib, mos qoidalarni bajaradi. Automation:PollSeconds=0 — o'chiq (testlar RunOnce'ni o'zi chaqiradi).</summary>
public sealed partial class AutomationWorker(IServiceProvider sp, IConfiguration cfg, ILogger<AutomationWorker> log) : BackgroundService
{
    private sealed record Ev(long Id, Guid Org, string Event, string Entity, Guid EntityId, JsonObject Payload);
    private sealed record Rule(Guid Id, string Name, Guid CreatedBy, JsonElement Conditions, JsonElement Actions, int Rr);
    [GeneratedRegex(@"\{(\w+)\}")] private static partial Regex Placeholder();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Automation:PollSeconds", 5);
        if (seconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { while (await RunOnce(stoppingToken) > 0) { } }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Avtomatika navbatini o'qib bo'lmadi"); }
        }
    }

    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var events = new List<Ev>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select * from claim_automation_events(50)", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                events.Add(new(r.GetInt64(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetGuid(4), JsonNode.Parse(r.GetString(5))!.AsObject()));
        foreach (var e in events)
        {
            try { await Process(ds, e, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning(ex, "Avtomatika hodisasi {Id} bajarilmadi", e.Id); continue; } // qayta urinadi (3 martagacha)
            await using var c = await ds.OpenConnectionAsync(ct);
            await using var done = new NpgsqlCommand("select finish_automation_event(@id)", c);
            done.Parameters.AddWithValue("id", e.Id);
            await done.ExecuteNonQueryAsync(ct);
        }
        return events.Count;
    }

    private async Task Process(NpgsqlDataSource ds, Ev e, CancellationToken ct)
    {
        var plans = sp.GetRequiredService<IPlanService>();
        var plan = await plans.Get(e.Org, ct);
        var rules = new List<Rule>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            await using (var s = new NpgsqlCommand("select set_config('app.org_id', @o, true)", c, tx)) { s.Parameters.AddWithValue("o", e.Org.ToString()); await s.ExecuteNonQueryAsync(ct); }
            await using (var q = new NpgsqlCommand("select id, name, created_by, conditions::text, actions::text, coalesce((state->>'rr')::int, 0) from automation_rules where enabled and trigger = @t order by created_at", c, tx))
            {
                q.Parameters.AddWithValue("t", e.Event);
                await using var r = await q.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    rules.Add(new(r.GetGuid(0), r.GetString(1), r.GetGuid(2), JsonDocument.Parse(r.GetString(3)).RootElement, JsonDocument.Parse(r.GetString(4)).RootElement, r.GetInt32(5)));
            }
        }
        foreach (var rule in rules)
        {
            string status = "ok", message;
            if (!plan.Has("automation")) { status = "skipped"; message = "Tarifda avtomatika yo'q"; }
            else if (!Matches(rule.Conditions, e.Payload)) { status = "skipped"; message = "Shart bajarilmadi"; }
            else
            {
                try { message = await Execute(ds, e, rule, plan, ct); }
                catch (Exception ex) when (ex is PostgresException or InvalidOperationException or HttpRequestException)
                { status = "error"; message = ex is PostgresException pe ? pe.MessageText : ex.Message; }
                if (message.StartsWith('!')) { status = "error"; message = message[1..]; }
            }
            var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(e.Org, rule.CreatedBy), ct);
            await using (c) await using (tx)
            {
                await using var q = new NpgsqlCommand("""
                    insert into automation_runs(org_id, rule_id, event_id, entity, entity_id, status, message) values (@o, @r, @e, @en, @id, @s, left(@m, 1000));
                    update automation_rules set run_count = run_count + case when @s = 'ok' then 1 else 0 end, last_run_at = case when @s = 'ok' then now() else last_run_at end where id = @r;
                    """, c, tx);
                q.Parameters.AddWithValue("o", e.Org); q.Parameters.AddWithValue("r", rule.Id); q.Parameters.AddWithValue("e", e.Id);
                q.Parameters.AddWithValue("en", e.Entity); q.Parameters.AddWithValue("id", e.EntityId); q.Parameters.AddWithValue("s", status); q.Parameters.AddWithValue("m", message);
                await q.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
            }
        }
    }

    // ---------- shartlar ----------
    public static bool Matches(JsonElement conditions, JsonObject payload)
    {
        foreach (var c in conditions.EnumerateArray())
        {
            var field = AutomationStore.Str(c, "field")!; var op = AutomationStore.Str(c, "op")!; var want = AutomationStore.Str(c, "value") ?? "";
            var node = payload[field];
            var have = node is null ? null : node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString();
            if (have == "null") have = null;
            bool Num(out decimal a, out decimal b) =>
                decimal.TryParse(have, NumberStyles.Float, CultureInfo.InvariantCulture, out a) & decimal.TryParse(want, NumberStyles.Float, CultureInfo.InvariantCulture, out b);
            var ok = op switch
            {
                "eq" => string.Equals(have, want, StringComparison.OrdinalIgnoreCase),
                "neq" => !string.Equals(have, want, StringComparison.OrdinalIgnoreCase),
                "contains" => have?.Contains(want, StringComparison.OrdinalIgnoreCase) == true,
                "empty" => string.IsNullOrEmpty(have),
                "not_empty" => !string.IsNullOrEmpty(have),
                "gt" => Num(out var a1, out var b1) && a1 > b1,
                "gte" => Num(out var a2, out var b2) && a2 >= b2,
                "lt" => Num(out var a3, out var b3) && a3 < b3,
                "lte" => Num(out var a4, out var b4) && a4 <= b4,
                _ => false,
            };
            if (!ok) return false;
        }
        return true;
    }

    private static string Fill(string template, JsonObject p) => Placeholder().Replace(template, m =>
        p[m.Groups[1].Value] is { } n ? (n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString()) : "");

    /// <summary>Ommaviy kanaldan kelgan yozuvda ham xavfsiz qo'yiladigan maydonlar (hujumchi erkin matn kirita olmaydi).</summary>
    private static readonly HashSet<string> SafePublicFields = ["status", "source", "score", "direction", "ext", "currency", "value", "total", "number"];
    [GeneratedRegex(@"[^\p{L}\p{N} '\-]")] private static partial Regex Unsafe();

    /// <summary>
    /// SMS matni. Yozuv ommaviy kanaldan (sayt formasi, Telegram, qo'ng'iroq) bo'lsa, erkin matnli maydonlar (ism, kompaniya, UTM...)
    /// hujumchi qo'lida: "strip" — qo'yilmaydi (standart), "sanitize" — faqat harf/raqam/bo'shliq, 30 belgigacha, "allow" — o'zgarishsiz.
    /// </summary>
    public static string FillSms(string template, JsonObject p, bool isPublic, string mode)
    {
        if (!isPublic || mode == "allow") return Fill(template, p);
        return Placeholder().Replace(template, m =>
        {
            var key = m.Groups[1].Value;
            if (p[key] is not { } n) return "";
            var v = n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();
            if (SafePublicFields.Contains(key)) return v.Length > 40 ? v[..40] : v;
            if (mode != "sanitize") return "";
            var clean = Unsafe().Replace(v, "").Trim();
            return clean.Length > 30 ? clean[..30] : clean;
        });
    }

    // ---------- amallar ----------
    /// <returns>Bajarilganlar ro'yxati; "!" bilan boshlansa — xato.</returns>
    private async Task<string> Execute(NpgsqlDataSource ds, Ev e, Rule rule, OrgPlan plan, CancellationToken ct)
    {
        var done = new List<string>(); string? error = null;
        var recOwner = Guid.TryParse(e.Payload["owner_user_id"]?.ToString(), out var ro) ? ro : (Guid?)null;
        Guid Who(JsonElement a, string key) => AutomationStore.Assignee(a, key) is { } s && Guid.TryParse(s, out var g) ? g : recOwner ?? rule.CreatedBy;
        var smsQueue = new List<(string Phone, string Text)>();
        // Hujumchi boshqaradigan yozuvlar: ommaviy kanaldan kelgan lid va kiruvchi qo'ng'iroq (raqam va ism tashqaridan)
        var isPublic = e.Entity == "calls" || (e.Entity == "leads" && e.Payload["public_intake"]?.GetValueKind() == JsonValueKind.True);
        var smsSettings = await sp.GetRequiredService<AccessStore>().GetSettings(e.Org, ct);
        var placeholderMode = smsSettings.SmsPublicPlaceholders ?? cfg["Sms:PublicPlaceholders"] ?? "strip";

        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(e.Org, rule.CreatedBy), ct);
        await using (c) await using (tx)
        {
            await using (var s = new NpgsqlCommand("select set_config('app.automation', '1', true)", c, tx)) await s.ExecuteNonQueryAsync(ct);
            // Yozuv hali bormi (o'chirilmagan)
            await using (var q = new NpgsqlCommand($"select 1 from {e.Entity} where id = @id{(e.Entity == "calls" ? "" : " and deleted_at is null")}", c, tx))
            {
                q.Parameters.AddWithValue("id", e.EntityId);
                if (await q.ExecuteScalarAsync(ct) is null) return "Yozuv o'chirilgan";
            }
            foreach (var a in rule.Actions.EnumerateArray())
            {
                switch (AutomationStore.Str(a, "type"))
                {
                    case "create_task":
                        {
                            var assignee = Who(a, "assignee");
                            Guid? customer = e.Entity == "customers" ? e.EntityId : Guid.TryParse(e.Payload["customer_id"]?.ToString(), out var cu) ? cu : null;
                            Guid? deal = e.Entity == "deals" ? e.EntityId : null;
                            var hours = a.TryGetProperty("dueInHours", out var dh) && dh.ValueKind == JsonValueKind.Number ? dh.GetInt32() : 24;
                            await using var q = new NpgsqlCommand("""
                                insert into tasks(org_id, owner_user_id, assignee_user_id, title, description, status, priority, due_date, customer_id, deal_id)
                                select @o, @a, @a, @t, @d, 'TODO', @p, now() + make_interval(hours => @h), @cu, @de
                                 where exists (select 1 from memberships m where m.org_id = @o and m.user_id = @a and m.status = 'active')
                                """, c, tx);
                            q.Parameters.AddWithValue("o", e.Org); q.Parameters.AddWithValue("a", assignee);
                            q.Parameters.AddWithValue("t", Fill(AutomationStore.Str(a, "title")!, e.Payload) is var t && t.Length > 200 ? t[..200] : t);
                            q.Parameters.AddWithValue("d", $"Avtomatika: {rule.Name}" + (e.Entity == "leads" ? $"\nLid: /leads/{e.EntityId}" : ""));
                            q.Parameters.AddWithValue("p", AutomationStore.Str(a, "priority") ?? "MEDIUM"); q.Parameters.AddWithValue("h", hours);
                            q.Parameters.AddWithValue("cu", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)customer ?? DBNull.Value);
                            q.Parameters.AddWithValue("de", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)deal ?? DBNull.Value);
                            done.Add(await q.ExecuteNonQueryAsync(ct) == 1 ? "vazifa yaratildi" : "vazifa: ijrochi korxonada yo'q");
                            break;
                        }
                    case "assign":
                        {
                            var ids = a.GetProperty("userIds").EnumerateArray().Select(x => Guid.Parse(x.GetString()!)).ToArray();
                            // faqat faol a'zolar, navbat bilan
                            await using var m = new NpgsqlCommand("select user_id from memberships where org_id = @o and status = 'active' and user_id = any(@ids)", c, tx);
                            m.Parameters.AddWithValue("o", e.Org); m.Parameters.AddWithValue("ids", ids);
                            var active = new HashSet<Guid>();
                            await using (var r = await m.ExecuteReaderAsync(ct)) while (await r.ReadAsync(ct)) active.Add(r.GetGuid(0));
                            var pool = ids.Where(active.Contains).ToArray();
                            if (pool.Length == 0) { done.Add("taqsimlash: faol xodim yo'q"); break; }
                            var pick = pool[rule.Rr % pool.Length];
                            await using var u = new NpgsqlCommand($"""
                                update {e.Entity} set owner_user_id = @u, team_id = (select team_id from memberships where org_id = @o and user_id = @u),
                                       row_version = row_version + 1, updated_at = now() where id = @id;
                                update automation_rules set state = jsonb_set(state, array['rr'], to_jsonb(@n)) where id = @r;
                                """, c, tx);
                            u.Parameters.AddWithValue("u", pick); u.Parameters.AddWithValue("o", e.Org); u.Parameters.AddWithValue("id", e.EntityId);
                            u.Parameters.AddWithValue("n", rule.Rr + 1); u.Parameters.AddWithValue("r", rule.Id);
                            await u.ExecuteNonQueryAsync(ct);
                            recOwner = pick; e.Payload["owner_user_id"] = pick.ToString();
                            done.Add("mas'ul tayinlandi");
                            break;
                        }
                    case "set_status":
                        {
                            await using var u = new NpgsqlCommand($"update {e.Entity} set status = @s, row_version = row_version + 1, updated_at = now() where id = @id", c, tx);
                            u.Parameters.AddWithValue("s", AutomationStore.Str(a, "value")!); u.Parameters.AddWithValue("id", e.EntityId);
                            await u.ExecuteNonQueryAsync(ct);
                            done.Add("holat o'zgardi");
                            break;
                        }
                    case "notify":
                        {
                            await using var q = new NpgsqlCommand("select automation_notify(@u, @t, @en, @id)", c, tx);
                            q.Parameters.AddWithValue("u", Who(a, "to")); q.Parameters.AddWithValue("t", Fill(AutomationStore.Str(a, "text")!, e.Payload));
                            q.Parameters.AddWithValue("en", e.Entity); q.Parameters.AddWithValue("id", e.EntityId);
                            await q.ExecuteNonQueryAsync(ct);
                            done.Add("xabar yuborildi");
                            break;
                        }
                    case "send_sms":
                        {
                            if (!plan.Has("sms")) { error = "Tarifda SMS yo'q"; break; }
                            var phone = e.Entity switch
                            {
                                "calls" => e.Payload["client_number"]?.ToString(),
                                "deals" => await Scalar(c, tx, "select phone from customers where id = (select customer_id from deals where id = @id)", e.EntityId, ct),
                                _ => e.Payload["phone"]?.ToString(),
                            };
                            if (string.IsNullOrWhiteSpace(phone)) { done.Add("SMS: raqam yo'q"); break; }
                            smsQueue.Add((phone, FillSms(AutomationStore.Str(a, "text")!, e.Payload, isPublic, placeholderMode)));
                            break;
                        }
                }
            }
            await tx.CommitAsync(ct);
        }
        // Tashqi xizmat tranzaksiyadan keyin (sekin SMS bazani band qilmaydi)
        foreach (var (phone, text) in smsQueue)
        {
            var orgLimit = smsSettings.SmsDailyLimit ?? cfg.GetValue("Sms:DailyLimitPerOrg", 500);
            var numberLimit = smsSettings.SmsDailyLimitPerNumber ?? cfg.GetValue("Sms:DailyLimitPerNumber", 3);
            var (slot, why) = await ReserveSms(ds, e.Org, rule, phone, orgLimit, numberLimit, ct);
            if (slot is null) { if (why!.StartsWith('!')) error = why[1..]; else done.Add(why); continue; }
            var err = await sp.GetRequiredService<EskizSms>().Send(e.Org, rule.CreatedBy, phone, text, ct);
            if (err is null) { done.Add("SMS yuborildi"); continue; }
            error = err;
            await ReleaseSms(ds, e.Org, rule, slot.Value, ct); // yuborilmagan SMS chegaraga kirmaydi
        }
        return error is null ? string.Join("; ", done) : "!" + string.Join("; ", done.Append(error));
    }

    /// <summary>
    /// Kunlik SMS chegarasi (SMS-pumping himoyasi): korxona bo'yicha va bitta raqamga. Joy band qilinadi (yuborilmasa qaytariladi).
    /// Raqam chegarasi — o'tkazib yuboriladi (yozuv xatosi emas), korxona chegarasi — xato sifatida jurnalga.
    /// </summary>
    private static async Task<(long? Id, string? Why)> ReserveSms(NpgsqlDataSource ds, Guid org, Rule rule, string phone, int orgLimit, int numberLimit, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, rule.CreatedBy), ct);
        await using var _ = c; await using var __ = tx;
        // Bir korxonaning parallel yuborishlari navbat bilan sanaladi
        await using (var l = new NpgsqlCommand("select pg_advisory_xact_lock(hashtextextended('sms:' || @o::text, 0))", c, tx))
        { l.Parameters.AddWithValue("o", org); await l.ExecuteNonQueryAsync(ct); }
        long orgCount, numCount;
        await using (var q = new NpgsqlCommand("""
            select count(*), count(*) filter (where phone_key = phone_key(@p)) from sms_sends where sent_at > now() - interval '1 day'
            """, c, tx))
        {
            q.Parameters.AddWithValue("p", phone);
            await using var r = await q.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct); orgCount = r.GetInt64(0); numCount = r.GetInt64(1);
        }
        if (orgCount >= orgLimit) return (null, $"!SMS kunlik chegarasi ({orgLimit}) tugadi");
        if (numCount >= numberLimit) return (null, $"SMS: bu raqamga kunlik chegara ({numberLimit}) tugadi");
        await using var ins = new NpgsqlCommand("insert into sms_sends(org_id, phone_key, rule_id) values (@o, coalesce(phone_key(@p), @p), @r) returning id", c, tx);
        ins.Parameters.AddWithValue("o", org); ins.Parameters.AddWithValue("p", phone); ins.Parameters.AddWithValue("r", rule.Id);
        var id = (long)(await ins.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        return (id, null);
    }

    private static async Task ReleaseSms(NpgsqlDataSource ds, Guid org, Rule rule, long id, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, rule.CreatedBy), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("delete from sms_sends where id = @id", c, tx);
        q.Parameters.AddWithValue("id", id);
        await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task<string?> Scalar(NpgsqlConnection c, NpgsqlTransaction tx, string sql, Guid id, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand(sql, c, tx);
        q.Parameters.AddWithValue("id", id);
        return await q.ExecuteScalarAsync(ct) as string;
    }
}

/// <summary>Bildirishnomalarni xodimning Telegram'iga (korxona boti orqali) yuboradi. Notifications:PollSeconds=0 — o'chiq.</summary>
public sealed class TelegramNotifier(IServiceProvider sp, IConfiguration cfg, ILogger<TelegramNotifier> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Notifications:PollSeconds", 15);
        if (seconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Telegram bildirishnomalari yuborilmadi"); }
        }
    }

    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var items = new List<(Guid Id, Guid Org, Guid Owner, long Chat, string Kind, string Entity, Guid EntityId, string? Title, string? Actor)>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select * from claim_notification_telegram(30)", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                items.Add((r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetGuid(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8)));
        var baseUrl = (cfg["Auth:AppBaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        var tokens = new Dictionary<Guid, string?>();
        var bot = sp.GetRequiredService<TelegramBot>();
        var sent = 0;
        foreach (var n in items)
        {
            if (!tokens.TryGetValue(n.Org, out var token))
            {
                var conn = await sp.GetRequiredService<IntegrationStore>().Load(n.Org, n.Owner, TelegramBot.ProviderId, ct);
                tokens[n.Org] = token = conn?.Secrets.GetValueOrDefault("botToken");
            }
            if (token is null) continue;
            var what = n.Kind switch { "task_assigned" => "📌 Sizga vazifa tayinlandi", "automation" => "🔔 Eslatma", _ => "👤 Siz mas'ul etib tayinlandingiz" };
            var link = n.Entity switch
            {
                "tasks" or "calls" => $"{baseUrl}/{n.Entity}",
                "invoices" => $"{baseUrl}/sales",
                _ => $"{baseUrl}/{n.Entity}/{n.EntityId}",
            };
            var err = await bot.SendText(token, n.Chat, $"{what}: {n.Title}\n{(n.Actor is null ? "" : $"Tayinlagan: {n.Actor}\n")}{link}", ct);
            if (err is not null) { log.LogInformation("Telegram bildirishnomasi yuborilmadi: {Err}", err); continue; }
            await using var c = await ds.OpenConnectionAsync(ct);
            await using var done = new NpgsqlCommand("select mark_notification_tg(@id)", c);
            done.Parameters.AddWithValue("id", n.Id);
            await done.ExecuteNonQueryAsync(ct);
            sent++;
        }
        return sent;
    }
}

/// <summary>Xodimning shaxsiy Telegram bog'lanishi (bildirishnomalar uchun).</summary>
public sealed class UserTelegramStore(NpgsqlDataSource ds, IServiceProvider sp)
{
    public async Task<IResult> Status(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select jsonb_build_object('botEnabled', exists(select 1 from integrations where provider = 'telegram_bot' and enabled),
                   'linked', exists(select 1 from user_telegram where user_id = @u), 'username', (select username from user_telegram where user_id = @u))::text
            """, c, tx);
        q.Parameters.AddWithValue("u", a.UserId);
        return Results.Content((string)(await q.ExecuteScalarAsync(ct))!, "application/json");
    }

    public async Task<IResult> Link(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var conn = await sp.GetRequiredService<IntegrationStore>().Load(a.OrgId, a.UserId, TelegramBot.ProviderId, ct);
        if (conn is null || !conn.Value.Secrets.TryGetValue("botToken", out var token))
            return Results.Json(new { title = "Korxonada Telegram bot ulanmagan (Integratsiyalar → Telegram bot)", status = 409, code = "no_bot" }, statusCode: 409);
        var username = await sp.GetRequiredService<TelegramBot>().Username(token, ct);
        if (username is null) return Results.Json(new { title = "Bot javob bermadi — tokenni tekshiring", status = 502, code = "bot_failed" }, statusCode: 502);
        var code = LeadSourceStore.TokenBase64(18);
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using (c) await using (tx)
        {
            await using var q = new NpgsqlCommand("""
                delete from telegram_link_codes where user_id = @u or expires_at < now();
                insert into telegram_link_codes(code, org_id, user_id, expires_at) values (@c, @o, @u, now() + interval '15 minutes');
                """, c, tx);
            q.Parameters.AddWithValue("c", code); q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("u", a.UserId);
            await q.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        return Results.Ok(new { url = $"https://t.me/{username}?start=link_{code}", bot = username });
    }

    public async Task<IResult> Unlink(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("delete from user_telegram where user_id = @u", c, tx);
        q.Parameters.AddWithValue("u", a.UserId);
        await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}

public static class AutomationEndpoints
{
    public static IServiceCollection AddAutomation(this IServiceCollection s)
    {
        s.AddSingleton<AutomationStore>();
        s.AddSingleton<AutomationWorker>();
        s.AddHostedService(sp => sp.GetRequiredService<AutomationWorker>());
        s.AddSingleton<TelegramNotifier>();
        s.AddHostedService(sp => sp.GetRequiredService<TelegramNotifier>());
        s.AddSingleton<UserTelegramStore>();
        s.AddSingleton<EskizSms>();
        s.AddSingleton<IIntegrationTester>(sp => sp.GetRequiredService<EskizSms>());
        s.AddHttpClient(EskizSms.HttpClientName);
        return s;
    }

    public static void MapAutomation(this IEndpointRouteBuilder api)
    {
        const string manage = "automation.manage";
        api.MapGet("/automation/meta", (AutomationStore s) => s.Meta()).RequirePermission(manage);
        api.MapGet("/automation/rules", (HttpContext h, AutomationStore s, CancellationToken ct) => s.List(h, ct)).RequirePermission(manage);
        api.MapPost("/automation/rules", (RuleRequest r, HttpContext h, AutomationStore s, CancellationToken ct) => s.Save(null, r, h, ct)).RequirePermission(manage).RequireFeature("automation");
        api.MapPatch("/automation/rules/{id:guid}", (Guid id, RuleRequest r, HttpContext h, AutomationStore s, CancellationToken ct) => s.Save(id, r, h, ct)).RequirePermission(manage).RequireFeature("automation");
        api.MapDelete("/automation/rules/{id:guid}", (Guid id, HttpContext h, AutomationStore s, CancellationToken ct) => s.Delete(id, h, ct)).RequirePermission(manage);
        api.MapGet("/automation/runs", (Guid? ruleId, HttpContext h, AutomationStore s, CancellationToken ct) => s.Runs(ruleId, h, ct)).RequirePermission(manage);
        api.MapGet("/me/telegram", (HttpContext h, UserTelegramStore s, CancellationToken ct) => s.Status(h, ct)).RequireMember();
        api.MapPost("/me/telegram/link", (HttpContext h, UserTelegramStore s, CancellationToken ct) => s.Link(h, ct)).RequireMember();
        api.MapDelete("/me/telegram", (HttpContext h, UserTelegramStore s, CancellationToken ct) => s.Unlink(h, ct)).RequireMember();
    }
}

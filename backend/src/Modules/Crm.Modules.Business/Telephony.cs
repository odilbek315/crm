using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

public sealed record ExtensionRequest(string? Ext);
public sealed record OriginateRequest(string Number);

/// <summary>ATS'dan keladigan hodisa (umumiy format). Turli ATS nomlari moslashtiriladi.</summary>
public sealed record PbxEvent(string Event, string CallId, string Direction, string? From, string? To, string? Ext,
    int? Duration, int? Talk, string? RecordingUrl, DateTimeOffset At, string? Note = null);

/// <summary>
/// IP telefoniya, 1-bosqich. ATS (3CX, Asterisk, bulutli ATS) qo'ng'iroq hodisalarini webhook orqali yuboradi:
/// POST {base}/api/v1/public/pbx/{hook} — JSON: event (ringing|answered|ended|missed), callId, direction (in|out), from, to, ext,
/// duration, talk, recordingUrl, timestamp. Qo'ng'iroq jurnali yuritiladi, mijoz/lid raqam bo'yicha topiladi, notanish kiruvchi
/// raqamdan lid yaratiladi, javobsiz qo'ng'iroq operatorga vazifa bo'ladi, tugagan qo'ng'iroq mijoz/lid tarixiga yoziladi.
/// </summary>
public sealed class TelephonyStore(NpgsqlDataSource ds, IConfiguration cfg, IPlanService plans, IServiceProvider sp, IHttpClientFactory http)
{
    private IPlanService Plans => plans;
    internal IConfiguration Cfg => cfg;
    public const string ProviderId = "pbx";
    public const string HttpClientName = "pbx";
    private IntegrationStore Integrations => sp.GetRequiredService<IntegrationStore>();
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Json(string json, int status = 200) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, status);
    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(Guid org, Guid user, CancellationToken ct) => OrgScopedConnection.OpenAsync(ds, new TenantContext(org, user), ct);
    private static bool Flag(IReadOnlyDictionary<string, string> cfg, string key) => !cfg.TryGetValue(key, out var v) || v is not ("false" or "off" or "0");

    // ---------- hodisani o'qish ----------
    public static PbxEvent? Parse(IReadOnlyDictionary<string, string?> v)
    {
        string? S(params string[] keys) { foreach (var k in keys) if (v.TryGetValue(k, out var x) && !string.IsNullOrWhiteSpace(x)) return x.Trim(); return null; }
        int? I(params string[] keys) => S(keys) is { } x && int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 86400 ? n : null;
        var ev = S("event", "type", "state", "status")?.ToLowerInvariant().Replace("call.", "", StringComparison.Ordinal) switch
        {
            "ringing" or "ring" or "incoming" or "start" or "started" or "new" or "dial" => "ringing",
            "answered" or "answer" or "connected" or "talking" or "up" => "answered",
            "ended" or "end" or "hangup" or "completed" or "finished" or "disconnected" => "ended",
            "missed" or "noanswer" or "no_answer" or "busy" or "cancel" or "cancelled" => "missed",
            "recording" or "record" or "recorded" => "recording",
            _ => null,
        };
        var id = S("callId", "call_id", "uniqueid", "linkedid", "id");
        var dir = S("direction", "dir")?.ToLowerInvariant() switch
        {
            "in" or "inbound" or "incoming" => "in",
            "out" or "outbound" or "outgoing" => "out",
            _ => null,
        };
        if (ev is null || id is null || id.Length > 200 || dir is null) return null;
        static string? Num(string? n) => n is null ? null : n.Length > 40 ? n[..40] : n;
        var rec = SafeRecordingUrl(S("recordingUrl", "recording_url", "recording"));
        var at = S("timestamp", "time", "at") is { } ts && DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            && Math.Abs((t - DateTimeOffset.UtcNow).TotalDays) < 2 ? t : DateTimeOffset.UtcNow;
        return new PbxEvent(ev, id, dir, Num(S("from", "caller", "callerid", "src")), Num(S("to", "callee", "called", "dst")),
            S("ext", "extension", "agent", "operator") is { Length: <= 20 } e ? e : null, I("duration", "billsec_total"), I("talk", "billsec", "talkTime"), rec, at);
    }

    /// <summary>ATS'dan kelgan yozuv havolasi: faqat mutlaq http/https (javascript:, data:, file: va h.k. — XSS/lokal fayl), 1000 belgigacha.</summary>
    public static string? SafeRecordingUrl(string? raw)
    {
        var rec = raw?.Trim();
        if (string.IsNullOrEmpty(rec) || rec.Length > 1000) return null;
        return Uri.TryCreate(rec, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && !string.IsNullOrEmpty(u.Host) ? rec : null;
    }

    // ---------- ommaviy webhook ----------
    private sealed record HookAuth(Guid Org, Guid Owner, IReadOnlyDictionary<string, string> Config);

    /// <summary>Ommaviy ATS so'rovi: maxfiy manzil (hook), ixtiyoriy IP ro'yxati va token, tarif. Xato bo'lsa — javob, aks holda korxona.</summary>
    /// <param name="requireToken">3CX lookup/journal: mijozlar ma'lumoti qaytariladi/yoziladi, shuning uchun token majburiy (sozlanmagan bo'lsa — 401).</param>
    private static async Task<(HookAuth? Ok, IResult? Error)> Authorize(string hook, HttpContext h, NpgsqlDataSource ds, TelephonyStore store, CancellationToken ct, bool requireToken = false)
    {
        if (hook.Length is < 20 or > 64) return (null, Results.NotFound());
        Guid org, owner;
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select org_id, owner_user_id, enabled from integration_hook_lookup(@p, @h)", c))
        {
            q.Parameters.AddWithValue("p", ProviderId); q.Parameters.AddWithValue("h", hook);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct) || r.IsDBNull(1) || !r.GetBoolean(2)) return (null, Results.NotFound());
            org = r.GetGuid(0); owner = r.GetGuid(1);
        }
        var conn = await store.Integrations.Load(org, owner, ProviderId, ct);
        if (conn is null) return (null, Results.NotFound());
        var (config, secrets) = conn.Value;
        // Ixtiyoriy himoya: IP ro'yxati va maxfiy token (X-Crm-Token sarlavhasi yoki ?token=)
        if (config.TryGetValue("allowedIps", out var ips) && !string.IsNullOrWhiteSpace(ips))
        {
            var remote = h.Connection.RemoteIpAddress is { } ra && ra.IsIPv4MappedToIPv6 ? ra.MapToIPv4() : h.Connection.RemoteIpAddress;
            var allowed = ips.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(x => IPAddress.TryParse(x, out var a) ? a : null).Where(x => x is not null);
            if (remote is null || !allowed.Any(a => a!.Equals(remote))) return (null, Results.StatusCode(403));
        }
        var hasToken = secrets.TryGetValue("webhookToken", out var token) && token.Length > 0;
        if (requireToken && !hasToken) return (null, Results.Json(new { title = "ATS tokeni sozlanmagan: 3CX shablonini qayta yuklab oling", status = 401, code = "token_required" }, statusCode: 401));
        if (hasToken)
        {
            var given = h.Request.Headers["X-Crm-Token"].ToString();
            if (given.Length == 0) given = h.Request.Query["token"].ToString();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(token!))) return (null, Results.Unauthorized());
        }
        if (await store.Plans.RequireFeature(org, "telephony", ct) is { } block) return (null, block.ToResult());
        return (new HookAuth(org, owner, config), null);
    }

    public static async Task<IResult> Webhook(string hook, HttpContext h, NpgsqlDataSource ds, TelephonyStore store, CancellationToken ct)
    {
        var (auth, err) = await Authorize(hook, h, ds, store, ct);
        if (auth is null) return err!;
        var (org, owner, config) = (auth.Org, auth.Owner, auth.Config);

        var (v, bad) = await ReadFields(h, ct);
        if (v is null) return bad!;
        var ev = Parse(v);
        if (ev is null) return Problem(400, "event, callId va direction (in|out) majburiy");
        var id = await store.Apply(org, owner, ev, config, ct);
        return Results.Ok(new { ok = true, id });
    }

    /// <summary>So'rov maydonlari: JSON obyekt yoki forma, ustiga query (token'dan tashqari). Ko'pi bilan 50 ta.</summary>
    private static async Task<(Dictionary<string, string?>? Fields, IResult? Error)> ReadFields(HttpContext h, CancellationToken ct)
    {
        var v = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (h.Request.HasFormContentType) foreach (var (k, val) in await h.Request.ReadFormAsync(ct)) v[k] = val.ToString();
            else
            {
                using var doc = await JsonDocument.ParseAsync(h.Request.Body, cancellationToken: ct);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, Results.BadRequest());
                foreach (var p in doc.RootElement.EnumerateObject())
                    v[p.Name] = p.Value.ValueKind switch { JsonValueKind.String => p.Value.GetString(), JsonValueKind.Null => null, _ => p.Value.ToString() };
            }
            foreach (var (k, val) in h.Request.Query) if (k != "token") v.TryAdd(k, val.ToString());
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or BadHttpRequestException) { return (null, Problem(400, "So'rov o'qilmadi")); }
        if (v.Count > 50) return (null, Problem(400, "Maydonlar juda ko'p"));
        return (v, null);
    }

    // ---------- 3CX: CRM shabloni (kontakt qidirish + qo'ng'iroq jurnali) ----------
    // 3CX o'zi qo'ng'iroq paytida raqam bo'yicha kontaktni so'raydi (oynasida ko'rsatadi va kartaga havola beradi),
    // qo'ng'iroq tugagach "ReportCall" bilan natijani yuboradi. Shablon (XML) korxonaning maxfiy manzili bilan generatsiya qilinadi.

    /// <summary>GET {hook}/3cx/lookup?number= — raqam bo'yicha mijoz/lid (5 tagacha). 3CX talabi: qidirilgan raqam qaytarilishi shart.</summary>
    public static async Task<IResult> ThreeCxLookup(string hook, string? number, HttpContext h, [Microsoft.AspNetCore.Mvc.FromServices] NpgsqlDataSource ds, [Microsoft.AspNetCore.Mvc.FromServices] TelephonyStore store, CancellationToken ct)
    {
        var (auth, err) = await Authorize(hook, h, ds, store, ct, requireToken: true);
        if (auth is null) return err!;
        number = number?.Trim();
        if (string.IsNullOrEmpty(number) || number.Length > 40 || number.Count(char.IsDigit) < 5) return Results.Ok(new { contacts = Array.Empty<object>() });
        var app = (store.Cfg["Auth:AppBaseUrl"] ?? "").TrimEnd('/');
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(auth.Org, auth.Owner), ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            (select 'customer' as kind, id, name, company, email::text from customers
              where deleted_at is null and phone_key(phone) = phone_key(@n) order by updated_at desc limit 5)
            union all
            (select 'lead', id, name, company, email::text from leads
              where deleted_at is null and phone_key(phone) = phone_key(@n) order by updated_at desc limit 5)
            limit 5
            """, c, tx);
        q.Parameters.AddWithValue("n", number);
        var list = new List<object>();
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var kind = r.GetString(0); var id = r.GetGuid(1);
                list.Add(new
                {
                    id,
                    type = kind,
                    firstName = r.GetString(2),
                    lastName = "",
                    company = r.IsDBNull(3) ? "" : r.GetString(3),
                    email = r.IsDBNull(4) ? "" : r.GetString(4),
                    phone = number,
                    url = $"{app}/{(kind == "customer" ? "customers" : "leads")}/{id}",
                });
            }
        return Results.Ok(new { contacts = list });
    }

    /// <summary>POST {hook}/3cx/journal — 3CX "ReportCall": tugagan qo'ng'iroq umumiy hodisalarga aylantiriladi (qayta yuborilsa takrorlanmaydi).</summary>
    public static async Task<IResult> ThreeCxJournal(string hook, HttpContext h, [Microsoft.AspNetCore.Mvc.FromServices] NpgsqlDataSource ds, [Microsoft.AspNetCore.Mvc.FromServices] TelephonyStore store, CancellationToken ct)
    {
        var (auth, err) = await Authorize(hook, h, ds, store, ct, requireToken: true);
        if (auth is null) return err!;
        var (v, bad) = await ReadFields(h, ct);
        if (v is null) return bad!;
        var e = ParseThreeCx(v);
        if (e is null) return Problem(400, "callType, number va callDirection majburiy");
        Guid id = Guid.Empty;
        foreach (var ev in e) id = await store.Apply(auth.Org, auth.Owner, ev, auth.Config, ct);
        return Results.Ok(new { ok = true, id });
    }

    /// <summary>3CX ReportCall maydonlari → ringing [+ answered] + ended/missed. Vaqtlar UTC millisekundda.</summary>
    public static PbxEvent[]? ParseThreeCx(IReadOnlyDictionary<string, string?> v)
    {
        string? S(string k) => v.TryGetValue(k, out var x) && !string.IsNullOrWhiteSpace(x) ? x.Trim() : null;
        DateTimeOffset? Ms(string k) => S(k) is { } x && long.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms > 0
            && DateTimeOffset.FromUnixTimeMilliseconds(ms) is var t && Math.Abs((t - DateTimeOffset.UtcNow).TotalDays) < 7 ? t : null;
        var type = S("callType")?.ToLowerInvariant();
        var number = S("number");
        var dir = S("callDirection")?.ToLowerInvariant() switch { "inbound" => "in", "outbound" => "out", _ => null };
        if (type is not ("inbound" or "outbound" or "missed" or "notanswered") || number is null || number.Length > 40 || dir is null) return null;
        var agent = S("agent") is { Length: <= 20 } a ? a : null;
        var start = Ms("startUtcMs");
        var established = Ms("establishedUtcMs");
        var end = Ms("endUtcMs") ?? DateTimeOffset.UtcNow;
        int? dur = null;
        if (S("duration") is { } d && TimeSpan.TryParse(d, CultureInfo.InvariantCulture, out var ts) && ts.TotalSeconds is >= 0 and <= 86400) dur = (int)ts.TotalSeconds;
        start ??= dur is { } ds2 ? end.AddSeconds(-ds2) : end;
        var answered = type is "inbound" or "outbound";
        int? talk = answered ? (established is { } es ? (int)Math.Clamp((end - es).TotalSeconds, 0, 86400) : dur ?? 0) : 0;
        var rec = SafeRecordingUrl(S("recordingUrl"));
        var note = S("summary") is { } sm ? "Xulosa (3CX): " + (sm.Length > 2000 ? sm[..2000] + "…" : sm) : null;
        var callId = $"3cx:{start.Value.ToUnixTimeMilliseconds()}:{agent}:{number}";
        string? from = dir == "in" ? number : agent, to = dir == "in" ? agent : number;
        var total = (int)Math.Clamp((end - start.Value).TotalSeconds, 0, 86400);
        var list = new List<PbxEvent> { new("ringing", callId, dir, from, to, agent, null, null, null, start.Value) };
        if (answered) list.Add(new("answered", callId, dir, from, to, agent, null, null, null, established ?? start.Value));
        list.Add(new(type == "missed" ? "missed" : "ended", callId, dir, from, to, agent, total, talk, rec, end, note));
        return [.. list];
    }

    /// <summary>3CX uchun tayyor CRM shabloni (XML): korxonaning maxfiy manzillari bilan. 3CX → Integrations → CRM → "Add" orqali yuklanadi.</summary>
    public async Task<IResult> ThreeCxTemplate(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (await plans.RequireFeature(a.OrgId, "telephony", ct) is { } block) return block.ToResult();
        var conn = await Integrations.Load(a.OrgId, a.UserId, ProviderId, ct);
        string? hook;
        string rawToken;
        {
            var (c, tx) = await Open(a.OrgId, a.UserId, ct);
            await using var _ = c; await using var __ = tx;
            await using var q = new NpgsqlCommand("update integrations set hook_id = coalesce(hook_id, @h) where provider = @p and enabled returning hook_id", c, tx);
            q.Parameters.AddWithValue("h", LeadSourceStore.TokenBase64(24)); q.Parameters.AddWithValue("p", ProviderId);
            hook = await q.ExecuteScalarAsync(ct) as string;
            if (hook is null || conn is null) return Problem(404, "Avval IP telefoniya ulanishini saqlang va yoqing");
            // 3CX so'rovlari token talab qiladi: hali yo'q bo'lsa — yaratib saqlanadi (shablonga qo'shiladi)
            if (!conn.Value.Secrets.TryGetValue("webhookToken", out var existing) || existing.Length == 0)
            {
                rawToken = LeadSourceStore.TokenBase64(24);
                await Integrations.SetSecret(c, tx, a.OrgId, ProviderId, "webhookToken", rawToken, ct);
            }
            else rawToken = existing;
            await AuditLog.Append(c, tx, "integration.pbx_3cx_template", "integration", ProviderId, null, h.Connection.RemoteIpAddress?.ToString(), ct);
            await tx.CommitAsync(ct);
        }
        var baseUrl = (cfg["Telephony:WebhookBaseUrl"]?.TrimEnd('/') ?? cfg["Public:ApiBaseUrl"]?.TrimEnd('/') ?? $"{h.Request.Scheme}://{h.Request.Host}")
                      + $"{PublicLeadEndpoints.PublicPrefix}/pbx/{hook}/3cx";
        var xml = ThreeCxTemplateXml(baseUrl, Uri.EscapeDataString(rawToken));
        return Results.File(Encoding.UTF8.GetBytes(xml), "application/xml", "crm-3cx-template.xml");
    }

    public static string ThreeCxTemplateXml(string baseUrl, string? token)
    {
        static System.Xml.Linq.XElement El(string name, params object[] content) => new(name, content);
        static System.Xml.Linq.XAttribute At(string name, object value) => new(name, value);
        var tq = token is null ? "" : $"token={token}&";
        static System.Xml.Linq.XElement Var(string name, string path) => El("Variable", At("Name", name), At("Path", path));
        static System.Xml.Linq.XElement Out(string type, string value) => El("Output", At("Type", type), At("Passes", 1), At("Value", value));
        static System.Xml.Linq.XElement Val(string key, string value) => El("Value", At("Key", key), At("Passes", 1), At("Type", "String"), value);
        var doc = new System.Xml.Linq.XDocument(new System.Xml.Linq.XDeclaration("1.0", "utf-8", null),
            El("Crm", At("Country", "UZ"), At("Name", "B2B CRM"), At("Version", 1), At("SupportsEmojis", true),
                El("Number", At("Prefix", "AsIs"), At("MaxLength", "[MaxLength]")),
                El("Connection", At("MaxConcurrentRequests", 8)),
                El("Parameters"),
                El("Authentication", At("Type", "No")),
                El("Scenarios",
                    El("Scenario", At("Id", ""), At("Type", "REST"),
                        El("Request", At("SkipIf", ""), At("Url", $"{baseUrl}/lookup?{tq}number=[[Number].Replace(\"+\",\"%2B\")]"),
                            At("MessagePasses", 0), At("RequestEncoding", "UrlEncoded"), At("RequestType", "Get"), At("ResponseType", "Json")),
                        El("Rules", El("Rule", At("Type", "Any"), "contacts.id")),
                        El("Variables",
                            Var("ContactID", "contacts.id"), Var("ContactType", "contacts.type"), Var("FirstName", "contacts.firstName"),
                            Var("LastName", "contacts.lastName"), Var("CompanyName", "contacts.company"), Var("Email", "contacts.email"),
                            Var("Phone", "contacts.phone"), Var("ContactUrl", "contacts.url")),
                        El("Outputs", At("AllowEmpty", false),
                            Out("ContactUrl", "[ContactUrl]"), Out("FirstName", "[FirstName]"), Out("LastName", "[LastName]"),
                            Out("CompanyName", "[CompanyName]"), Out("Email", "[Email]"), Out("PhoneBusiness", "[Phone]"),
                            Out("EntityId", "[ContactID]"), Out("EntityType", "[ContactType]"))),
                    El("Scenario", At("Id", "ReportCall"), At("Type", "REST"),
                        El("Request", At("SkipIf", ""), At("Url", $"{baseUrl}/journal{(token is null ? "" : "?token=" + token)}"), At("MessagePasses", 0),
                            At("RequestContentType", "application/json"), At("RequestEncoding", "Json"), At("RequestType", "Post"), At("ResponseType", "Json"),
                            El("PostValues",
                                Val("callType", "[CallType]"), Val("number", "[Number]"), Val("callDirection", "[CallDirection]"),
                                Val("agent", "[Agent]"), Val("duration", "[Duration]"), Val("startUtcMs", "[CallStartTimeUTCMillis]"),
                                Val("establishedUtcMs", "[CallEstablishedTimeUTCMillis]"), Val("endUtcMs", "[CallEndTimeUTCMillis]"),
                                Val("entityId", "[EntityId]"), Val("entityType", "[EntityType]"), Val("recordingUrl", "[RecordingUrl]"),
                                Val("summary", "[Summary]")))))));
        var sb = new StringBuilder();
        using (var w = System.Xml.XmlWriter.Create(sb, new System.Xml.XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 })) doc.Save(w);
        return sb.ToString();
    }

    /// <summary>Hodisani qo'llash (idempotent: bir xil hodisa qayta kelsa vazifa/tarix takrorlanmaydi).</summary>
    public async Task<Guid> Apply(Guid org, Guid owner, PbxEvent e, IReadOnlyDictionary<string, string> config, CancellationToken ct)
    {
        var (c, tx) = await Open(org, owner, ct);
        await using var _ = c; await using var __ = tx;
        var client = e.Direction == "in" ? e.From : e.To;

        Guid? user = null;
        if (e.Ext is not null)
        {
            await using var q = new NpgsqlCommand("select user_id from pbx_extensions where ext = @e", c, tx);
            q.Parameters.AddWithValue("e", e.Ext);
            user = await q.ExecuteScalarAsync(ct) as Guid?;
        }

        Guid id; DateTime started; DateTime? answered; Guid? customer, lead, task, activity; Guid? callOwner;
        Guid? prevUser = null;
        await using (var q = new NpgsqlCommand("select id, started_at, answered_at, customer_id, lead_id, task_id, activity_id, owner_user_id, client_number, user_id from calls where external_id = @x for update", c, tx))
        {
            q.Parameters.AddWithValue("x", e.CallId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                id = r.GetGuid(0); started = r.GetDateTime(1); answered = r.IsDBNull(2) ? null : r.GetDateTime(2);
                customer = r.IsDBNull(3) ? null : r.GetGuid(3); lead = r.IsDBNull(4) ? null : r.GetGuid(4);
                task = r.IsDBNull(5) ? null : r.GetGuid(5); activity = r.IsDBNull(6) ? null : r.GetGuid(6); callOwner = r.IsDBNull(7) ? null : r.GetGuid(7);
                if (!r.IsDBNull(8)) client = r.GetString(8); // keyingi hodisalarda raqam kelmasligi mumkin
                prevUser = r.IsDBNull(9) ? null : r.GetGuid(9);
            }
            else { id = Guid.Empty; started = e.At.UtcDateTime; answered = null; customer = lead = task = activity = callOwner = null; }
        }

        if (id == Guid.Empty)
        {
            // Yangi qo'ng'iroq: raqam bo'yicha mijoz, bo'lmasa lid; notanish kiruvchi raqam — yangi lid
            Guid? matchOwner = null, team = null; var leadCreated = false;
            if (client is not null)
            {
                await using (var m = new NpgsqlCommand("""
                    select id, owner_user_id, team_id from customers where deleted_at is null and phone_key(phone) = phone_key(@n) order by updated_at desc limit 1
                    """, c, tx))
                {
                    m.Parameters.AddWithValue("n", client);
                    await using var r = await m.ExecuteReaderAsync(ct);
                    if (await r.ReadAsync(ct)) { customer = r.GetGuid(0); matchOwner = r.IsDBNull(1) ? null : r.GetGuid(1); team = r.IsDBNull(2) ? null : r.GetGuid(2); }
                }
                if (customer is null)
                {
                    await using var m = new NpgsqlCommand("""
                        select id, owner_user_id, team_id from leads where deleted_at is null and phone_key(phone) = phone_key(@n) order by updated_at desc limit 1
                        """, c, tx);
                    m.Parameters.AddWithValue("n", client);
                    await using var r = await m.ExecuteReaderAsync(ct);
                    if (await r.ReadAsync(ct)) { lead = r.GetGuid(0); matchOwner = r.IsDBNull(1) ? null : r.GetGuid(1); team = r.IsDBNull(2) ? null : r.GetGuid(2); }
                }
                if (customer is null && lead is null && e.Direction == "in" && Flag(config, "autoLead") && client.Count(char.IsAsciiDigit) >= 5)
                {
                    await using var ins = new NpgsqlCommand("""
                        insert into leads(org_id, owner_user_id, name, phone, source, status, public_intake) values (@o, @u, @n, @p, 'phone', 'New', true) returning id
                        """, c, tx);
                    ins.Parameters.AddWithValue("o", org); ins.Parameters.AddWithValue("u", user ?? owner);
                    ins.Parameters.AddWithValue("n", "Qo'ng'iroq " + client); ins.Parameters.AddWithValue("p", client.Length > 30 ? client[..30] : client);
                    lead = (Guid)(await ins.ExecuteScalarAsync(ct))!;
                    matchOwner = user ?? owner; leadCreated = true;
                    await AuditLog.Append(c, tx, "lead.from_call", "lead", lead.ToString()!, new { number = client }, null, ct);
                }
            }
            callOwner = user ?? matchOwner ?? owner;
            await using var q = new NpgsqlCommand("""
                insert into calls(org_id, external_id, direction, status, from_number, to_number, client_number, ext, user_id, owner_user_id, team_id, customer_id, lead_id, started_at, lead_created)
                values (@o, @x, @d, 'ringing', @f, @t, @cn, @ext, @u, @ow, @tm, @cu, @ld, @s, @lc) returning id
                """, c, tx);
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("x", e.CallId); q.Parameters.AddWithValue("d", e.Direction);
            void P(string n, object? val, NpgsqlTypes.NpgsqlDbType t) => q.Parameters.AddWithValue(n, t, val ?? DBNull.Value);
            P("f", e.From, NpgsqlTypes.NpgsqlDbType.Text); P("t", e.To, NpgsqlTypes.NpgsqlDbType.Text); P("cn", client, NpgsqlTypes.NpgsqlDbType.Text);
            P("ext", e.Ext, NpgsqlTypes.NpgsqlDbType.Text); P("u", user, NpgsqlTypes.NpgsqlDbType.Uuid); P("ow", callOwner, NpgsqlTypes.NpgsqlDbType.Uuid);
            P("tm", team, NpgsqlTypes.NpgsqlDbType.Uuid); P("cu", customer, NpgsqlTypes.NpgsqlDbType.Uuid); P("ld", lead, NpgsqlTypes.NpgsqlDbType.Uuid);
            q.Parameters.AddWithValue("s", e.At.UtcDateTime); q.Parameters.AddWithValue("lc", leadCreated);
            id = (Guid)(await q.ExecuteScalarAsync(ct))!;
        }
        else if (user is not null)
        {
            // Qo'ng'iroq boshqa operatorga o'tdi yoki endi javob berildi — operatorni yangilaymiz
            await using var q = new NpgsqlCommand("update calls set user_id = @u, ext = @ext, owner_user_id = @u, updated_at = now() where id = @id", c, tx);
            q.Parameters.AddWithValue("u", user.Value); q.Parameters.AddWithValue("ext", e.Ext!); q.Parameters.AddWithValue("id", id);
            await q.ExecuteNonQueryAsync(ct);
            callOwner = user;
        }

        if (SafeRecordingUrl(e.RecordingUrl) is { } recUrl)
        {
            await using var q = new NpgsqlCommand("update calls set recording_url = @r, updated_at = now() where id = @id", c, tx);
            q.Parameters.AddWithValue("r", recUrl); q.Parameters.AddWithValue("id", id);
            await q.ExecuteNonQueryAsync(ct);
        }

        if (e.Event == "answered")
        {
            await using var q = new NpgsqlCommand("update calls set status = 'answered', answered_at = coalesce(answered_at, @a), updated_at = now() where id = @id and status in ('ringing', 'answered')", c, tx);
            q.Parameters.AddWithValue("a", e.At.UtcDateTime); q.Parameters.AddWithValue("id", id);
            await q.ExecuteNonQueryAsync(ct);
        }
        else if (e.Event is "ended" or "missed")
        {
            var end = e.At.UtcDateTime < started ? started : e.At.UtcDateTime;
            var wasAnswered = e.Event == "ended" && (answered is not null || e.Talk > 0);
            var status = wasAnswered ? "completed" : e.Direction == "in" ? "missed" : "failed";
            var duration = e.Duration ?? (int)Math.Min(86400, (end - started).TotalSeconds);
            var talk = wasAnswered ? e.Talk ?? (answered is { } an ? (int)Math.Min(86400, Math.Max(0, (end - an).TotalSeconds)) : 0) : 0;
            string clientName = client ?? "";
            await using (var q = new NpgsqlCommand("""
                update calls set status = @st, ended_at = coalesce(ended_at, @e), duration_sec = @d, talk_sec = @t, updated_at = now() where id = @id
                returning coalesce((select name from customers where id = calls.customer_id), (select name from leads where id = calls.lead_id), client_number, '')
                """, c, tx))
            {
                q.Parameters.AddWithValue("st", status); q.Parameters.AddWithValue("e", end); q.Parameters.AddWithValue("d", duration);
                q.Parameters.AddWithValue("t", talk); q.Parameters.AddWithValue("id", id);
                clientName = (string)(await q.ExecuteScalarAsync(ct))!;
            }

            // Mijoz/lid tarixiga bir marta yoziladi
            if (activity is null && (customer is not null || lead is not null))
            {
                var title = status == "missed" ? "Javobsiz qo'ng'iroq" : e.Direction == "in" ? "Kiruvchi qo'ng'iroq" : "Chiquvchi qo'ng'iroq";
                var body = $"{client}" + (talk > 0 ? $" · {talk / 60}:{talk % 60:00}" : "") + (e.RecordingUrl is not null ? $"\nYozuv: {e.RecordingUrl}" : "")
                    + (e.Note is { Length: > 0 } note ? $"\n{note}" : "");
                await using var q = new NpgsqlCommand("""
                    insert into activities(org_id, entity, entity_id, kind, title, body, occurred_at, author_user_id) values (@o, @en, @eid, 'call', @ti, @b, @at, @u) returning id
                    """, c, tx);
                q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("en", customer is not null ? "customers" : "leads");
                q.Parameters.AddWithValue("eid", customer ?? lead!.Value); q.Parameters.AddWithValue("ti", title); q.Parameters.AddWithValue("b", body);
                q.Parameters.AddWithValue("at", started); q.Parameters.AddWithValue("u", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)user ?? DBNull.Value);
                var act = (Guid)(await q.ExecuteScalarAsync(ct))!;
                await using var u = new NpgsqlCommand("update calls set activity_id = @a where id = @id", c, tx);
                u.Parameters.AddWithValue("a", act); u.Parameters.AddWithValue("id", id);
                await u.ExecuteNonQueryAsync(ct);
            }

            // Javobsiz kiruvchi qo'ng'iroq → operatorga (yoki mijoz egasiga) "qayta qo'ng'iroq" vazifasi, bir marta
            if (status == "missed" && task is null && Flag(config, "missedTask"))
            {
                var assignee = callOwner ?? owner;
                await using var q = new NpgsqlCommand("""
                    insert into tasks(org_id, owner_user_id, assignee_user_id, title, description, status, priority, due_date, customer_id)
                    values (@o, @a, @a, @ti, @d, 'TODO', 'HIGH', now() + interval '30 minutes', @cu) returning id
                    """, c, tx);
                q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("a", assignee);
                q.Parameters.AddWithValue("ti", $"Qayta qo'ng'iroq qiling: {client}" + (clientName != client && clientName.Length > 0 ? $" ({clientName})" : ""));
                q.Parameters.AddWithValue("d", $"Javobsiz qo'ng'iroq: {e.At.ToOffset(TimeSpan.FromHours(5)):dd.MM.yyyy HH:mm}");
                q.Parameters.AddWithValue("cu", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)customer ?? DBNull.Value);
                var tid = (Guid)(await q.ExecuteScalarAsync(ct))!;
                await using var u = new NpgsqlCommand("update calls set task_id = @t where id = @id", c, tx);
                u.Parameters.AddWithValue("t", tid); u.Parameters.AddWithValue("id", id);
                await u.ExecuteNonQueryAsync(ct);
            }
        }
        await tx.CommitAsync(ct);
        // Operator(lar)ning ochiq oynasiga darhol signal (avvalgi va yangi operator — qo'ng'iroq o'tkazilgan bo'lishi mumkin)
        var notify = new[] { prevUser, user ?? prevUser }.Where(x => x is not null).Select(x => x!.Value).Distinct().ToArray();
        if (notify.Length > 0 && sp.GetService<IRealtime>() is { } rt)
            try { await rt.Publish(org, notify, "call.changed", new { id, status = e.Event }); }
            catch (Exception) { /* signal ixtiyoriy: mijoz zaxira so'rov bilan baribir yangilanadi */ }
        return id;
    }

    // ---------- foydalanuvchi uchun ----------
    public async Task<IResult> Status(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var feature = (await plans.Get(a.OrgId, ct)).Has("telephony");
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select jsonb_build_object(
              'enabled', exists(select 1 from integrations where provider = 'pbx' and enabled and hook_id is not null),
              'ext', (select ext from pbx_extensions where user_id = @u),
              'clickToCall', exists(select 1 from integrations where provider = 'pbx' and enabled and coalesce(config->>'originateUrl', '') <> ''))::text
            """, c, tx);
        q.Parameters.AddWithValue("u", a.UserId);
        using var doc = JsonDocument.Parse((string)(await q.ExecuteScalarAsync(ct))!);
        var r = doc.RootElement;
        return Results.Ok(new { feature, enabled = feature && r.GetProperty("enabled").GetBoolean(), ext = r.GetProperty("ext").ValueKind == JsonValueKind.String ? r.GetProperty("ext").GetString() : null, clickToCall = feature && r.GetProperty("clickToCall").GetBoolean() });
    }

    private const string CallJson = """
        jsonb_build_object('id', k.id, 'direction', k.direction, 'status', k.status, 'from', k.from_number, 'to', k.to_number, 'clientNumber', k.client_number,
          'ext', k.ext, 'userId', k.user_id, 'user', (select u.name from users u where u.id = k.user_id),
          'customerId', k.customer_id, 'customerName', (select name from customers where id = k.customer_id),
          'leadId', k.lead_id, 'leadName', (select name from leads where id = k.lead_id), 'leadCreated', k.lead_created,
          'startedAt', k.started_at, 'answeredAt', k.answered_at, 'endedAt', k.ended_at, 'durationSec', k.duration_sec, 'talkSec', k.talk_sec,
          'recordingUrl', k.recording_url, 'taskId', k.task_id)
        """;

    /// <summary>Joriy operatorning hozirgi (jiringlayotgan/gaplashayotgan) qo'ng'iroqlari — popup uchun.</summary>
    public async Task<IResult> Active(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            select coalesce(jsonb_agg({CallJson} order by k.started_at desc), '[]'::jsonb)::text
              from calls k where k.user_id = @u and k.status in ('ringing', 'answered') and k.started_at > now() - interval '2 hours'
            """, c, tx);
        q.Parameters.AddWithValue("u", a.UserId);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    private (DateOnly, DateOnly)? Range(string? from, string? to)
    {
        var today = LocalDate.Today(cfg["Reports:TimeZone"]);
        DateOnly? f = from is null ? today.AddDays(-6) : DateOnly.TryParseExact(from, "yyyy-MM-dd", out var x) ? x : null;
        DateOnly? t = to is null ? today : DateOnly.TryParseExact(to, "yyyy-MM-dd", out var y) ? y : null;
        if (f is null || t is null || t < f || t.Value.DayNumber - f.Value.DayNumber > 366) return null;
        return (f.Value, t.Value);
    }

    public async Task<IResult> List(string? from, string? to, string? status, string? direction, Guid? userId, int? limit, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var g = a.Grant("calls.read");
        if (Range(from, to) is not { } r) return Problem(400, "Sana oralig'i noto'g'ri");
        if (status is not (null or "ringing" or "answered" or "completed" or "missed" or "failed")) return Problem(400, "Holat noto'g'ri");
        if (direction is not (null or "in" or "out")) return Problem(400, "Yo'nalish noto'g'ri");
        var tz = cfg["Reports:TimeZone"] ?? "Asia/Tashkent";
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            select coalesce(jsonb_agg({CallJson} order by k.started_at desc), '[]'::jsonb)::text from (
              select * from calls k
               where {ScopeFilter.Where(g, "k", "k.user_id = @sc_user")}
                 and k.started_at >= (@f::date)::timestamp at time zone @tz and k.started_at < (@t::date + 1)::timestamp at time zone @tz
                 and (@st::text is null or k.status = @st) and (@dir::text is null or k.direction = @dir) and (@uid::uuid is null or k.user_id = @uid)
               order by k.started_at desc limit @lim) k
            """, c, tx);
        q.Parameters.AddWithValue("f", r.Item1); q.Parameters.AddWithValue("t", r.Item2); q.Parameters.AddWithValue("tz", tz);
        q.Parameters.AddWithValue("st", NpgsqlTypes.NpgsqlDbType.Text, (object?)status ?? DBNull.Value);
        q.Parameters.AddWithValue("dir", NpgsqlTypes.NpgsqlDbType.Text, (object?)direction ?? DBNull.Value);
        q.Parameters.AddWithValue("uid", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)userId ?? DBNull.Value);
        q.Parameters.AddWithValue("lim", Math.Clamp(limit ?? 200, 1, 500));
        ScopeFilter.Bind(q, g);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    /// <summary>Operatorlar statistikasi: jami, kiruvchi/chiquvchi, javob berilgan, javobsiz, suhbat vaqti, qayta qo'ng'iroq qilinmaganlar.</summary>
    public async Task<IResult> Stats(string? from, string? to, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var g = a.Grant("calls.read");
        if (Range(from, to) is not { } r) return Problem(400, "Sana oralig'i noto'g'ri");
        var tz = cfg["Reports:TimeZone"] ?? "Asia/Tashkent";
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand($"""
            with k as (
              select * from calls k where {ScopeFilter.Where(g, "k", "k.user_id = @sc_user")}
                 and k.started_at >= (@f::date)::timestamp at time zone @tz and k.started_at < (@t::date + 1)::timestamp at time zone @tz),
            -- javobsiz kiruvchi, keyin shu raqamga chiquvchi qo'ng'iroq bo'lmagan
            unreturned as (
              select m.* from k m where m.status = 'missed'
                and not exists (select 1 from calls o where o.org_id = m.org_id and o.direction = 'out' and o.started_at > m.started_at
                                 and phone_key(o.client_number) = phone_key(m.client_number))),
            per as (
              select k.user_id, count(*) as total, count(*) filter (where direction = 'in') as inbound, count(*) filter (where direction = 'out') as outbound,
                     count(*) filter (where status = 'completed') as answered, count(*) filter (where status = 'missed') as missed,
                     coalesce(sum(talk_sec), 0) as talk_sec, round(avg(talk_sec) filter (where status = 'completed'))::int as avg_talk_sec
                from k group by k.user_id)
            select jsonb_build_object(
              'from', @f::date, 'to', @t::date,
              'operators', coalesce((select jsonb_agg(jsonb_build_object(
                  'userId', p.user_id, 'user', (select u.name from users u where u.id = p.user_id),
                  'ext', (select ext from pbx_extensions x where x.user_id = p.user_id),
                  'total', p.total, 'inbound', p.inbound, 'outbound', p.outbound, 'answered', p.answered, 'missed', p.missed,
                  'talkSec', p.talk_sec, 'avgTalkSec', p.avg_talk_sec) order by p.total desc) from per p), '[]'::jsonb),
              'totals', (select jsonb_build_object('total', count(*), 'inbound', count(*) filter (where direction = 'in'), 'outbound', count(*) filter (where direction = 'out'),
                  'answered', count(*) filter (where status = 'completed'), 'missed', count(*) filter (where status = 'missed'),
                  'talkSec', coalesce(sum(talk_sec), 0), 'leadsCreated', count(*) filter (where lead_created)) from k),
              'unreturned', (select count(*) from unreturned)
            )::text
            """, c, tx);
        q.Parameters.AddWithValue("f", r.Item1); q.Parameters.AddWithValue("t", r.Item2); q.Parameters.AddWithValue("tz", tz);
        ScopeFilter.Bind(q, g);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    // ---------- sozlash ----------
    public async Task<IResult> Extensions(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("""
            select coalesce(jsonb_agg(jsonb_build_object('userId', m.user_id, 'name', u.name, 'email', u.email,
                     'ext', x.ext) order by u.name), '[]'::jsonb)::text
              from memberships m join users u on u.id = m.user_id left join pbx_extensions x on x.user_id = m.user_id
             where m.org_id = @o and m.status = 'active'
            """, c, tx);
        q.Parameters.AddWithValue("o", a.OrgId);
        return Json((string)(await q.ExecuteScalarAsync(ct))!);
    }

    public async Task<IResult> SetExtension(Guid userId, ExtensionRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var ext = req.Ext?.Trim();
        if (ext is { Length: > 0 } && !System.Text.RegularExpressions.Regex.IsMatch(ext, "^[0-9A-Za-z*#+_-]{1,20}$")) return Problem(400, "Ichki raqam noto'g'ri");
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using (var m = new NpgsqlCommand("select 1 from memberships where org_id = @o and user_id = @u", c, tx))
        {
            m.Parameters.AddWithValue("o", a.OrgId); m.Parameters.AddWithValue("u", userId);
            if (await m.ExecuteScalarAsync(ct) is null) return Problem(404, "Xodim topilmadi");
        }
        try
        {
            await using var q = string.IsNullOrEmpty(ext)
                ? new NpgsqlCommand("delete from pbx_extensions where user_id = @u", c, tx)
                : new NpgsqlCommand("insert into pbx_extensions(org_id, user_id, ext) values (@o, @u, @e) on conflict (org_id, user_id) do update set ext = excluded.ext", c, tx);
            q.Parameters.AddWithValue("o", a.OrgId); q.Parameters.AddWithValue("u", userId); q.Parameters.AddWithValue("e", (object?)ext ?? DBNull.Value);
            await q.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bu ichki raqam boshqa xodimga biriktirilgan", "duplicate"); }
        await AuditLog.Append(c, tx, "pbx.extension_set", "user", userId.ToString(), new { ext }, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Webhook manzilini yaratadi (bir marta; qayta chaqirilsa o'sha manzil qaytadi).</summary>
    public async Task<IResult> Connect(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (await plans.RequireFeature(a.OrgId, "telephony", ct) is { } block) return block.ToResult();
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("update integrations set hook_id = coalesce(hook_id, @h) where provider = @p and enabled returning hook_id", c, tx);
        q.Parameters.AddWithValue("h", LeadSourceStore.TokenBase64(24)); q.Parameters.AddWithValue("p", ProviderId);
        if (await q.ExecuteScalarAsync(ct) is not string hook) return Problem(404, "Avval IP telefoniya ulanishini saqlang va yoqing");
        await AuditLog.Append(c, tx, "integration.pbx_connected", "integration", ProviderId, null, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        // ATS ko'pincha ichki tarmoqda: tashqi manzil sozlanmagan bo'lsa, foydalanuvchi ochgan manzil asosida
        var baseUrl = cfg["Telephony:WebhookBaseUrl"]?.TrimEnd('/') ?? cfg["Public:ApiBaseUrl"]?.TrimEnd('/') ?? $"{h.Request.Scheme}://{h.Request.Host}";
        // Token o'rnatilgan bo'lsa (3CX shabloni yoki aylantirish) — webhook ham uni talab qiladi, shuning uchun ko'rsatiladi
        var conn = await Integrations.Load(a.OrgId, a.UserId, ProviderId, ct);
        string? token = conn is { } cn && cn.Secrets.TryGetValue("webhookToken", out var t) && t.Length > 0 ? t : null;
        return Results.Ok(new { webhookUrl = $"{baseUrl}{PublicLeadEndpoints.PublicPrefix}/pbx/{hook}", token });
    }

    /// <summary>
    /// Maxfiy manzil va tokenni almashtirish (sizib chiqqan bo'lsa): eski manzil/token darhol ishlamay qoladi.
    /// Yangi qiymatlar bir marta ko'rsatiladi — ATS (va 3CX shabloni) qayta sozlanishi kerak.
    /// </summary>
    public async Task<IResult> Rotate(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (await plans.RequireFeature(a.OrgId, "telephony", ct) is { } block) return block.ToResult();
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("update integrations set hook_id = @h where provider = @p and enabled returning hook_id", c, tx);
        q.Parameters.AddWithValue("h", LeadSourceStore.TokenBase64(24)); q.Parameters.AddWithValue("p", ProviderId);
        if (await q.ExecuteScalarAsync(ct) is not string hook) return Problem(404, "Avval IP telefoniya ulanishini saqlang va yoqing");
        var token = LeadSourceStore.TokenBase64(24);
        await Integrations.SetSecret(c, tx, a.OrgId, ProviderId, "webhookToken", token, ct);
        await AuditLog.Append(c, tx, "integration.pbx_rotated", "integration", ProviderId, null, h.Connection.RemoteIpAddress?.ToString(), ct);
        await tx.CommitAsync(ct);
        var baseUrl = cfg["Telephony:WebhookBaseUrl"]?.TrimEnd('/') ?? cfg["Public:ApiBaseUrl"]?.TrimEnd('/') ?? $"{h.Request.Scheme}://{h.Request.Host}";
        return Results.Ok(new { webhookUrl = $"{baseUrl}{PublicLeadEndpoints.PublicPrefix}/pbx/{hook}", token });
    }

    /// <summary>Click-to-call: ATS'ga "operator ichki raqamidan shu raqamga qo'ng'iroq qil" buyrug'i (originateUrl sozlangan bo'lsa).</summary>
    public async Task<IResult> Originate(OriginateRequest req, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var number = req.Number?.Trim() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(number, @"^[+0-9 ()\-]{3,30}$")) return Problem(400, "Raqam noto'g'ri");
        var conn = await Integrations.Load(a.OrgId, a.UserId, ProviderId, ct);
        if (conn is null || !conn.Value.Config.TryGetValue("originateUrl", out var url) || string.IsNullOrWhiteSpace(url))
            return Problem(409, "ATS orqali qo'ng'iroq sozlanmagan", "no_originate");
        string? ext;
        var (c, tx) = await Open(a.OrgId, a.UserId, ct);
        await using (c) await using (tx)
        {
            await using var q = new NpgsqlCommand("select ext from pbx_extensions where user_id = @u", c, tx);
            q.Parameters.AddWithValue("u", a.UserId);
            ext = await q.ExecuteScalarAsync(ct) as string;
            if (ext is null) return Problem(409, "Sizga ichki raqam biriktirilmagan", "no_extension");
            await AuditLog.Append(c, tx, "call.originate", "call", number, new { ext }, h.Connection.RemoteIpAddress?.ToString(), ct);
            await tx.CommitAsync(ct);
        }
        if (ValidateUrl(url) is { } err) return Problem(409, err, "bad_originate_url");
        try
        {
            using var client = http.CreateClient(HttpClientName);
            client.Timeout = TimeSpan.FromSeconds(10);
            using var msg = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { ext, number }) };
            if (conn.Value.Secrets.TryGetValue("originateToken", out var tok)) msg.Headers.Add("X-Crm-Token", tok);
            using var res = await client.SendAsync(msg, ct);
            if (!res.IsSuccessStatusCode) return Problem(502, $"ATS javobi: {(int)res.StatusCode}", "pbx_failed");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return Problem(502, "ATS'ga ulanib bo'lmadi", "pbx_failed"); }
        return Results.Accepted(value: new { ok = true, ext, number });
    }

    private string? ValidateUrl(string url)
    {
        if (url.Length > 500 || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return "ATS manzili noto'g'ri";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "Manzilda login/parol bo'lmasin";
        var allowPrivate = cfg.GetValue("Telephony:AllowPrivateNetworks", false);
        if (!allowPrivate && (u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(u.Host, out var ip) && WebhookNetwork.IsPrivate(ip))))
            return "Ichki tarmoqdagi ATS'ga ulanish serverda yoqilmagan (Telephony:AllowPrivateNetworks)";
        return null;
    }
}

public static class TelephonyEndpoints
{
    public static IServiceCollection AddTelephony(this IServiceCollection s)
    {
        s.AddSingleton<TelephonyStore>();
        // ATS ko'p hodisa yuboradi (har qo'ng'iroqqa 3–4 ta): alohida, kengroq chegara
        s.AddOptions<RateLimiterOptions>().Configure<IConfiguration>((o, cfg) => o.AddPolicy("pbx", http => RateLimitPartition.GetFixedWindowLimiter(
            "pbx:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = cfg.GetValue("Telephony:RateLimitPerMinute", 600), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));
        s.AddHttpClient(TelephonyStore.HttpClientName).ConfigurePrimaryHttpMessageHandler(sp =>
            WebhookNetwork.Handler(sp.GetRequiredService<IConfiguration>().GetValue("Telephony:AllowPrivateNetworks", false)));
        return s;
    }

    public static void MapTelephony(this IEndpointRouteBuilder api)
    {
        api.MapPost("/public/pbx/{hook}", TelephonyStore.Webhook).AllowAnonymous().RequireRateLimiting("pbx").ExcludeFromDescription();
        api.MapGet("/public/pbx/{hook}/3cx/lookup", TelephonyStore.ThreeCxLookup).AllowAnonymous().RequireRateLimiting("pbx").ExcludeFromDescription();
        api.MapPost("/public/pbx/{hook}/3cx/journal", TelephonyStore.ThreeCxJournal).AllowAnonymous().RequireRateLimiting("pbx").DisableAntiforgery().ExcludeFromDescription();
        api.MapGet("/integrations/pbx/3cx-template", (HttpContext h, TelephonyStore s, CancellationToken ct) => s.ThreeCxTemplate(h, ct)).RequirePermission("integrations.manage");
        api.MapGet("/telephony/status", (HttpContext h, TelephonyStore s, CancellationToken ct) => s.Status(h, ct)).RequireMember();
        api.MapGet("/calls/active", (HttpContext h, TelephonyStore s, CancellationToken ct) => s.Active(h, ct)).RequireMember();
        api.MapGet("/calls", (string? from, string? to, string? status, string? direction, Guid? userId, int? limit, HttpContext h, TelephonyStore s, CancellationToken ct) =>
            s.List(from, to, status, direction, userId, limit, h, ct)).RequirePermission("calls.read");
        api.MapGet("/calls/stats", (string? from, string? to, HttpContext h, TelephonyStore s, CancellationToken ct) => s.Stats(from, to, h, ct))
            .RequirePermission("calls.read").RequireFeature("telephony");
        api.MapPost("/calls/originate", (OriginateRequest r, HttpContext h, TelephonyStore s, CancellationToken ct) => s.Originate(r, h, ct))
            .RequireMember().RequireFeature("telephony");
        api.MapGet("/telephony/extensions", (HttpContext h, TelephonyStore s, CancellationToken ct) => s.Extensions(h, ct)).RequirePermission("integrations.manage");
        api.MapPut("/telephony/extensions/{userId:guid}", (Guid userId, ExtensionRequest r, HttpContext h, TelephonyStore s, CancellationToken ct) => s.SetExtension(userId, r, h, ct))
            .RequirePermission("integrations.manage");
        api.MapPost("/integrations/pbx/connect", (HttpContext h, TelephonyStore s, CancellationToken ct) => s.Connect(h, ct)).RequirePermission("integrations.manage");
        api.MapPost("/integrations/pbx/rotate", (HttpContext h, TelephonyStore s, CancellationToken ct) => s.Rotate(h, ct)).RequirePermission("integrations.manage");
    }
}

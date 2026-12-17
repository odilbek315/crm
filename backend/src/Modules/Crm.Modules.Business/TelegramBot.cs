using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>
/// Telegram bot orqali lid: korxona o'z botining tokenini Integratsiyalarga kiritadi, "Ulash" webhookni o'rnatadi.
/// Mijoz /start bosadi → kontaktini yuboradi (yoki shunchaki yozadi) → lid yaratiladi (source=telegram, external_ref=tg:chat_id),
/// keyingi xabarlar shu lidga izoh bo'lib tushadi.
/// Webhook manzili: {Public:ApiBaseUrl}/api/v1/public/telegram/{hook_id}; Telegram'ning secret_token sarlavhasi tekshiriladi.
/// </summary>
// IntegrationStore barcha IIntegrationTester'larni (shu jumladan bu klassni) oladi — aylanma bog'liqlik bo'lmasligi uchun kechiktirib olinadi.
public sealed class TelegramBot(NpgsqlDataSource ds, IHttpClientFactory http, IConfiguration cfg, IServiceProvider sp,
    InboundLeads inbound, IPlanService plans, ILogger<TelegramBot> log) : IIntegrationTester
{
    public const string ProviderId = "telegram_bot";
    public const string HttpClientName = "telegram";
    public string Provider => ProviderId;
    private IntegrationStore Integrations => sp.GetRequiredService<IntegrationStore>();
    private ILogger Log => log;
    private string ApiBase => (cfg["Telegram:ApiBase"] ?? "https://api.telegram.org").TrimEnd('/');

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);

    /// <summary>Webhook so'rovini tasdiqlovchi maxfiy qiymat: token va hook'dan hosil qilinadi (bazada alohida saqlanmaydi).</summary>
    public static string SecretFor(string token, string hook) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes("crm-tg-webhook:" + hook)))[..48].ToLowerInvariant();

    private async Task<JsonElement?> Call(string token, string method, object? body, CancellationToken ct)
    {
        using var client = http.CreateClient(HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(15);
        using var res = body is null
            ? await client.GetAsync($"{ApiBase}/bot{token}/{method}", ct)
            : await client.PostAsJsonAsync($"{ApiBase}/bot{token}/{method}", body, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("ok", out var ok) && ok.GetBoolean())
                return doc.RootElement.TryGetProperty("result", out var r) ? r.Clone() : default(JsonElement);
            var desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : null;
            throw new TelegramError(res.StatusCode == System.Net.HttpStatusCode.Unauthorized ? "Bot tokeni noto'g'ri" : "Telegram: " + (desc ?? res.StatusCode.ToString()));
        }
        catch (JsonException) { throw new TelegramError("Telegram javobi o'qilmadi"); }
    }

    private sealed class TelegramError(string message) : Exception(message);

    /// <summary>Boshqa modullar uchun: bot nomini olish (null — token noto'g'ri yoki tarmoq xatosi).</summary>
    public async Task<string?> Username(string token, CancellationToken ct)
    {
        try { var me = await Call(token, "getMe", null, ct); return me?.TryGetProperty("username", out var u) == true ? u.GetString() : null; }
        catch (Exception e) when (e is TelegramError or HttpRequestException or TaskCanceledException) { return null; }
    }

    /// <summary>Matnli xabar yuborish; xato bo'lsa sababi qaytadi.</summary>
    public async Task<string?> SendText(string token, long chatId, string text, CancellationToken ct)
    {
        try { await Call(token, "sendMessage", new { chat_id = chatId, text, disable_web_page_preview = true }, ct); return null; }
        catch (TelegramError e) { return e.Message; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return "Telegram'ga ulanib bo'lmadi"; }
    }

    public async Task<string?> Test(IReadOnlyDictionary<string, string> config, IReadOnlyDictionary<string, string> secrets, CancellationToken ct)
    {
        if (!secrets.TryGetValue("botToken", out var token) || string.IsNullOrWhiteSpace(token)) return "Bot tokeni kiritilmagan";
        try { await Call(token, "getMe", null, ct); return null; }
        catch (TelegramError e) { return e.Message; }
    }

    /// <summary>Webhookni o'rnatadi (yoki yangilaydi). Server tashqaridan HTTPS orqali ochiq bo'lishi kerak.</summary>
    public async Task<IResult> Connect(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (await plans.RequireFeature(a.OrgId, "lead_sources", ct) is { } block) return block.ToResult();
        var publicBase = cfg["Public:ApiBaseUrl"]?.TrimEnd('/');
        if (string.IsNullOrEmpty(publicBase) || !publicBase.StartsWith("https://", StringComparison.Ordinal))
            return Problem(409, "Server tashqi manzili (Public:ApiBaseUrl, https) sozlanmagan — Telegram webhook yubora olmaydi", "public_url_missing");
        var conn = await Integrations.Load(a.OrgId, a.UserId, ProviderId, ct);
        if (conn is null || !conn.Value.Secrets.TryGetValue("botToken", out var token)) return Problem(404, "Avval bot tokenini saqlang va ulanishni yoqing");

        string hook;
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using (c) await using (tx)
        {
            await using var q = new NpgsqlCommand("update integrations set hook_id = coalesce(hook_id, @h) where provider = @p returning hook_id", c, tx);
            q.Parameters.AddWithValue("h", LeadSourceStore.TokenBase64(24)); q.Parameters.AddWithValue("p", ProviderId);
            hook = (string)(await q.ExecuteScalarAsync(ct))!;
            await AuditLog.Append(c, tx, "integration.telegram_connected", "integration", ProviderId, null, h.Connection.RemoteIpAddress?.ToString(), ct);
            await tx.CommitAsync(ct);
        }
        string? error = null; string? username = null;
        try
        {
            var me = await Call(token, "getMe", null, ct);
            username = me?.TryGetProperty("username", out var u) == true ? u.GetString() : null;
            await Call(token, "setWebhook", new
            {
                url = $"{publicBase}{PublicLeadEndpoints.PublicPrefix}/telegram/{hook}",
                secret_token = SecretFor(token, hook),
                allowed_updates = new[] { "message" },
                drop_pending_updates = false,
            }, ct);
        }
        catch (TelegramError e) { error = e.Message; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { error = "Telegram'ga ulanib bo'lmadi"; }
        await Integrations.SetStatus(a.OrgId, a.UserId, ProviderId, error, ct);
        return error is null ? Results.Ok(new { ok = true, username }) : Problem(502, error, "telegram_failed");
    }

    /// <summary>Telegram'dan keladigan yangilanish. Har doim tez 200 qaytaramiz (aks holda Telegram qayta-qayta yuboradi).</summary>
    public static async Task<IResult> Webhook(string hook, HttpContext h, NpgsqlDataSource ds, TelegramBot bot, CancellationToken ct)
    {
        if (hook.Length is < 20 or > 64) return Results.NotFound();
        Guid org, owner;
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select org_id, owner_user_id, enabled from integration_hook_lookup(@p, @h)", c))
        {
            q.Parameters.AddWithValue("p", ProviderId); q.Parameters.AddWithValue("h", hook);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct) || r.IsDBNull(1) || !r.GetBoolean(2)) return Results.NotFound();
            org = r.GetGuid(0); owner = r.GetGuid(1);
        }
        var conn = await bot.Integrations.Load(org, owner, ProviderId, ct);
        if (conn is null || !conn.Value.Secrets.TryGetValue("botToken", out var token)) return Results.NotFound();
        var given = h.Request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString();
        var expected = SecretFor(token, hook);
        if (given.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected)))
            return Results.Unauthorized();

        JsonElement update;
        try { using var doc = await JsonDocument.ParseAsync(h.Request.Body, cancellationToken: ct); update = doc.RootElement.Clone(); }
        catch (JsonException) { return Results.Ok(); }
        try { await bot.Handle(org, owner, token, conn.Value.Config, update, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            bot.Log.LogWarning(e, "Telegram yangilanishini qayta ishlashda xato (org {Org})", org);
        }
        return Results.Ok();
    }

    private async Task<bool> LinkUser(Guid org, Guid owner, string code, long chatId, string? username, CancellationToken ct)
    {
        if (code.Length is < 16 or > 64) return false;
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, owner), ct);
        await using var _ = c; await using var __ = tx;
        Guid user;
        await using (var q = new NpgsqlCommand("delete from telegram_link_codes where code = @c and expires_at > now() returning user_id", c, tx))
        {
            q.Parameters.AddWithValue("c", code);
            if (await q.ExecuteScalarAsync(ct) is not Guid u) return false;
            user = u;
        }
        await using (var q = new NpgsqlCommand("""
            delete from user_telegram where chat_id = @chat and user_id <> @u;
            insert into user_telegram(org_id, user_id, chat_id, username) values (@o, @u, @chat, @un)
            on conflict (org_id, user_id) do update set chat_id = excluded.chat_id, username = excluded.username, linked_at = now()
            """, c, tx))
        {
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("u", user); q.Parameters.AddWithValue("chat", chatId);
            q.Parameters.AddWithValue("un", NpgsqlTypes.NpgsqlDbType.Text, (object?)username ?? DBNull.Value);
            await q.ExecuteNonQueryAsync(ct);
        }
        await AuditLog.Append(c, tx, "user.telegram_linked", "user", user.ToString(), null, null, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task Handle(Guid org, Guid owner, string token, IReadOnlyDictionary<string, string> config, JsonElement update, CancellationToken ct)
    {
        if (!update.TryGetProperty("message", out var m)) return;
        if (!m.TryGetProperty("chat", out var chat) || chat.GetProperty("type").GetString() != "private") return;
        var chatId = chat.GetProperty("id").GetInt64();
        var from = m.TryGetProperty("from", out var f) ? f : chat;
        string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var name = string.Join(' ', new[] { Str(from, "first_name"), Str(from, "last_name") }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(name)) name = Str(from, "username") is { } un ? "@" + un : $"Telegram {chatId}";
        var username = Str(from, "username");
        var text = Str(m, "text");
        string? phone = null;
        if (m.TryGetProperty("contact", out var contact) && contact.TryGetProperty("user_id", out var cu) && cu.GetInt64() == from.GetProperty("id").GetInt64())
        {
            phone = Str(contact, "phone_number");
            if (phone is not null && !phone.StartsWith('+')) phone = "+" + phone;
        }
        // Xodim o'z Telegram'ini bildirishnomalar uchun bog'layapti: /start link_<kod>
        if (text?.StartsWith("/start link_", StringComparison.Ordinal) == true)
        {
            var linkReply = await LinkUser(org, owner, text["/start link_".Length..].Trim(), chatId, username, ct)
                ? "✅ Bildirishnomalar ulandi. Endi vazifa va tayinlovlar shu yerga keladi."
                : "Havola eskirgan yoki noto'g'ri. CRM'da qaytadan \"Telegram'ni ulash\" ni bosing.";
            try { await Call(token, "sendMessage", new { chat_id = chatId, text = linkReply }, ct); }
            catch (Exception e) when (e is TelegramError or HttpRequestException or TaskCanceledException) { log.LogWarning("Telegram javobi yuborilmadi: {Msg}", e.Message); }
            return;
        }
        if (!(await plans.Get(org, ct)).Has("lead_sources")) return;

        var isStart = text?.StartsWith("/start", StringComparison.Ordinal) == true;
        var message = isStart || text is null ? null : text;
        var ext = $"tg:{chatId}";
        var (_, created) = await inbound.Upsert(org, owner, new InboundLeads.Inbound(
            name.Length > 200 ? name[..200] : name, null, phone, null, "telegram",
            message is null ? null : (username is null ? message : $"@{username}: {message}"), "Telegram xabari",
            Utm: isStart && text!.Length > 7 ? new() { ["utm_campaign"] = text[7..].Trim() is { Length: > 0 and <= 200 } camp ? camp : null } : null,
            ExternalRef: ext), ct, null, "lead.telegram");

        // Javob: /start yoki birinchi xabar — salomlashish va kontakt so'rash; kontakt — rahmat
        object? reply = null;
        if (phone is not null)
            reply = new { chat_id = chatId, text = config.GetValueOrDefault("thanks") is { Length: > 0 } t ? t : "Rahmat! Menejerimiz tez orada siz bilan bog'lanadi.", reply_markup = new { remove_keyboard = true } };
        else if (isStart || created)
            reply = new
            {
                chat_id = chatId,
                text = config.GetValueOrDefault("greeting") is { Length: > 0 } g ? g : "Assalomu alaykum! Siz bilan bog'lanishimiz uchun telefon raqamingizni yuboring.",
                reply_markup = new { keyboard = new[] { new[] { new { text = "📞 Raqamni yuborish", request_contact = true } } }, resize_keyboard = true, one_time_keyboard = true },
            };
        if (reply is not null)
        {
            try { await Call(token, "sendMessage", reply, ct); }
            catch (Exception e) when (e is TelegramError or HttpRequestException or TaskCanceledException) { log.LogWarning("Telegram javobi yuborilmadi: {Msg}", e.Message); }
        }
    }
}

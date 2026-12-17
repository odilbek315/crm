using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Crm.Modules.Chat;

public sealed record CreateConversationRequest(string Kind, Guid? UserId, string? Title, List<Guid>? MemberIds);
public sealed record SendRequest(string Body, long? ReplyTo);
public sealed record EditRequest(string Body);
public sealed record ReadRequest(long MessageId);
public sealed record MemberRequest(Guid UserId);

public static class ChatServiceExtensions
{
    public static IServiceCollection AddChatModule(this IServiceCollection s, IConfiguration cfg, IHostEnvironment env)
    {
        var o = new ChatOptions { AllowedOrigins = cfg.GetSection("Auth:AllowedOrigins").Get<string[]>() ?? [], DataKey = cfg["Auth:DataKey"] ?? "", RevalidateSeconds = cfg.GetValue("Chat:RevalidateSeconds", 20) };
        if (o.DataKey.Length < 32)
        {
            if (!env.IsEnvironment("Testing")) throw new InvalidOperationException("Auth__DataKey (kamida 32 belgi) sozlanmagan");
            o.DataKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
        }
        s.AddSingleton(o);
        s.AddSingleton<ChatCrypto>();
        s.AddSingleton<ChatStore>();
        s.AddSingleton<ChatRateLimiter>();
        s.AddSingleton<ChatHub>();
        s.AddHostedService(sp => sp.GetRequiredService<ChatHub>());
        s.AddSingleton<Crm.SharedKernel.IRealtime>(sp => sp.GetRequiredService<ChatHub>());
        return s;
    }
}

public static class ChatEndpoints
{
    public static void MapChat(this IEndpointRouteBuilder api)
    {
        var g = api.MapGroup("/chat");
        g.MapGet("/ws", WebSocketEndpoint).RequireAuthorization().DisableRequestTimeout(); // uzoq yashovchi ulanish: umumiy so'rov taymauti qo'llanmaydi

        g.MapGet("/conversations", async (HttpContext h, ChatStore s, CancellationToken ct) =>
            Results.Ok(await s.List(h.Access().OrgId, h.Access().UserId, ct))).RequirePermission("chat.use");
        g.MapPost("/conversations", CreateConversation).RequirePermission("chat.use");
        g.MapGet("/conversations/{id:guid}/messages", Messages).RequirePermission("chat.use");
        g.MapPost("/conversations/{id:guid}/messages", Send).RequirePermission("chat.use");
        g.MapPost("/conversations/{id:guid}/read", Read).RequirePermission("chat.use");
        g.MapPost("/conversations/{id:guid}/members", AddMember).RequirePermission("chat.use");
        g.MapDelete("/conversations/{id:guid}/members/{userId:guid}", RemoveMember).RequirePermission("chat.use");
        g.MapPatch("/messages/{id:long}", Edit).RequirePermission("chat.use");
        g.MapDelete("/messages/{id:long}", Delete).RequirePermission("chat.use");
    }

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);

    private static string? CleanBody(string? body, int max)
    {
        var t = (body ?? "").Trim();
        if (t.Length == 0 || t.Length > max || t.Contains('\0')) return null;
        return t;
    }

    // ---------- REST ----------
    private static async Task<IResult> CreateConversation(CreateConversationRequest req, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        Guid? id; ChatError err;
        if (req.Kind == "direct")
        {
            if (req.UserId is not { } other || other == a.UserId) return Problem(400, "Suhbatdosh ko'rsatilmagan");
            (id, err) = await s.CreateConversation(a.OrgId, a.UserId, "direct", null, [other], ct);
        }
        else if (req.Kind == "group")
        {
            var title = (req.Title ?? "").Trim();
            if (title.Length is < 1 or > 100 || req.MemberIds is not { Count: >= 1 and <= 199 }) return Problem(400, "Guruh nomi (1–100) va 1–199 a'zo kerak");
            (id, err) = await s.CreateConversation(a.OrgId, a.UserId, "group", title, req.MemberIds, ct);
        }
        else return Problem(400, "Tur direct yoki group bo'lishi kerak");
        if (err == ChatError.NotMember) return Problem(400, "Ishtirokchi bu korxonaning faol a'zosi emas", "bad_member");
        var members = await s.MemberIds(a.OrgId, a.UserId, id!.Value, ct) ?? [];
        await hub.Publish(a.OrgId, members, "conversation.updated", new { conversationId = id });
        return Results.Json(new { id }, statusCode: 201);
    }

    private static async Task<IResult> Messages(Guid id, long? before, int? limit, HttpContext h, ChatStore s, CancellationToken ct)
    {
        var a = h.Access();
        var list = await s.Messages(a.OrgId, a.UserId, id, before, Math.Clamp(limit ?? 50, 1, 100), ct);
        return list is null ? Problem(404, "Suhbat topilmadi") : Results.Ok(list);
    }

    private static async Task<IResult> Send(Guid id, SendRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, ChatOptions o, CancellationToken ct)
    {
        var a = h.Access();
        var body = CleanBody(req.Body, o.MaxMessageChars);
        if (body is null) return Problem(400, $"Xabar bo'sh bo'lmasligi va {o.MaxMessageChars} belgidan oshmasligi kerak");
        if (!rl.Allow(a.UserId)) return Problem(429, "Juda tez yuboryapsiz, biroz kuting", "rate_limited");
        var sent = await s.Send(a.OrgId, a.UserId, id, body, req.ReplyTo, ct);
        if (sent is null) return Problem(404, "Suhbat topilmadi");
        await hub.Publish(a.OrgId, sent.Value.Recipients, "message.new", sent.Value.Message);
        return Results.Json(sent.Value.Message, statusCode: 201);
    }

    private static async Task<IResult> Read(Guid id, ReadRequest req, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        if (!await s.MarkRead(a.OrgId, a.UserId, id, req.MessageId, ct)) return Problem(404, "Suhbat topilmadi");
        var members = await s.MemberIds(a.OrgId, a.UserId, id, ct) ?? [];
        await hub.Publish(a.OrgId, members, "read", new { conversationId = id, userId = a.UserId, messageId = req.MessageId });
        return Results.NoContent();
    }

    private static async Task<IResult> Edit(long id, EditRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatOptions o, CancellationToken ct)
    {
        var a = h.Access();
        var body = CleanBody(req.Body, o.MaxMessageChars);
        if (body is null) return Problem(400, "Xabar matni noto'g'ri");
        var (msg, recipients) = await s.Edit(a.OrgId, a.UserId, id, body, ct);
        if (msg is null) return Problem(404, "Xabar topilmadi (faqat o'zingiznikini tahrirlay olasiz)");
        await hub.Publish(a.OrgId, recipients, "message.edited", msg);
        return Results.Ok(msg);
    }

    private static async Task<IResult> Delete(long id, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        var (conv, recipients) = await s.Delete(a.OrgId, a.UserId, id, ct);
        if (conv is null) return Problem(404, "Xabar topilmadi (faqat o'zingiznikini o'chira olasiz)");
        await hub.Publish(a.OrgId, recipients, "message.deleted", new { id, conversationId = conv });
        return Results.NoContent();
    }

    private static async Task<IResult> AddMember(Guid id, MemberRequest req, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        var err = await s.AddMember(a.OrgId, a.UserId, id, req.UserId, ct);
        if (err == ChatError.Forbidden) return Problem(403, "Faqat guruh admini a'zo qo'sha oladi");
        if (err != ChatError.None) return Problem(404, "Guruh yoki a'zo topilmadi");
        await hub.Publish(a.OrgId, await s.MemberIds(a.OrgId, a.UserId, id, ct) ?? [], "conversation.updated", new { conversationId = id });
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveMember(Guid id, Guid userId, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        var before = await s.MemberIds(a.OrgId, a.UserId, id, ct) ?? [];
        var err = await s.RemoveMember(a.OrgId, a.UserId, id, userId, ct);
        if (err == ChatError.Forbidden) return Problem(403, "Faqat guruh admini boshqani chiqara oladi");
        if (err != ChatError.None) return Problem(404, "Guruh topilmadi");
        await hub.Publish(a.OrgId, before, "conversation.updated", new { conversationId = id });
        return Results.NoContent();
    }

    // ---------- WebSocket ----------
    private const int MaxFrame = 4096;

    private static async Task<IResult> WebSocketEndpoint(HttpContext ctx, ChatHub hub, ChatOptions o, IAccessService acl, ISessionValidator sessions, ChatStore store)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) return Problem(400, "WebSocket so'rovi kutilgan");
        // Cross-site WebSocket hijacking himoyasi: cookie avtomatik yuboriladi, shuning uchun Origin majburiy tekshiriladi
        var origin = ctx.Request.Headers.Origin.ToString();
        if (origin.Length == 0 || !o.AllowedOrigins.Contains(origin, StringComparer.Ordinal)) return Problem(403, "Origin ruxsat etilmagan");
        if (!Guid.TryParse(ctx.User.FindFirstValue("sub"), out var uid) || !Guid.TryParse(ctx.User.FindFirstValue("org"), out var org) || !Guid.TryParse(ctx.User.FindFirstValue("sid"), out var sid))
            return Problem(403, "Korxona tanlanmagan");
        var access = await acl.Get(org, uid, ctx.RequestAborted);
        if (access is null || access.MfaBlocked || !access.Can("chat.use")) return Problem(403, "Ruxsat yo'q");

        var conn = new ChatConnection(org, uid, sid);
        if (!hub.TryRegister(conn)) return Problem(429, "Juda ko'p ulanish");
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, conn.Cts.Token);
        try
        {
            await Task.WhenAny(SendLoop(ws, conn, cts.Token), ReceiveLoop(ws, conn, hub, store, cts), Revalidate(conn, acl, sessions, o, cts.Token));
        }
        finally
        {
            cts.Cancel();
            hub.Unregister(conn);
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                try { await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "yopildi", CancellationToken.None); } catch (WebSocketException) { }
        }
        return Results.Empty;
    }

    private static async Task SendLoop(WebSocket ws, ChatConnection c, CancellationToken ct)
    {
        try
        {
            await foreach (var msg in c.Outbox.Reader.ReadAllAsync(ct))
                await ws.SendAsync(Encoding.UTF8.GetBytes(msg), WebSocketMessageType.Text, true, ct);
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
    }

    private static async Task ReceiveLoop(WebSocket ws, ChatConnection c, ChatHub hub, ChatStore store, CancellationTokenSource cts)
    {
        var buf = new byte[MaxFrame];
        var window = new Queue<DateTime>();
        var violations = 0;
        try
        {
            while (!cts.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) return;
                if (!r.EndOfMessage) { await ws.CloseAsync(WebSocketCloseStatus.MessageTooBig, "xabar juda katta", CancellationToken.None); return; }
                if (r.MessageType != WebSocketMessageType.Text) { await ws.CloseAsync(WebSocketCloseStatus.InvalidPayloadData, "faqat matn", CancellationToken.None); return; }

                // Kiruvchi tezlik cheklovi: 5 soniyada 20 tadan ko'p kadr yuborgan ulanish uziladi
                var now = DateTime.UtcNow;
                while (window.Count > 0 && window.Peek() < now.AddSeconds(-5)) window.Dequeue();
                window.Enqueue(now);
                if (window.Count > 20) { await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "juda ko'p xabar", CancellationToken.None); return; }

                try
                {
                    using var doc = JsonDocument.Parse(buf.AsMemory(0, r.Count));
                    var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
                    if (type == "ping") c.Outbox.Writer.TryWrite("{\"type\":\"pong\"}");
                    else if (type == "typing" && doc.RootElement.TryGetProperty("conversationId", out var cid) && Guid.TryParse(cid.GetString(), out var conv))
                    {
                        if (c.TypingSent.TryGetValue(conv, out var last) && now - last < TimeSpan.FromSeconds(2)) continue; // 2 s da bir marta
                        c.TypingSent[conv] = now;
                        var members = await store.MemberIds(c.OrgId, c.UserId, conv, cts.Token);
                        if (members is not null) await hub.Publish(c.OrgId, members.Where(m => m != c.UserId), "typing", new { conversationId = conv, userId = c.UserId });
                    }
                    else violations++;
                }
                catch (JsonException) { violations++; }
                if (violations > 10) { await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "noto'g'ri protokol", CancellationToken.None); return; }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
    }

    /// <summary>Har 20 soniyada: sessiya bekor qilinmaganmi, a'zolik, MFA siyosati va chat huquqi saqlanyaptimi. Aks holda ulanish uziladi.</summary>
    private static async Task Revalidate(ChatConnection c, IAccessService acl, ISessionValidator sessions, ChatOptions o, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(o.RevalidateSeconds), ct);
                var a = await acl.Get(c.OrgId, c.UserId, ct);
                if (!await sessions.IsActive(c.SessionId, ct) || a is null || a.MfaBlocked || !a.Can("chat.use")) return;
            }
        }
        catch (OperationCanceledException) { }
    }
}

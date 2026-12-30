using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Crm.Infrastructure.Storage;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Crm.Modules.Chat;

public sealed record CreateConversationRequest(string Kind, Guid? UserId, string? Title, List<Guid>? MemberIds);
public sealed record SendRequest(string? Body, long? ReplyTo, List<Guid>? AttachmentIds);
public sealed record PollRequest(string Question, List<string> Options, string Kind, bool Anonymous, bool? Multiple, int? CorrectOption, string? Explanation, DateTimeOffset? ClosesAt, long? ReplyTo);
public sealed record VoteRequest(List<int>? Options);
public sealed record ReactionRequest(string Emoji, bool Active);
public sealed record EditRequest(string Body);
public sealed record ReadRequest(long MessageId);
/// <summary>Bitta (UserId) yoki bir nechta (UserIds) a'zo.</summary>
public sealed record MemberRequest(Guid? UserId, List<Guid>? UserIds);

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
        s.AddSingleton(ChatFileOptions.From(cfg));
        s.AddSingleton<ChatUploadLimiter>();
        s.AddSingleton<ChatSweeper>();
        s.AddHostedService(sp => sp.GetRequiredService<ChatSweeper>());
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
        g.MapPatch("/messages/{id:long}", Edit).RequirePermission("chat.use");
        g.MapDelete("/messages/{id:long}", Delete).RequirePermission("chat.use");
        g.MapPost("/messages/{id:long}/reactions", React).RequirePermission("chat.use");
        g.MapPost("/conversations/{id:guid}/polls", CreatePoll).RequirePermission("chat.use");
        g.MapGet("/messages/{id:long}/poll", GetPoll).RequirePermission("chat.use");
        g.MapPost("/messages/{id:long}/vote", Vote).RequirePermission("chat.use");
        g.MapPost("/messages/{id:long}/poll/close", ClosePoll).RequirePermission("chat.use");
        g.MapChatFiles(api.ServiceProvider);
        g.MapChatGroups();
    }

    internal static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    internal static IResult ArchivedProblem() => Problem(409, "Guruh arxivlangan — faqat o'qish mumkin", "archived");
    /// <summary>Faqat o'qish: arxivlangan guruh yoki sobiq shaxsiy suhbat (ikkinchi tomon korxonadan chiqqan).</summary>
    internal static IResult ReadOnlyProblem(ChatError e) => e == ChatError.Former
        ? Problem(409, "Suhbat faqat tarix sifatida saqlanadi — yozib bo'lmaydi", "former")
        : ArchivedProblem();

    private static string? CleanBody(string? body, int max, bool allowEmpty = false)
    {
        var t = (body ?? "").Trim();
        if ((t.Length == 0 && !allowEmpty) || t.Length > max || t.Contains('\0')) return null;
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

    public const int MaxAttachmentsPerMessage = 10;

    private static async Task<IResult> Send(Guid id, SendRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, ChatOptions o, CancellationToken ct)
    {
        var a = h.Access();
        var files = req.AttachmentIds ?? [];
        if (files.Count > MaxAttachmentsPerMessage || files.Distinct().Count() != files.Count) return Problem(400, $"Bitta xabarda {MaxAttachmentsPerMessage} tagacha (takrorlanmas) fayl", "bad_attachment");
        var body = CleanBody(req.Body, o.MaxMessageChars, allowEmpty: files.Count > 0);
        if (body is null) return Problem(400, $"Xabar bo'sh bo'lmasligi va {o.MaxMessageChars} belgidan oshmasligi kerak");
        if (!rl.Allow(a.UserId)) return Problem(429, "Juda tez yuboryapsiz, biroz kuting", "rate_limited");
        var (err, msg, recipients, noReply) = await s.Send(a.OrgId, a.UserId, id, body, req.ReplyTo, files, ct);
        if (err == ChatError.BadAttachment) return Problem(400, "Fayl topilmadi yoki allaqachon yuborilgan", "bad_attachment");
        if (err is ChatError.Archived or ChatError.Former) return ReadOnlyProblem(err);
        if (err != ChatError.None || msg is null) return Problem(404, "Suhbat topilmadi");
        await PublishView(hub, a.OrgId, recipients, noReply, msg!, "message.new");
        return Results.Json(msg, statusCode: 201);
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
        var body = CleanBody(req.Body, o.MaxMessageChars, allowEmpty: true);
        if (body is null) return Problem(400, "Xabar matni noto'g'ri");
        var (err, msg, recipients, noReply) = await s.Edit(a.OrgId, a.UserId, id, body, ct);
        if (err == ChatError.Invalid) return Problem(400, "So'rovnomani tahrirlab bo'lmaydi; fayli yo'q xabar matni bo'sh bo'lmasligi kerak", "not_editable");
        if (err is ChatError.Archived or ChatError.Former) return ReadOnlyProblem(err);
        if (err != ChatError.None || msg is null) return Problem(404, "Xabar topilmadi (faqat o'zingiznikini tahrirlay olasiz)");
        await PublishView(hub, a.OrgId, recipients, noReply, msg!, "message.edited");
        return Results.Ok(msg);
    }

    private static async Task<IResult> Delete(long id, HttpContext h, ChatStore s, ChatHub hub, IFileStorage storage, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        var (err, conv, recipients, keys) = await s.Delete(a.OrgId, a.UserId, id, ct);
        if (err is ChatError.Archived or ChatError.Former) return ReadOnlyProblem(err);
        if (err != ChatError.None || conv is null) return Problem(404, "Xabar topilmadi (faqat o'zingiznikini o'chira olasiz)");
        await DeleteFiles(storage, lf, keys);
        await hub.Publish(a.OrgId, recipients, "message.deleted", new { id, conversationId = conv });
        return Results.NoContent();
    }

    /// <summary>Xabar ko'rinishini yuborish (yangi/tahrir): javob berilgan xabarni ko'rmaydiganlarga (tarixi yopiq yangi a'zo) — iqtibossiz nusxa.</summary>
    private static async Task PublishView(ChatHub hub, Guid org, List<Guid> recipients, List<Guid> noReply, MessageView msg, string type)
    {
        await hub.Publish(org, noReply.Count == 0 ? recipients : recipients.Except(noReply), type, msg);
        if (noReply.Count > 0) await hub.Publish(org, noReply, type, msg with { Reply = null, ReplyTo = null });
    }

    /// <summary>Bazadan o'chirilgan fayllarni saqlashdan o'chiradi; xato bo'lsa jurnalga (korxona tozalanganda prefiks bilan o'chadi).</summary>
    internal static async Task DeleteFiles(IFileStorage storage, ILoggerFactory lf, IEnumerable<string> keys)
    {
        foreach (var k in keys)
        {
            try { await storage.DeleteAsync(k, CancellationToken.None); }
            catch (Exception e) { lf.CreateLogger("Chat").LogWarning(e, "Chat fayli saqlashdan o'chirilmadi"); }
        }
    }

    // ---------- reaksiya ----------
    private static async Task<IResult> React(long id, ReactionRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (!EmojiRules.IsEmoji(req.Emoji)) return Problem(400, "Reaksiya bitta emoji bo'lishi kerak", "bad_emoji");
        if (!rl.Allow(a.UserId)) return Problem(429, "Juda tez, biroz kuting", "rate_limited");
        var (err, conv, list, recipients) = await s.React(a.OrgId, a.UserId, id, req.Emoji, req.Active, ct);
        if (err == ChatError.TooMany) return Problem(400, $"Bitta xabarga {ChatStore.MaxReactionsPerUser} tagacha reaksiya", "too_many_reactions");
        if (err is ChatError.Archived or ChatError.Former) return ReadOnlyProblem(err);
        if (err != ChatError.None) return Problem(404, "Xabar topilmadi");
        var payload = new { messageId = id, conversationId = conv, reactions = list };
        await hub.Publish(a.OrgId, recipients, "message.reactions", payload);
        return Results.Ok(payload);
    }

    // ---------- so'rovnoma / viktorina ----------
    public const int MaxQuestion = 300, MaxOption = 100, MaxExplanation = 500;

    private static async Task<IResult> CreatePoll(Guid id, PollRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        var question = CleanBody(req.Question, MaxQuestion);
        if (question is null) return Problem(400, $"Savol 1–{MaxQuestion} belgi bo'lishi kerak", "bad_poll");
        if (req.Kind is not ("poll" or "quiz")) return Problem(400, "Tur poll yoki quiz bo'lishi kerak", "bad_poll");
        var options = (req.Options ?? []).Select(x => CleanBody(x, MaxOption)).ToList();
        if (options.Count is < 2 or > 10 || options.Any(x => x is null)) return Problem(400, $"2–10 ta variant, har biri 1–{MaxOption} belgi", "bad_poll");
        if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return Problem(400, "Variantlar takrorlanmasin", "bad_poll");
        var quiz = req.Kind == "quiz";
        if (quiz && (req.CorrectOption is not { } co || co < 0 || co >= options.Count)) return Problem(400, "Viktorinada to'g'ri javobni tanlang", "bad_poll");
        if (!quiz && (req.CorrectOption is not null || !string.IsNullOrWhiteSpace(req.Explanation))) return Problem(400, "To'g'ri javob va izoh faqat viktorinada", "bad_poll");
        if (quiz && req.Multiple == true) return Problem(400, "Viktorinada bitta javob", "bad_poll");
        var explanation = string.IsNullOrWhiteSpace(req.Explanation) ? null : CleanBody(req.Explanation, MaxExplanation);
        if (!string.IsNullOrWhiteSpace(req.Explanation) && explanation is null) return Problem(400, $"Izoh {MaxExplanation} belgigacha", "bad_poll");
        var now = DateTimeOffset.UtcNow;
        if (req.ClosesAt is { } cl && (cl < now.AddSeconds(50) || cl > now.AddDays(30))) return Problem(400, "Yopilish vaqti 1 daqiqadan 30 kungacha", "bad_poll");
        if (!rl.Allow(a.UserId)) return Problem(429, "Juda tez yuboryapsiz, biroz kuting", "rate_limited");
        var (err, mine, neutral, recipients, noReply) = await s.CreatePoll(a.OrgId, a.UserId, id,
            new(question, options!, req.Kind, req.Anonymous, !quiz && req.Multiple == true, quiz ? req.CorrectOption : null, explanation, req.ClosesAt), req.ReplyTo, ct);
        if (err is ChatError.Archived or ChatError.Former) return ReadOnlyProblem(err);
        if (err != ChatError.None || mine is null) return Problem(404, "Suhbat topilmadi");
        await PublishView(hub, a.OrgId, recipients, noReply, neutral!, "message.new");
        return Results.Json(mine, statusCode: 201);
    }

    private static IResult PollResult(ChatError err, PollView? poll) => err switch
    {
        ChatError.None when poll is not null => Results.Ok(poll),
        ChatError.Forbidden => Problem(403, "Faqat so'rovnoma muallifi yopa oladi"),
        ChatError.Closed => Problem(409, "So'rovnoma yakunlangan", "poll_closed"),
        ChatError.AlreadyVoted => Problem(409, "Viktorinaga javob berib bo'lgansiz", "already_voted"),
        ChatError.Invalid => Problem(400, "Variant noto'g'ri tanlangan", "bad_vote"),
        ChatError.Archived => ArchivedProblem(),
        ChatError.Former => ReadOnlyProblem(ChatError.Former),
        _ => Problem(404, "So'rovnoma topilmadi"),
    };

    private static async Task<IResult> GetPoll(long id, HttpContext h, ChatStore s, CancellationToken ct)
    {
        var a = h.Access();
        var (err, poll, _, _) = await s.GetPoll(a.OrgId, a.UserId, id, ct);
        return PollResult(err, poll);
    }

    private static async Task<IResult> Vote(long id, VoteRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        var opts = req.Options ?? [];
        if (opts.Count > 10) return Problem(400, "Variant noto'g'ri tanlangan", "bad_vote");
        if (!rl.Allow(a.UserId)) return Problem(429, "Juda tez, biroz kuting", "rate_limited");
        var (err, poll, conv, recipients) = await s.Vote(a.OrgId, a.UserId, id, opts, ct);
        if (err == ChatError.None) await hub.Publish(a.OrgId, recipients, "poll.updated", new { messageId = id, conversationId = conv });
        return PollResult(err, poll);
    }

    private static async Task<IResult> ClosePoll(long id, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        var (err, poll, conv, recipients) = await s.ClosePoll(a.OrgId, a.UserId, id, ct);
        if (err == ChatError.None) await hub.Publish(a.OrgId, recipients, "poll.updated", new { messageId = id, conversationId = conv });
        return PollResult(err, poll);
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

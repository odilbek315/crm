using Crm.Infrastructure.Storage;
using Crm.Infrastructure.Uploads;
using Crm.Modules.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Chat;

public sealed record GroupInfoRequest(string? Title, string? Description);
public sealed record GroupSettingsRequest(bool? MembersCanEdit, bool? MembersCanAdd, bool? MembersCanPin, bool? HistoryVisible);
public sealed record RoleRequest(bool Admin);
public sealed record PinRequest(bool Pinned);
/// <summary>Ovozsiz: "1h", "8h", "1d", "1w", "forever" yoki "off".</summary>
public sealed record MuteRequest(string Duration);
public sealed record InviteView(string? Token);

/// <summary>
/// Guruhni boshqarish: ma'lumot, rasm, a'zolar va adminlar, sozlamalar, arxiv, o'chirish, taklif havolasi; qadash, ovozsiz, media
/// (oxirgi uchtasi shaxsiy suhbatda ham). Korxona egasi/admini ham faqat a'zo bo'lgan guruhini boshqaradi. docs/CHAT_GROUPS.md
/// </summary>
public static class ChatGroupEndpoints
{
    public const int MaxDescription = 500;
    public const long MaxPhotoBytes = 5 * 1024 * 1024;
    private static readonly string[] PhotoTypes = ["image/jpeg", "image/png", "image/webp"];

    private static IResult Problem(int status, string title, string? code = null) => ChatEndpoints.Problem(status, title, code);

    public static void MapChatGroups(this RouteGroupBuilder g)
    {
        g.MapPost("/conversations/{id:guid}/members", AddMembers).RequirePermission("chat.use");
        g.MapDelete("/conversations/{id:guid}/members/{userId:guid}", RemoveMember).RequirePermission("chat.use");
        g.MapPut("/conversations/{id:guid}/members/{userId:guid}/role", SetRole).RequirePermission("chat.use");
        g.MapPatch("/conversations/{id:guid}", UpdateInfo).RequirePermission("chat.use");
        g.MapPatch("/conversations/{id:guid}/settings", UpdateSettings).RequirePermission("chat.use");
        g.MapPut("/conversations/{id:guid}/photo", PutPhoto).RequirePermission("chat.use").DisableAntiforgery().DisableRequestTimeout()
            .WithMetadata(new ChatBodyLimit(MaxPhotoBytes + 1024));
        g.MapDelete("/conversations/{id:guid}/photo", DeletePhoto).RequirePermission("chat.use");
        g.MapGet("/conversations/{id:guid}/photo", GetPhoto).RequirePermission("chat.use");
        g.MapPost("/conversations/{id:guid}/archive", (Guid id, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct) => Archive(id, true, h, s, hub, rl, ct)).RequirePermission("chat.use");
        g.MapDelete("/conversations/{id:guid}/archive", (Guid id, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct) => Archive(id, false, h, s, hub, rl, ct)).RequirePermission("chat.use");
        g.MapDelete("/conversations/{id:guid}", DeleteGroup).RequirePermission("chat.use");
        g.MapGet("/conversations/{id:guid}/invite", GetInvite).RequirePermission("chat.use");
        g.MapPost("/conversations/{id:guid}/invite", (Guid id, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct) => SetInvite(id, false, h, s, hub, rl, ct)).RequirePermission("chat.use");
        g.MapDelete("/conversations/{id:guid}/invite", (Guid id, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct) => SetInvite(id, true, h, s, hub, rl, ct)).RequirePermission("chat.use");
        g.MapGet("/invites/{token}", PreviewInvite).RequirePermission("chat.use");
        g.MapPost("/invites/{token}/join", JoinInvite).RequirePermission("chat.use");
        g.MapPost("/messages/{id:long}/pin", Pin).RequirePermission("chat.use");
        g.MapGet("/conversations/{id:guid}/pins", Pins).RequirePermission("chat.use");
        g.MapPut("/conversations/{id:guid}/mute", Mute).RequirePermission("chat.use");
        g.MapGet("/conversations/{id:guid}/media", Media).RequirePermission("chat.use");
    }

    /// <summary>Tizim xabarlari — amaldan keyingi a'zolarga; "conversation.updated" — oldingi va keyingi a'zolarga (chiqarilgan ham ro'yxatini yangilasin).</summary>
    private static async Task Announce(ChatHub hub, Guid org, Guid conv, GroupChange ch)
    {
        foreach (var m in ch.System) await hub.Publish(org, ch.Members, "message.new", m);
        await hub.Publish(org, ch.Notify, "conversation.updated", new { conversationId = conv });
    }

    private static IResult Failure(ChatError e, string forbidden) => e switch
    {
        ChatError.Forbidden => Problem(403, forbidden, "forbidden"),
        ChatError.Archived or ChatError.Former => ChatEndpoints.ReadOnlyProblem(e),
        ChatError.LastAdmin => Problem(409, "Guruhda kamida bitta admin qolishi kerak — avval boshqani admin qiling", "last_admin"),
        ChatError.TooMany => Problem(409, "Chegara: guruhda 200 tagacha a'zo, 10 tagacha qadalgan xabar", "limit"),
        ChatError.Invalid => Problem(400, "So'rov noto'g'ri"),
        _ => Problem(404, "Suhbat topilmadi"),
    };

    private static async Task<IResult> Done(ChatHub hub, Guid org, Guid conv, GroupChange ch, string forbidden)
    {
        if (ch.Error != ChatError.None) return Failure(ch.Error, forbidden);
        await Announce(hub, org, conv, ch);
        return Results.NoContent();
    }

    private static IResult? Limited(ChatRateLimiter rl, Guid user) => rl.Allow(user) ? null : Problem(429, "Juda tez, biroz kuting", "rate_limited");

    // ---------- a'zolar ----------
    private static async Task<IResult> AddMembers(Guid id, MemberRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        List<Guid> users = req.UserIds is { Count: > 0 } l ? l : req.UserId is { } one ? [one] : [];
        if (users.Count is 0 or > 199) return Problem(400, "1–199 a'zo ko'rsating");
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var ch = await s.AddMembers(a.OrgId, a.UserId, id, users, ct);
        return ch.Error == ChatError.NotFound ? Problem(404, "Guruh yoki a'zo topilmadi (a'zo korxonaning faol xodimi bo'lishi kerak)")
            : await Done(hub, a.OrgId, id, ch, "A'zo qo'shishga huquq yo'q (guruh sozlamasi)");
    }

    /// <summary>Boshqani chiqarish (admin) yoki o'zi chiqish. Oxirgi a'zo chiqsa — guruh butunlay o'chiriladi.</summary>
    private static async Task<IResult> RemoveMember(Guid id, Guid userId, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, IFileStorage storage,
        ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        if (userId == a.UserId && await s.MemberCount(a.OrgId, a.UserId, id, ct) == 1)
        {
            // Qulf ostida yana tekshiriladi: shu orada kimdir qo'shilgan bo'lsa — oddiy chiqish
            var (err, members, keys) = await s.DeleteGroup(a.OrgId, a.UserId, id, h.Connection.RemoteIpAddress?.ToString(), ct, onlyIfSole: true);
            if (err == ChatError.None)
            {
                await ChatEndpoints.DeleteFiles(storage, lf, keys);
                await hub.Publish(a.OrgId, members, "conversation.deleted", new { conversationId = id });
                return Results.NoContent();
            }
        }
        var ch = await s.RemoveMember(a.OrgId, a.UserId, id, userId, ct);
        return await Done(hub, a.OrgId, id, ch, "Faqat guruh admini boshqani chiqara oladi");
    }

    private static async Task<IResult> SetRole(Guid id, Guid userId, RoleRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var ch = await s.SetRole(a.OrgId, a.UserId, id, userId, req.Admin, ct);
        return await Done(hub, a.OrgId, id, ch, "Faqat guruh admini adminlarni tayinlaydi");
    }

    // ---------- ma'lumot va sozlamalar ----------
    private static async Task<IResult> UpdateInfo(Guid id, GroupInfoRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        string? title = null, desc = null;
        if (req.Title is not null)
        {
            title = req.Title.Trim();
            if (title.Length is < 1 or > 100 || title.Contains('\0')) return Problem(400, "Guruh nomi 1–100 belgi bo'lishi kerak", "bad_title");
        }
        if (req.Description is not null)
        {
            desc = req.Description.Trim();
            if (desc.Length > MaxDescription || desc.Contains('\0')) return Problem(400, $"Tavsif {MaxDescription} belgidan oshmasligi kerak", "bad_description");
        }
        if (title is null && desc is null) return Problem(400, "O'zgartiriladigan maydon yo'q");
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var ch = await s.UpdateInfo(a.OrgId, a.UserId, id, title, desc, ct);
        return await Done(hub, a.OrgId, id, ch, "Guruh ma'lumotini o'zgartirishga huquq yo'q (guruh sozlamasi)");
    }

    private static async Task<IResult> UpdateSettings(Guid id, GroupSettingsRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var ch = await s.UpdateSettings(a.OrgId, a.UserId, id, req.MembersCanEdit, req.MembersCanAdd, req.MembersCanPin, req.HistoryVisible, ct);
        return await Done(hub, a.OrgId, id, ch, "Faqat guruh admini sozlamalarni o'zgartiradi");
    }

    // ---------- rasm ----------
    internal static byte[] PhotoAad(Guid conv) => [.. conv.ToByteArray(), 2];

    /// <summary>
    /// Guruh rasmi: xom tana (JPEG/PNG/WebP, ≤ 5 MB). Chat fayllari kabi antivirus va mazmun tekshiruvi; serverda qayta kodlanadi
    /// (WebP, ≤ 480 px — EXIF, yashirin qo'shimchalar yo'qoladi); diskda shifrlangan, faqat a'zolarga beriladi.
    /// </summary>
    private static async Task<IResult> PutPhoto(Guid id, HttpContext h, ChatStore s, ChatHub hub, IFileStorage storage, IUploadGuard guard, IImageSanitizer images,
        ChatCrypto crypto, ChatFileOptions opt, ChatUploadLimiter ul, NpgsqlDataSource ds, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        var type = (h.Request.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (!PhotoTypes.Contains(type)) return Problem(415, "Rasm JPEG, PNG yoki WebP bo'lishi kerak", "bad_type");
        if (h.Request.ContentLength > MaxPhotoBytes) return Problem(413, "Rasm 5 MB dan katta bo'lmasligi kerak", "file_too_large");
        if (!ul.Allow(a.UserId)) return Problem(429, "Juda ko'p yuklanyapti, biroz kuting", "rate_limited");
        // Og'ir ish (o'qish, antivirus, dekodlash) faqat huquqi bor a'zo uchun
        var can = await s.CanEditPhoto(a.OrgId, a.UserId, id, ct);
        if (can != ChatError.None) return Failure(can, "Guruh rasmini o'zgartirishga huquq yo'q (guruh sozlamasi)");
        if (h.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinRequestBodyDataRateFeature>() is { } rate) rate.MinDataRate = ChatUploadLimiter.MinRate;
        using var slot = ul.TryEnter(a.OrgId, a.UserId);
        if (slot is null) return Problem(429, "Bir vaqtda juda ko'p yuklanyapti, biroz kuting", "rate_limited");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        ct = deadline.Token;

        using var ms = new MemoryStream();
        var buf = new byte[81920]; int n;
        while ((n = await h.Request.Body.ReadAsync(buf, ct)) > 0)
        {
            if (ms.Length + n > MaxPhotoBytes) return Problem(413, "Rasm 5 MB dan katta bo'lmasligi kerak", "file_too_large");
            ms.Write(buf, 0, n);
        }
        if (ms.Length == 0) return Problem(400, "Rasm bo'sh");
        if (!ChatFiles.LooksLikeRaster(ms.GetBuffer().AsSpan(0, (int)Math.Min(16, ms.Length)))) return Problem(400, "Fayl rasm emas", "not_image");
        var name = "group" + type switch { "image/png" => ".png", "image/webp" => ".webp", _ => ".jpg" };
        var verdict = await guard.CheckAsync(ms, name, ct);
        if (!verdict.Allowed)
        {
            await ChatFiles.Rejected(ds, a, id, name, ms.Length, verdict, h, CancellationToken.None);
            return ChatFiles.VerdictProblem(verdict);
        }
        ms.Position = 0;
        SanitizedImage? img;
        try { img = await images.SanitizeAsync(ms, ct, TimeSpan.FromSeconds(30)); }
        catch (TimeoutException) { return Problem(503, "Server band — rasmni biroz keyin qayta yuboring", "busy"); }
        if (img is null) return Problem(400, "Rasmni o'qib bo'lmadi", "not_image");

        var key = StorageKeys.OrgPrefix(a.OrgId) + "chat/g-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        GroupChange ch; string? old;
        try
        {
            await ChatFiles.PutEncrypted(storage, key, new MemoryStream(img.Thumbnail, writable: false), img.Thumbnail.LongLength, crypto.FileKey(a.OrgId), PhotoAad(id), opt.WorkDir(), ct);
            // Bekor qilinmaydi: mijoz uzilsa ham natija aniq bo'lsin (yozildi — fayl kerak; yozilmadi — o'chiriladi)
            (ch, old) = await s.SetPhoto(a.OrgId, a.UserId, id, key, CancellationToken.None);
        }
        catch
        {
            await ChatEndpoints.DeleteFiles(storage, lf, [key]);
            throw;
        }
        if (ch.Error != ChatError.None)
        {
            await ChatEndpoints.DeleteFiles(storage, lf, [key]);
            return Failure(ch.Error, "Guruh rasmini o'zgartirishga huquq yo'q (guruh sozlamasi)");
        }
        if (old is not null) await ChatEndpoints.DeleteFiles(storage, lf, [old]);
        await Announce(hub, a.OrgId, id, ch);
        return Results.NoContent();
    }

    private static async Task<IResult> DeletePhoto(Guid id, HttpContext h, ChatStore s, ChatHub hub, IFileStorage storage, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        var (ch, old) = await s.SetPhoto(a.OrgId, a.UserId, id, null, ct);
        if (ch.Error != ChatError.None) return Failure(ch.Error, "Guruh rasmini o'zgartirishga huquq yo'q (guruh sozlamasi)");
        if (old is not null) await ChatEndpoints.DeleteFiles(storage, lf, [old]);
        await Announce(hub, a.OrgId, id, ch);
        return Results.NoContent();
    }

    private static async Task<IResult> GetPhoto(Guid id, HttpContext h, ChatStore s, IFileStorage storage, ChatCrypto crypto, CancellationToken ct)
    {
        var a = h.Access();
        var key = await s.PhotoKey(a.OrgId, a.UserId, id, ct);
        if (key is null) return Problem(404, "Rasm yo'q");
        var raw = await storage.OpenReadAsync(key, ct);
        if (raw is null) return Problem(404, "Rasm yo'q", "file_missing");
        h.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        h.Response.Headers["X-Content-Type-Options"] = "nosniff";
        h.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        // URL'da ?v= (versiya) bor: qisqa shaxsiy kesh — ro'yxat har chizilganda qayta yuklanmasin, chiqqan a'zoda uzoq qolmasin
        h.Response.Headers.CacheControl = "private, max-age=300";
        return Results.Stream(FileCipher.OpenDecrypt(raw, crypto.FileKey(a.OrgId), PhotoAad(id)), "image/webp", enableRangeProcessing: false);
    }

    // ---------- arxiv va o'chirish ----------
    private static async Task<IResult> Archive(Guid id, bool archived, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var ch = await s.SetArchived(a.OrgId, a.UserId, id, archived, ct);
        return await Done(hub, a.OrgId, id, ch, "Faqat guruh admini arxivlaydi");
    }

    private static async Task<IResult> DeleteGroup(Guid id, HttpContext h, ChatStore s, ChatHub hub, IFileStorage storage, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        var (err, members, keys) = await s.DeleteGroup(a.OrgId, a.UserId, id, h.Connection.RemoteIpAddress?.ToString(), ct);
        if (err != ChatError.None) return Failure(err, "Faqat guruh admini guruhni o'chiradi");
        await ChatEndpoints.DeleteFiles(storage, lf, keys);
        await hub.Publish(a.OrgId, members, "conversation.deleted", new { conversationId = id });
        return Results.NoContent();
    }

    // ---------- taklif havolasi ----------
    private static async Task<IResult> GetInvite(Guid id, HttpContext h, ChatStore s, CancellationToken ct)
    {
        var a = h.Access();
        var (err, token) = await s.GetInvite(a.OrgId, a.UserId, id, ct);
        return err != ChatError.None ? Failure(err, "Taklif havolasini faqat a'zo qo'sha oladiganlar ko'radi") : Results.Ok(new InviteView(token));
    }

    private static async Task<IResult> SetInvite(Guid id, bool revoke, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var (err, token) = await s.SetInvite(a.OrgId, a.UserId, id, revoke, ct);
        if (err != ChatError.None) return Failure(err, "Taklif havolasini faqat guruh adminlari boshqaradi");
        await hub.Publish(a.OrgId, await s.MemberIds(a.OrgId, a.UserId, id, ct) ?? [], "conversation.updated", new { conversationId = id });
        return Results.Ok(new InviteView(token));
    }

    private static async Task<IResult> PreviewInvite(string token, HttpContext h, ChatStore s, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var p = await s.PreviewInvite(a.OrgId, a.UserId, token, ct);
        return p is null ? Problem(404, "Havola eskirgan yoki bekor qilingan", "invite_not_found") : Results.Ok(p);
    }

    private static async Task<IResult> JoinInvite(string token, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var (ch, conv) = await s.JoinByInvite(a.OrgId, a.UserId, token, ct);
        if (ch.Error == ChatError.NotFound) return Problem(404, "Havola eskirgan yoki bekor qilingan", "invite_not_found");
        if (ch.Error != ChatError.None) return Failure(ch.Error, "Qo'shilib bo'lmadi");
        await Announce(hub, a.OrgId, conv, ch);
        return Results.Ok(new { conversationId = conv });
    }

    // ---------- qadash, ovozsiz, media ----------
    private static async Task<IResult> Pin(long id, PinRequest req, HttpContext h, ChatStore s, ChatHub hub, ChatRateLimiter rl, CancellationToken ct)
    {
        var a = h.Access();
        if (Limited(rl, a.UserId) is { } lim) return lim;
        var (ch, conv) = await s.Pin(a.OrgId, a.UserId, id, req.Pinned, ct);
        if (ch.Error != ChatError.None) return Failure(ch.Error, "Xabarni qadashga huquq yo'q (guruh sozlamasi)");
        foreach (var m in ch.System) await hub.Publish(a.OrgId, ch.Members, "message.new", m);
        await hub.Publish(a.OrgId, ch.Members, "pins.updated", new { conversationId = conv });
        return Results.NoContent();
    }

    private static async Task<IResult> Pins(Guid id, HttpContext h, ChatStore s, CancellationToken ct)
    {
        var a = h.Access();
        var l = await s.Pins(a.OrgId, a.UserId, id, ct);
        return l is null ? Problem(404, "Suhbat topilmadi") : Results.Ok(l);
    }

    private static async Task<IResult> Mute(Guid id, MuteRequest req, HttpContext h, ChatStore s, ChatHub hub, CancellationToken ct)
    {
        var a = h.Access();
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? until = req.Duration switch
        {
            "off" => null,
            "1h" => now.AddHours(1),
            "8h" => now.AddHours(8),
            "1d" => now.AddDays(1),
            "1w" => now.AddDays(7),
            "forever" => ChatStore.MutedForever,
            _ => DateTimeOffset.MinValue,
        };
        if (until == DateTimeOffset.MinValue) return Problem(400, "Muddat: 1h, 8h, 1d, 1w, forever yoki off", "bad_duration");
        if (!await s.Mute(a.OrgId, a.UserId, id, until, ct)) return Problem(404, "Suhbat topilmadi");
        await hub.Publish(a.OrgId, [a.UserId], "conversation.updated", new { conversationId = id }); // boshqa oynalarim ham
        return Results.Ok(new { mutedUntil = until });
    }

    private static async Task<IResult> Media(Guid id, string? type, long? before, int? limit, HttpContext h, ChatStore s, CancellationToken ct)
    {
        var a = h.Access();
        if (type is not (null or "media" or "files")) return Problem(400, "type: media yoki files");
        var l = await s.Media(a.OrgId, a.UserId, id, type != "files", before, Math.Clamp(limit ?? 60, 1, 100), ct);
        return l is null ? Problem(404, "Suhbat topilmadi") : Results.Ok(l);
    }
}

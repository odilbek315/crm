using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Crm.Infrastructure;
using Crm.Infrastructure.Storage;
using Crm.Infrastructure.Uploads;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Npgsql;

namespace Crm.Modules.Chat;

/// <summary>Chat fayllari sozlamalari: hajm, kvota va taqiqlangan kengaytmalar Hujjatlar bilan umumiy (Storage:*).</summary>
public sealed class ChatFileOptions
{
    public long MaxUploadMb { get; set; } = 25;
    public long DefaultQuotaMb { get; set; } = 1024;
    public HashSet<string> Blocked { get; set; } = [];
    public string? TempDir { get; set; }
    public long MaxUploadBytes => Math.Max(1, MaxUploadMb) * 1024 * 1024;

    public static ChatFileOptions From(IConfiguration cfg) => new()
    {
        MaxUploadMb = cfg.GetValue("Storage:MaxUploadMb", 25L),
        DefaultQuotaMb = cfg.GetValue("Storage:DefaultQuotaMb", 1024L),
        Blocked = Split(cfg["Storage:BlockedExtensions"] ?? DefaultBlocked),
        TempDir = cfg["Storage:TempDir"],
    };

    /// <summary>Hujjatlardagi standart ro'yxat bilan bir xil (StorageOptions.BlockedExtensions).</summary>
    public const string DefaultBlocked = ".exe,.bat,.cmd,.com,.msi,.scr,.ps1,.vbs,.js,.mjs,.jar,.dll,.sh,.apk,.lnk,.hta";

    public static HashSet<string> Split(string s) =>
        s.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
         .Select(e => (e.StartsWith('.') ? e : "." + e).ToLowerInvariant()).ToHashSet();

    public string WorkDir() => Directory.CreateDirectory(Path.Combine(string.IsNullOrWhiteSpace(TempDir) ? Path.GetTempPath() : TempDir, "chat-uploads")).FullName;
}

/// <summary>Chat fayl chegaralari: bitta fayl hajmi (bayt) va bitta xabardagi fayllar soni.</summary>
public sealed record ChatLimits(long MaxUploadBytes, int MaxAttachmentsPerMessage);

internal sealed class ChatBodyLimit(long max) : IRequestSizeLimitMetadata
{
    public long? MaxRequestBodySize => max;
}

/// <summary>Foydalanuvchi bo'yicha sirpanuvchi oyna (yuklashlar uchun).</summary>
public sealed class ChatUploadLimiter(ChatOptions o)
{
    /// <summary>Bir vaqtda: bitta foydalanuvchi 3 ta, butun server 32 ta yuklash (sekin "tomchilatib" yuborish bilan diskni to'ldirmaslik uchun).</summary>
    public const int PerUserConcurrent = 3, PerOrgConcurrent = 8, GlobalConcurrent = 32;
    /// <summary>Eng kichik yuklash tezligi (sekin "tomchilatish" joyni band qilmasin): 16 KB/s, 15 s imtiyoz.</summary>
    public static readonly Microsoft.AspNetCore.Server.Kestrel.Core.MinDataRate MinRate = new(16 * 1024, TimeSpan.FromSeconds(15));
    /// <summary>Bitta yuklashning umumiy muddati.</summary>
    public static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<Guid, Queue<DateTime>> _hits = new();
    private readonly ConcurrentDictionary<Guid, int> _active = new(), _orgActive = new();
    private int _total;

    /// <summary>Joy bo'lsa — bo'shatuvchi obyekt, aks holda null.</summary>
    public IDisposable? TryEnter(Guid org, Guid user)
    {
        var total = Interlocked.Increment(ref _total);
        var perOrg = _orgActive.AddOrUpdate(org, 1, (_, v) => v + 1);
        var perUser = _active.AddOrUpdate(user, 1, (_, v) => v + 1);
        if (total > GlobalConcurrent || perOrg > PerOrgConcurrent || perUser > PerUserConcurrent) { Release(org, user); return null; }
        return new Slot(this, org, user);
    }

    private void Release(Guid org, Guid user)
    {
        _active.AddOrUpdate(user, 0, (_, v) => Math.Max(0, v - 1));
        _orgActive.AddOrUpdate(org, 0, (_, v) => Math.Max(0, v - 1));
        Interlocked.Decrement(ref _total);
    }

    private sealed class Slot(ChatUploadLimiter l, Guid o, Guid u) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) l.Release(o, u); }
    }

    public bool Allow(Guid user)
    {
        var q = _hits.GetOrAdd(user, _ => new());
        var now = DateTime.UtcNow;
        lock (q)
        {
            while (q.Count > 0 && q.Peek() < now.AddMinutes(-1)) q.Dequeue();
            if (q.Count >= o.UploadsPerMinute) return false;
            q.Enqueue(now);
            return true;
        }
    }
}

/// <summary>
/// Chat fayllari: yuklash (hajm, kengaytma, mazmun va antivirus tekshiruvi; rasm serverda qayta kodlanadi), diskda shifrlangan saqlash,
/// faqat suhbat a'zolariga berish. Yuklangan fayl xabarga bog'lanmaguncha faqat yuklovchiga ko'rinadi.
/// </summary>
public static class ChatFiles
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private const string Octet = "application/octet-stream";

    private static readonly Dictionary<string, string> DisplayTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
        [".rtf"] = "application/rtf",
        [".doc"] = "application/msword",
        [".xls"] = "application/vnd.ms-excel",
        [".ppt"] = "application/vnd.ms-powerpoint",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        [".odt"] = "application/vnd.oasis.opendocument.text",
        [".ods"] = "application/vnd.oasis.opendocument.spreadsheet",
        [".zip"] = "application/zip",
        [".rar"] = "application/vnd.rar",
        [".7z"] = "application/x-7z-compressed",
        [".mp3"] = "audio/mpeg",
        [".mp4"] = "video/mp4",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".heic"] = "image/heic",
        [".svg"] = "image/svg+xml",
    };

    /// <summary>Faqat haqiqiy imzosi rasm bo'lgan fayl rasm sifatida qayta kodlashga beriladi (SVG — hech qachon).</summary>
    internal static bool LooksLikeRaster(ReadOnlySpan<byte> h) =>
        h.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) || h.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
        || h.StartsWith("GIF87a"u8) || h.StartsWith("GIF89a"u8) || (h.Length >= 12 && h.StartsWith("RIFF"u8) && h[8..12].SequenceEqual("WEBP"u8));

    /// <summary>Foydalanuvchi bergan nomdan xavfsiz nom (Hujjatlardagi bilan bir xil qoida): yo'l, boshqaruv va yo'nalish belgilari olib tashlanadi.</summary>
    internal static string SafeName(string? raw)
    {
        var name = (raw ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsControl(ch) || ch is '"' or ':' or '*' or '?' or '<' or '>' or '|' or '\u202E' or '\u202D' or '\u202A' or '\u202B' or '\u202C'
                or '\u2066' or '\u2067' or '\u2068' or '\u2069' or '\u200E' or '\u200F' ? '_' : ch);
        name = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().Trim('.');
        if (name.Length == 0) name = "file";
        if (name.Length > 200)
        {
            var ext = Path.GetExtension(name);
            name = ext.Length is > 0 and <= 16 ? name[..(200 - ext.Length)] + ext : name[..200];
        }
        return name;
    }

    internal static byte[] Aad(Guid id, bool thumb) => [.. id.ToByteArray(), thumb ? (byte)1 : (byte)0];

    public static void MapChatFiles(this RouteGroupBuilder g, IServiceProvider sp)
    {
        var opt = sp.GetRequiredService<ChatFileOptions>();
        g.MapPost("/conversations/{id:guid}/attachments", Upload).RequirePermission("chat.use")
            .Accepts<IFormFile>("multipart/form-data").DisableAntiforgery().DisableRequestTimeout()
            .WithMetadata(new ChatBodyLimit(opt.MaxUploadBytes + 1024 * 1024));
        // Brauzer faylni yuborishdan oldin hajmini tekshirishi uchun (katta faylni proksi uzib qo'yadi — sabab ko'rinmay qoladi)
        g.MapGet("/limits", () => TypedResults.Ok(new ChatLimits(opt.MaxUploadBytes, ChatEndpoints.MaxAttachmentsPerMessage))).RequirePermission("chat.use");
        g.MapDelete("/attachments/{id:guid}", CancelPending).RequirePermission("chat.use");
        g.MapGet("/attachments/{id:guid}", (Guid id, string? download, HttpContext h, ChatStore s, IFileStorage st, ChatCrypto cr, ILoggerFactory lf, CancellationToken ct)
            => Download(id, thumb: false, download is "1" or "true", h, s, st, cr, lf, ct)).RequirePermission("chat.use").DisableRequestTimeout();
        g.MapGet("/attachments/{id:guid}/thumb", (Guid id, HttpContext h, ChatStore s, IFileStorage st, ChatCrypto cr, ILoggerFactory lf, CancellationToken ct)
            => Download(id, thumb: true, false, h, s, st, cr, lf, ct)).RequirePermission("chat.use");
    }

    private static async Task<long?> QuotaBytes(IPlanService plans, ChatFileOptions opt, Guid org, CancellationToken ct)
    {
        var mb = (await plans.Get(org, ct)).Limit("storage_mb") ?? (opt.DefaultQuotaMb > 0 ? opt.DefaultQuotaMb : null);
        return mb is { } m ? m * 1024 * 1024 : null;
    }

    internal static async Task Rejected(NpgsqlDataSource ds, EffectiveAccess a, Guid conv, string name, long size, UploadVerdict v, HttpContext h, CancellationToken ct)
    {
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using (c) await using (tx)
        {
            await AuditLog.Append(c, tx, "chat.upload_rejected", "chat_conversation", conv.ToString(),
                new { extension = AuditExtension(name), size, code = v.Code, signature = v.Rejection == UploadRejection.Malware ? v.Detail : null }, h.Connection.RemoteIpAddress?.ToString(), ct);
            await tx.CommitAsync(ct);
        }
    }

    /// <summary>Auditga faqat qisqa lotincha kengaytma (fayl nomi va arxiv ichidagi nomlar — maxfiy suhbat ma'lumoti, yozilmaydi).</summary>
    internal static string? AuditExtension(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext.Length is >= 2 and <= 11 && ext[1..].All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9') ? ext : null;
    }

    internal static IResult VerdictProblem(UploadVerdict v) => v.Rejection switch
    {
        UploadRejection.ScanUnavailable => Problem(503, "Fayllarni tekshirish xizmati vaqtincha ishlamayapti, keyinroq urinib ko'ring", v.Code),
        UploadRejection.Malware => Problem(422, "Faylda zararli kod aniqlandi — yuborilmadi", v.Code),
        UploadRejection.Executable => Problem(422, "Bu fayl dastur (bajariladigan fayl) — yuborib bo'lmaydi", v.Code),
        UploadRejection.Macro => Problem(422, "Makrosli Office fayllarni yuborib bo'lmaydi", v.Code),
        UploadRejection.ArchiveEncrypted => Problem(422, "Parolli (shifrlangan) arxivni tekshirib bo'lmaydi — yuborilmadi", v.Code),
        UploadRejection.ArchiveBomb => Problem(422, "Arxiv shubhali (juda katta hajmga ochiladi) — yuborilmadi", v.Code),
        UploadRejection.ArchiveBlockedContent => Problem(422, "Arxiv ichida taqiqlangan fayl bor — yuborilmadi", v.Code),
        _ => Problem(422, "Fayl xavfsizlik tekshiruvidan o'tmadi", v.Code ?? "upload_rejected"),
    };

    // ---------- yuklash ----------
    private static async Task<IResult> Upload(Guid id, HttpContext h, ChatStore store, IFileStorage storage, IUploadGuard guard, IImageSanitizer images, ChatCrypto crypto,
        ChatFileOptions opt, ChatOptions co, ChatUploadLimiter rl, IPlanService plans, NpgsqlDataSource ds, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        if (!MediaTypeHeaderValue.TryParse(h.Request.ContentType, out var mt) || !mt.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Problem(400, "multipart/form-data kutilgan");
        var boundary = HeaderUtilities.RemoveQuotes(mt.Boundary).Value;
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 200) return Problem(400, "Multipart chegarasi noto'g'ri");
        if (!rl.Allow(a.UserId)) return Problem(429, "Juda ko'p fayl yuklanyapti, biroz kuting", "rate_limited");
        if (h.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinRequestBodyDataRateFeature>() is { } rate) rate.MinDataRate = ChatUploadLimiter.MinRate;
        using var slot = rl.TryEnter(a.OrgId, a.UserId);
        if (slot is null) return Problem(429, "Bir vaqtda juda ko'p fayl yuklanyapti, biroz kuting", "rate_limited");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(ChatUploadLimiter.UploadTimeout);
        ct = deadline.Token;
        var (pendingErr, pending) = await store.PendingCount(a.OrgId, a.UserId, id, ct);
        if (pendingErr is ChatError.Archived or ChatError.Former) return ChatEndpoints.ReadOnlyProblem(pendingErr);
        if (pendingErr != ChatError.None) return Problem(404, "Suhbat topilmadi");
        if (pending >= co.MaxPendingAttachments) return Problem(429, "Yuborilmagan fayllar juda ko'p — avval yuboring yoki bekor qiling", "too_many_pending");
        var quota = await QuotaBytes(plans, opt, a.OrgId, ct);
        long? remaining = quota is { } q0 ? q0 - await store.StorageUsed(a.OrgId, a.UserId, ct) : null;
        if (remaining <= 0) return Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota");

        string? fileName = null;
        long size = 0;
        var head = new byte[16]; var headLen = 0;
        var work = opt.WorkDir();
        await using var tmp = new FileStream(Path.Combine(work, Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var reader = new MultipartReader(boundary, h.Request.Body) { HeadersLengthLimit = 16 * 1024, HeadersCountLimit = 8 };
        MultipartSection? sec;
        while ((sec = await reader.ReadNextSectionAsync(ct)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(sec.ContentDisposition, out var cd) || !cd.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
                return Problem(400, "Multipart bo'limi noto'g'ri");
            var isFile = cd.FileNameStar.HasValue || cd.FileName.HasValue;
            if (!isFile || (HeaderUtilities.RemoveQuotes(cd.Name).Value ?? "") != "file") return Problem(400, "Faqat bitta \"file\" maydoni kutilgan");
            if (fileName is not null) return Problem(400, "Bitta so'rovda bitta fayl");
            fileName = SafeName(cd.FileNameStar.HasValue ? cd.FileNameStar.Value : HeaderUtilities.RemoveQuotes(cd.FileName).Value);
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (opt.Blocked.Contains(ext)) return Problem(400, $"\"{ext}\" turidagi fayllarni yuborib bo'lmaydi", "blocked_type");
            var buf = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                int n;
                while ((n = await sec.Body.ReadAsync(buf.AsMemory(0, 81920), ct)) > 0)
                {
                    size += n;
                    if (size > opt.MaxUploadBytes) return Problem(413, $"Fayl {opt.MaxUploadMb} MB dan katta bo'lmasligi kerak", "file_too_large");
                    if (remaining is { } rem && size > rem) return Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota");
                    if (headLen < head.Length) { var k = Math.Min(n, head.Length - headLen); Array.Copy(buf, 0, head, headLen, k); headLen += k; }
                    await tmp.WriteAsync(buf.AsMemory(0, n), ct);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buf); }
        }
        if (fileName is null) return Problem(400, "Fayl yuborilmadi");
        if (size == 0) return Problem(400, "Fayl bo'sh");
        await tmp.FlushAsync(ct);

        // Xavfsizlik: mazmun (kengaytmadan qat'i nazar) + antivirus. Rad etilsa — audit, hech narsa saqlanmaydi.
        var verdict = await guard.CheckAsync(tmp, fileName, ct);
        if (!verdict.Allowed)
        {
            await Rejected(ds, a, id, fileName, size, verdict, h, CancellationToken.None);
            return VerdictProblem(verdict);
        }

        // Rasm: serverda qayta kodlanadi (EXIF/GPS va yashirin qo'shimchalar yo'qoladi). Dekodlanmasa — oddiy fayl.
        SanitizedImage? img = null;
        if (LooksLikeRaster(head.AsSpan(0, headLen)))
        {
            tmp.Position = 0;
            try { img = await images.SanitizeAsync(tmp, ct, TimeSpan.FromSeconds(30)); }
            catch (TimeoutException) { return Problem(503, "Server band — rasmni biroz keyin qayta yuboring", "busy"); }
        }
        var attId = Guid.NewGuid();
        var name = fileName;
        string kind, contentType;
        if (img is not null)
        {
            kind = "image"; contentType = img.ContentType;
            if (contentType == "image/webp" && !Path.GetExtension(name).Equals(".webp", StringComparison.OrdinalIgnoreCase))
                name = SafeName(Path.GetFileNameWithoutExtension(name) + ".webp");
        }
        else
        {
            kind = "file";
            contentType = DisplayTypes.GetValueOrDefault(Path.GetExtension(name), Octet);
        }
        var storedSize = img?.Image.LongLength ?? size;
        if (remaining is { } rem2 && storedSize + (img?.Thumbnail.LongLength ?? 0) > rem2) return Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota");

        var fileKey = crypto.FileKey(a.OrgId);
        var key = StorageKeys.OrgPrefix(a.OrgId) + "chat/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        string? thumbKey = img is null ? null : key + "-t";
        try
        {
            if (img is not null) await PutEncrypted(storage, key, new MemoryStream(img.Image, writable: false), img.Image.LongLength, fileKey, Aad(attId, false), work, ct);
            else { tmp.Position = 0; await PutEncrypted(storage, key, tmp, size, fileKey, Aad(attId, false), work, ct); }
            if (img is not null) await PutEncrypted(storage, thumbKey!, new MemoryStream(img.Thumbnail, writable: false), img.Thumbnail.LongLength, fileKey, Aad(attId, true), work, ct);

            var err = await store.AddAttachment(a.OrgId, a.UserId, id, new(attId, kind, name, contentType, storedSize, img?.Width, img?.Height, key, thumbKey,
                img?.Thumbnail.LongLength), quota, co.MaxPendingAttachments, ct);
            if (err != ChatError.None)
            {
                await ChatEndpoints.DeleteFiles(storage, lf, thumbKey is null ? [key] : [key, thumbKey]);
                return err switch
                {
                    ChatError.Quota => Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota"),
                    ChatError.TooMany => Problem(429, "Yuborilmagan fayllar juda ko'p — avval yuboring yoki bekor qiling", "too_many_pending"),
                    ChatError.Archived or ChatError.Former => ChatEndpoints.ReadOnlyProblem(err),
                    _ => Problem(404, "Suhbat topilmadi"),
                };
            }
        }
        catch
        {
            await ChatEndpoints.DeleteFiles(storage, lf, thumbKey is null ? [key] : [key, thumbKey]);
            throw;
        }
        return Results.Json(new AttachmentView(attId, kind, name, contentType, storedSize, img?.Width, img?.Height, img is not null), statusCode: 201);
    }

    /// <summary>Ochiq matnni bo'laklab shifrlab vaqtinchalik faylga yozadi, so'ng saqlashga (aniq uzunlik bilan) beradi.</summary>
    internal static async Task PutEncrypted(IFileStorage storage, string key, Stream plain, long plainLength, byte[] fileKey, byte[] aad, string work, CancellationToken ct)
    {
        await using var enc = new FileStream(Path.Combine(work, Guid.NewGuid().ToString("N") + ".enc"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await FileCipher.EncryptAsync(plain, enc, fileKey, aad, ct);
        await enc.FlushAsync(ct);
        if (enc.Length != FileCipher.EncryptedLength(plainLength)) throw new InvalidOperationException("Shifrlangan fayl uzunligi kutilganidek emas");
        enc.Position = 0;
        await storage.PutAsync(key, enc, enc.Length, Octet, ct);
    }

    private static async Task<IResult> CancelPending(Guid id, HttpContext h, ChatStore store, IFileStorage storage, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        var keys = await store.DeletePending(a.OrgId, a.UserId, id, ct);
        if (keys is null) return Problem(404, "Fayl topilmadi");
        await ChatEndpoints.DeleteFiles(storage, lf, keys);
        return Results.NoContent();
    }

    // ---------- yuklab olish ----------
    private static async Task<IResult> Download(Guid id, bool thumb, bool forceDownload, HttpContext h, ChatStore store, IFileStorage storage, ChatCrypto crypto, ILoggerFactory lf, CancellationToken ct)
    {
        var a = h.Access();
        var f = await store.GetAttachment(a.OrgId, a.UserId, id, ct);
        if (f is null) return Problem(404, "Fayl topilmadi");
        var key = thumb ? f.ThumbKey : f.StorageKey;
        if (key is null) return Problem(404, "Kichik rasm yo'q");
        var raw = await storage.OpenReadAsync(key, ct);
        if (raw is null) { lf.CreateLogger("Chat").LogWarning("Chat fayli saqlashda topilmadi: {AttachmentId}", id); return Problem(404, "Fayl topilmadi", "file_missing"); }
        var stream = FileCipher.OpenDecrypt(raw, crypto.FileKey(a.OrgId), Aad(id, thumb));
        h.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        h.Response.Headers["X-Content-Type-Options"] = "nosniff";
        h.Response.Headers["X-Download-Options"] = "noopen";
        h.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        // Kesh: umumiy "no-store" qoladi — a'zolikdan chiqqan odam brauzer keshidan ham ololmasin
        // Faqat serverda qayta kodlangan rasm brauzerda ko'rsatiladi; qolgan hammasi — yuklab olish (o'z turi bilan berilmaydi)
        var inline = f.Kind == "image" && !forceDownload;
        var type = f.Kind == "image" ? (thumb ? "image/webp" : f.ContentType) : Octet;
        if (!thumb) h.Response.ContentLength = f.Size;
        return inline ? Results.Stream(stream, type, enableRangeProcessing: false) : Results.File(stream, type, f.Name, enableRangeProcessing: false);
    }
}

using System.Buffers;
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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>Storage:* sozlamalari. Hammasi muhitdan o'zgartiriladi (Storage__MaxUploadMb va h.k.).</summary>
public sealed class StorageOptions
{
    /// <summary>"local" (standart) yoki "s3".</summary>
    public string Provider { get; set; } = "local";
    public LocalStorageOptions Local { get; set; } = new();
    public S3Options S3 { get; set; } = new();
    /// <summary>Bitta faylning eng katta hajmi.</summary>
    public long MaxUploadMb { get; set; } = 25;
    /// <summary>Tarifda "storage_mb" limiti bo'lmasa korxona kvotasi. 0 — cheksiz.</summary>
    public long DefaultQuotaMb { get; set; } = 1024;
    /// <summary>Yuklab bo'lmaydigan kengaytmalar (vergul bilan).</summary>
    public string BlockedExtensions { get; set; } = ".exe,.bat,.cmd,.com,.msi,.scr,.ps1,.vbs,.js,.mjs,.jar,.dll,.sh,.apk,.lnk,.hta";
    /// <summary>Yuklash mumkin, lekin faqat "application/octet-stream" sifatida yuklab olinadi (brauzerda hech qachon ochilmaydi).</summary>
    public string ForceDownloadExtensions { get; set; } = ".html,.htm,.xhtml,.svg,.xml,.mht,.mhtml,.php";
    /// <summary>Vaqtinchalik fayllar (yuklash, eksport yig'ish) katalogi. Bo'sh — tizim temp katalogi.</summary>
    public string? TempDir { get; set; }

    public long MaxUploadBytes => Math.Max(1, MaxUploadMb) * 1024 * 1024;
    public static HashSet<string> Split(string s) =>
        s.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
         .Select(e => (e.StartsWith('.') ? e : "." + e).ToLowerInvariant()).ToHashSet();
    public string WorkDir(string sub) => Directory.CreateDirectory(Path.Combine(string.IsNullOrWhiteSpace(TempDir) ? Path.GetTempPath() : TempDir, sub)).FullName;
}

public sealed class LocalStorageOptions
{
    public string Root { get; set; } = "/var/lib/crm/files";
}

/// <summary>Endpoint uchun so'rov tanasi chegarasi (Program.cs dagi umumiy 1 MB cheklov o'rniga).</summary>
public sealed class BodySizeLimit(long max) : IRequestSizeLimitMetadata
{
    public long? MaxRequestBodySize => max;
}

/// <summary>
/// Hujjat fayllari: yuklash (oqim bilan, hajm va kvota cheklovi), yuklab olish (har doim attachment), o'chirish.
/// Ruxsatlar: documents.read / documents.write / documents.delete, ko'lam filtri — umumiy ScopeFilter.
/// </summary>
public sealed class DocumentFiles(NpgsqlDataSource ds, IFileStorage storage, StorageOptions opt, IPlanService plans, IUploadGuard guard, ILogger<DocumentFiles> log)
{
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static IResult Problem(int status, string title, string? code, string? detail) => Results.Json(new { title, status, code, detail }, statusCode: status);

    /// <summary>Yuklash himoyasi rad etganda foydalanuvchiga ko'rinadigan matn.</summary>
    internal static (int Status, string Title) RejectionMessage(UploadVerdict v) => v.Rejection switch
    {
        UploadRejection.ScanUnavailable => (503, "Fayllarni tekshirish xizmati vaqtincha ishlamayapti, keyinroq urinib ko'ring"),
        UploadRejection.Malware => (422, "Faylda zararli kod aniqlandi — yuklanmadi"),
        UploadRejection.Executable => (422, "Bu fayl dastur (bajariladigan fayl) — yuklab bo'lmaydi"),
        UploadRejection.Macro => (422, "Makrosli Office fayllarni yuklab bo'lmaydi"),
        UploadRejection.ArchiveBlockedContent when v.Detail is { } d && d.StartsWith('.') => (422, $"\"{d}\" turidagi fayllarni yuklab bo'lmaydi"),
        UploadRejection.ArchiveBlockedContent when v.Detail?.EndsWith("malformed", StringComparison.Ordinal) == true => (422, "Fayl buzilgan yoki ichiga boshqa ma'lumot qo'shilgan arxiv — yuklanmadi"),
        UploadRejection.ArchiveBlockedContent when v.Detail?.EndsWith("uninspectable", StringComparison.Ordinal) == true
            => (422, "Bu arxiv turini tekshirib bo'lmaydi (antivirus o'chiq) — yuklanmadi"),
        UploadRejection.ArchiveBlockedContent => (422, "Arxiv ichida taqiqlangan turdagi fayl bor yoki arxiv buzilgan — yuklanmadi"),
        UploadRejection.ArchiveBomb => (422, "Arxiv shubhali: ochilganda haddan tashqari katta yoki fayllari juda ko'p — yuklanmadi"),
        UploadRejection.ArchiveEncrypted => (422, "Parolli (shifrlangan) arxiv yoki hujjatni tekshirib bo'lmaydi — parolsiz yuklang"),
        _ => (422, "Fayl yuklanmadi"),
    };
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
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
    };
    private const string Octet = "application/octet-stream";

    /// <summary>Faqat haqiqiy imzosi mos kelgan PDF/rasm "ko'rish mumkin" turini oladi; qolgani — kengaytma bo'yicha yoki octet-stream.</summary>
    internal static string DetectType(string ext, ReadOnlySpan<byte> head, HashSet<string> forceDownload)
    {
        if (forceDownload.Contains(ext) || !Types.TryGetValue(ext, out var t)) return Octet;
        var ok = t switch
        {
            "application/pdf" => head.StartsWith("%PDF-"u8),
            "image/png" => head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
            "image/jpeg" => head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
            "image/gif" => head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8),
            "image/webp" => head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8),
            _ => true,
        };
        return ok ? t : Octet;
    }

    /// <summary>Foydalanuvchi bergan nomdan xavfsiz nom: yo'l qismlari, boshqaruv va taqiqlangan belgilar olib tashlanadi.</summary>
    internal static string SafeName(string? raw)
    {
        var name = (raw ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsControl(ch) || ch is '"' or ':' or '*' or '?' or '<' or '>' or '|' or '\u202E' or '\u200E' or '\u200F' ? '_' : ch);
        name = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().Trim('.');
        if (name.Length == 0) name = "file";
        if (name.Length > 200)
        {
            var ext = Path.GetExtension(name);
            name = ext.Length is > 0 and <= 16 ? name[..(200 - ext.Length)] + ext : name[..200];
        }
        return name;
    }

    private async Task<long?> QuotaBytes(Guid org, CancellationToken ct)
    {
        var mb = (await plans.Get(org, ct)).Limit("storage_mb") ?? (opt.DefaultQuotaMb > 0 ? opt.DefaultQuotaMb : null);
        return mb is { } m ? m * 1024 * 1024 : null;
    }

    private static async Task<long> UsedBytes(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select coalesce(sum(size), 0)::bigint + chat_storage_used() from documents where storage_key is not null and deleted_at is null", c, tx);
        return (long)(await q.ExecuteScalarAsync(ct))!;
    }

    public async Task<IResult> Storage(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        return Results.Ok(new
        {
            usedBytes = await UsedBytes(c, tx, ct),
            limitBytes = await QuotaBytes(a.OrgId, ct),
            maxUploadBytes = opt.MaxUploadBytes,
            blockedExtensions = StorageOptions.Split(opt.BlockedExtensions).Order(),
            forceDownloadExtensions = StorageOptions.Split(opt.ForceDownloadExtensions).Order(),
            provider = storage.Provider,
        });
    }

    private static async Task<string?> ReadField(MultipartSection s, CancellationToken ct)
    {
        var buf = new byte[2048];
        var n = 0;
        int r;
        while ((r = await s.Body.ReadAsync(buf.AsMemory(n), ct)) > 0) { n += r; if (n == buf.Length) return null; }
        return Encoding.UTF8.GetString(buf, 0, n).Trim();
    }

    // ---------- yuklash ----------
    public async Task<IResult> Upload(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        if (!MediaTypeHeaderValue.TryParse(h.Request.ContentType, out var mt) || !mt.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Problem(400, "multipart/form-data kutilgan");
        var boundary = HeaderUtilities.RemoveQuotes(mt.Boundary).Value;
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 200) return Problem(400, "Multipart chegarasi noto'g'ri");
        var quota = await QuotaBytes(a.OrgId, ct);
        var blocked = StorageOptions.Split(opt.BlockedExtensions);
        var forced = StorageOptions.Split(opt.ForceDownloadExtensions);
        long? remaining = null;
        if (quota is { } qq)
        {
            var (c0, t0) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
            await using (c0) await using (t0) remaining = qq - await UsedBytes(c0, t0, ct);
            if (remaining <= 0) return Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota");
        }

        string? title = null, fileName = null, sha = null;
        Guid? customerId = null, dealId = null;
        long size = 0;
        var head = new byte[16]; var headLen = 0;
        var tmpPath = Path.Combine(opt.WorkDir("uploads"), Guid.NewGuid().ToString("N"));
        await using var tmp = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var reader = new MultipartReader(boundary, h.Request.Body) { HeadersLengthLimit = 16 * 1024, HeadersCountLimit = 8 };
        MultipartSection? s;
        while ((s = await reader.ReadNextSectionAsync(ct)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(s.ContentDisposition, out var cd) || !cd.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
                return Problem(400, "Multipart bo'limi noto'g'ri");
            var isFile = cd.FileNameStar.HasValue || cd.FileName.HasValue;
            var field = HeaderUtilities.RemoveQuotes(cd.Name).Value ?? "";
            if (isFile)
            {
                if (fileName is not null) return Problem(400, "Bitta so'rovda bitta fayl");
                fileName = SafeName(cd.FileNameStar.HasValue ? cd.FileNameStar.Value : HeaderUtilities.RemoveQuotes(cd.FileName).Value);
                var ext = Path.GetExtension(fileName).ToLowerInvariant();
                if (blocked.Contains(ext)) return Problem(400, $"\"{ext}\" turidagi fayllarni yuklab bo'lmaydi", "blocked_type");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buf = ArrayPool<byte>.Shared.Rent(81920);
                try
                {
                    int n;
                    while ((n = await s.Body.ReadAsync(buf.AsMemory(0, 81920), ct)) > 0)
                    {
                        size += n;
                        if (size > opt.MaxUploadBytes) return Problem(413, $"Fayl {opt.MaxUploadMb} MB dan katta bo'lmasligi kerak", "file_too_large");
                        if (remaining is { } rem && size > rem) return Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota");
                        if (headLen < head.Length) { var k = Math.Min(n, head.Length - headLen); Array.Copy(buf, 0, head, headLen, k); headLen += k; }
                        hash.AppendData(buf, 0, n);
                        await tmp.WriteAsync(buf.AsMemory(0, n), ct);
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(buf); }
                sha = Convert.ToHexStringLower(hash.GetHashAndReset());
                continue;
            }
            var value = await ReadField(s, ct);
            if (value is null) return Problem(400, $"{field} juda uzun");
            switch (field)
            {
                case "title": if (value.Length > 300 || value.Contains('\0')) return Problem(400, "title juda uzun"); title = value.Length > 0 ? value : null; break;
                case "customerId": if (value.Length > 0) { if (!Guid.TryParse(value, out var g)) return Problem(400, "customerId UUID bo'lishi kerak"); customerId = g; } break;
                case "dealId": if (value.Length > 0) { if (!Guid.TryParse(value, out var g)) return Problem(400, "dealId UUID bo'lishi kerak"); dealId = g; } break;
                default: return Problem(400, $"Noma'lum maydon: {field}");
            }
        }
        if (fileName is null) return Problem(400, "Fayl yuborilmadi");
        if (size == 0) return Problem(400, "Fayl bo'sh");

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var contentType = DetectType(extension, head.AsSpan(0, headLen), forced);
        var type = extension.Length > 1 ? extension[1..].ToUpperInvariant() : "FILE";
        if (type.Length > 30) type = type[..30];

        // Zararli/xavfli fayl saqlashga umuman tushmaydi: ichki tekshiruv + antivirus (ishlamasa — rad, 503)
        var verdict = await guard.CheckAsync(tmp, fileName, ct);
        if (!verdict.Allowed)
        {
            // Audit mijoz uzilsa ham yoziladi (CancellationToken.None)
            var (c1, t1) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), CancellationToken.None);
            await using (c1) await using (t1)
            {
                await AuditLog.Append(c1, t1, "document.upload_rejected", "document", null,
                    new { fileName, size, code = verdict.Code, detail = verdict.Detail }, Ip(h), CancellationToken.None);
                await t1.CommitAsync(CancellationToken.None);
            }
            var (status, msg) = RejectionMessage(verdict);
            return Problem(status, msg, verdict.Code, verdict.Detail);
        }

        // Avval saqlashga (bazada qulf ushlab turmaslik uchun), keyin qulf ostida kvotani qayta tekshirib yoziladi
        var key = StorageKeys.NewDocument(a.OrgId);
        tmp.Position = 0;
        await storage.PutAsync(key, tmp, size, contentType, ct);
        var id = Guid.NewGuid();
        try
        {
            var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
            await using var _ = c; await using var __ = tx;
            await using (var l = new NpgsqlCommand("select pg_advisory_xact_lock(hashtextextended(@o::text, 29))", c, tx))
            { l.Parameters.AddWithValue("o", a.OrgId.ToString()); await l.ExecuteNonQueryAsync(ct); }
            // Bog'lanadigan mijoz/bitim chaqiruvchiga ko'rinishi shart (yo'q va ko'rinmaydigan — bir xil javob)
            if ((customerId is { } cid && !await ResourceEngine.CustomerReadable(c, tx, a, cid, ct)) ||
                (dealId is { } did && !await ResourceEngine.DealReadable(c, tx, a, did, ct)))
            {
                await storage.DeleteAsync(key, CancellationToken.None);
                return Problem(400, "Bog'langan yozuv topilmadi yoki sizga ko'rinmaydi", "bad_reference");
            }
            if (quota is { } q && await UsedBytes(c, tx, ct) + size > q)
            {
                await storage.DeleteAsync(key, CancellationToken.None);
                return Problem(402, "Fayl joyi kvotasi tugadi", "storage_quota");
            }
            await using (var ins = new NpgsqlCommand("""
                insert into documents(id, org_id, owner_user_id, team_id, title, type, size, status, customer_id, deal_id, storage_key, content_type, file_name, sha256)
                values (@id, @o, @u, @team, @title, @type, @size, 'Active', @cust, @deal, @key, @ct, @name, @sha)
                """, c, tx))
            {
                ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("o", a.OrgId); ins.Parameters.AddWithValue("u", a.UserId);
                ins.Parameters.AddWithValue("team", (object?)a.TeamId ?? DBNull.Value);
                ins.Parameters.AddWithValue("title", title ?? (fileName.Length > 300 ? fileName[..300] : fileName));
                ins.Parameters.AddWithValue("type", type); ins.Parameters.AddWithValue("size", size);
                ins.Parameters.AddWithValue("cust", (object?)customerId ?? DBNull.Value); ins.Parameters.AddWithValue("deal", (object?)dealId ?? DBNull.Value);
                ins.Parameters.AddWithValue("key", key); ins.Parameters.AddWithValue("ct", contentType);
                ins.Parameters.AddWithValue("name", fileName); ins.Parameters.AddWithValue("sha", sha!);
                await ins.ExecuteNonQueryAsync(ct);
            }
            await AuditLog.Append(c, tx, "document.uploaded", "document", id.ToString(), new { fileName, size, contentType }, Ip(h), ct);
            var json = await ResourceEngine.FetchOne(Resources.Documents, c, tx, id, new AccessGrant(a.OrgId, a.UserId, Scope.Org, a.TeamIds), ct);
            await tx.CommitAsync(ct);
            return Results.Content(json ?? "{}", "application/json; charset=utf-8", Encoding.UTF8, 201);
        }
        catch (Exception e)
        {
            try { await storage.DeleteAsync(key, CancellationToken.None); } catch (Exception de) { log.LogWarning(de, "Yuklangan fayl qaytarib o'chirilmadi"); }
            if (e is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }) return Problem(400, "Bog'langan yozuv topilmadi", "bad_reference");
            throw;
        }
    }

    // ---------- yuklab olish ----------
    public async Task<IResult> Download(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("documents.read");
        string key, name, type;
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using (c) await using (tx)
        {
            await using var q = new NpgsqlCommand($"select storage_key, file_name, content_type from documents t where t.id=@id and t.deleted_at is null and t.storage_key is not null and {ScopeFilter.Where(grant, "t")}", c, tx);
            q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return Problem(404, "Topilmadi");
            key = r.GetString(0); name = r.IsDBNull(1) ? "file" : r.GetString(1); type = r.IsDBNull(2) ? Octet : r.GetString(2);
        }
        // Sozlama keyin o'zgargan bo'lsa ham: xavfli kengaytma hech qachon o'z turi bilan berilmaydi
        if (StorageOptions.Split(opt.ForceDownloadExtensions).Contains(Path.GetExtension(name).ToLowerInvariant())) type = Octet;
        var stream = await storage.OpenReadAsync(key, ct);
        if (stream is null) { log.LogWarning("Hujjat fayli saqlashda topilmadi: {DocumentId}", id); return Problem(404, "Fayl topilmadi", "file_missing"); }
        h.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        h.Response.Headers["X-Download-Options"] = "noopen";
        return Results.File(stream, type, SafeName(name), enableRangeProcessing: false);
    }

    // ---------- o'chirish ----------
    public async Task<IResult> Delete(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access(); var grant = a.Grant("documents.delete");
        string? key; string? name; long size;
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using (c) await using (tx)
        {
            await using var q = new NpgsqlCommand($"""
                with old as (select t.id, t.storage_key, t.file_name, t.size from documents t
                              where t.id=@id and t.deleted_at is null and {ScopeFilter.Where(grant, "t")} for update)
                update documents d set deleted_at=now(), updated_at=now(), row_version=d.row_version+1, storage_key=null
                  from old where d.id = old.id returning old.storage_key, old.file_name, old.size
                """, c, tx);
            q.Parameters.AddWithValue("id", id); ScopeFilter.Bind(q, grant);
            await using (var r = await q.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct)) return Problem(404, "Topilmadi");
                key = r.IsDBNull(0) ? null : r.GetString(0); name = r.IsDBNull(1) ? null : r.GetString(1); size = r.GetInt64(2);
            }
            await AuditLog.Append(c, tx, "document.deleted", "document", id.ToString(), new { fileName = name, size = key is null ? 0 : size }, Ip(h), ct);
            await tx.CommitAsync(ct);
        }
        if (key is not null)
        {
            try { await storage.DeleteAsync(key, CancellationToken.None); }
            catch (Exception e) { log.LogWarning(e, "Hujjat fayli saqlashdan o'chirilmadi: {DocumentId}", id); } // korxona tozalanganda prefiks bilan o'chadi
        }
        return Results.NoContent();
    }
}

public static class DocumentFileEndpoints
{
    /// <summary>Saqlash provayderi sozlamadan tanlanadi: Storage:Provider = local | s3.</summary>
    public static IServiceCollection AddDocumentStorage(this IServiceCollection s, IConfiguration cfg, IHostEnvironment env)
    {
        var opt = cfg.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions();
        s.AddSingleton(opt);
        switch (opt.Provider.Trim().ToLowerInvariant())
        {
            case "local":
                s.AddSingleton<IFileStorage>(new LocalFileStorage(opt.Local.Root));
                break;
            case "s3":
                if (!env.IsEnvironment("Testing")) opt.S3.Validate();
                s.AddHttpClient("s3", c => c.Timeout = TimeSpan.FromMinutes(10));
                s.AddSingleton<IFileStorage>(sp => new S3FileStorage(sp.GetRequiredService<IHttpClientFactory>().CreateClient("s3"), opt.S3));
                break;
            default:
                throw new InvalidOperationException("Storage__Provider: local yoki s3");
        }
        s.AddSingleton<DocumentFiles>();
        return s;
    }

    public static void MapDocumentFiles(this IEndpointRouteBuilder api)
    {
        api.MapGet("/documents/storage", (HttpContext h, DocumentFiles s, CancellationToken ct) => s.Storage(h, ct)).RequirePermission("documents.read");
        api.MapPost("/documents/upload", (HttpContext h, DocumentFiles s, CancellationToken ct) => s.Upload(h, ct))
            .Accepts<IFormFile>("multipart/form-data")
            .RequirePermission("documents.write").DisableAntiforgery().DisableRequestTimeout()
            .WithMetadata(new BodySizeLimit(api.ServiceProvider.GetRequiredService<StorageOptions>().MaxUploadBytes + 1024 * 1024));
        api.MapGet("/documents/{id:guid}/file", (Guid id, HttpContext h, DocumentFiles s, CancellationToken ct) => s.Download(id, h, ct))
            .RequirePermission("documents.read").DisableRequestTimeout();
        api.MapDelete("/documents/{id:guid}", (Guid id, HttpContext h, DocumentFiles s, CancellationToken ct) => s.Delete(id, h, ct)).RequirePermission("documents.delete");
    }
}

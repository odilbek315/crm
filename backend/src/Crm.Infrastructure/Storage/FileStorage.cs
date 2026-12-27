using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Crm.Infrastructure.Storage;

/// <summary>
/// Fayl saqlash (hujjatlar, eksport arxivlari). Kalitlar faqat server tomonida yaratiladi (<see cref="StorageKeys"/>):
/// korxona prefiksi + tasodifiy nom. Foydalanuvchi bergan nom/yo'l hech qachon kalitga tushmaydi.
/// </summary>
public interface IFileStorage
{
    string Provider { get; }
    /// <summary>Faylni yozadi (bor bo'lsa almashtiradi). <paramref name="length"/> — aniq bayt soni.</summary>
    Task PutAsync(string key, Stream content, long length, string contentType, CancellationToken ct = default);
    /// <summary>O'qish uchun oqim; fayl bo'lmasa null.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default);
    /// <summary>Faylni o'chiradi (bo'lmasa xato emas).</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);
    /// <summary>Prefiks ostidagi hamma faylni o'chiradi (korxona butunlay o'chirilganda).</summary>
    Task DeletePrefixAsync(string prefix, CancellationToken ct = default);
}

public static partial class StorageKeys
{
    [GeneratedRegex("^[a-z0-9][a-z0-9/_.-]{0,500}$")]
    private static partial Regex ValidRe();

    public static string OrgPrefix(Guid org) => $"orgs/{org:N}/";
    public static string NewDocument(Guid org) => $"orgs/{org:N}/docs/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";
    public static string Export(Guid org, Guid exportId) => $"orgs/{org:N}/exports/{exportId:N}.zip";
    /// <summary>Profil rasmi: foydalanuvchiga tegishli (korxonaga emas), har yuklashda yangi tasodifiy nom.</summary>
    public static string NewAvatar(Guid user) => $"users/{user:N}/avatar-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";

    /// <summary>Kalit faqat kichik lotin harf, raqam va / _ . - dan iborat; ".." va "//" yo'q.</summary>
    public static void Validate(string key)
    {
        if (!ValidRe().IsMatch(key) || key.Contains("..", StringComparison.Ordinal) || key.Contains("//", StringComparison.Ordinal))
            throw new ArgumentException("Noto'g'ri saqlash kaliti", nameof(key));
    }
}

/// <summary>Lokal disk (standart). Ildiz katalog: Storage:Local:Root (konteynerda nomlangan volume).</summary>
public sealed class LocalFileStorage(string root) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(root);
    public string Provider => "local";

    private string PathOf(string key)
    {
        StorageKeys.Validate(key);
        var full = Path.GetFullPath(Path.Combine(_root, key.TrimEnd('/')));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Kalit ildizdan tashqarida", nameof(key));
        return full;
    }

    public async Task PutAsync(string key, Stream content, long length, string contentType, CancellationToken ct = default)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".part-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        try
        {
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await content.CopyToAsync(fs, ct);
                await fs.FlushAsync(ct);
            }
            File.Move(tmp, path, overwrite: true); // yarim yozilgan fayl hech qachon asosiy nom bilan ko'rinmaydi
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        Stream? s = File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
        return Task.FromResult(s);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public Task DeletePrefixAsync(string prefix, CancellationToken ct = default)
    {
        if (!prefix.EndsWith('/')) throw new ArgumentException("Prefiks '/' bilan tugashi kerak", nameof(prefix));
        var dir = PathOf(prefix);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        return Task.CompletedTask;
    }
}

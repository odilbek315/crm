namespace Crm.Infrastructure.Uploads;

/// <summary>Fayl nima sababdan rad etildi. <see cref="None"/> — ruxsat.</summary>
public enum UploadRejection { None, Malware, Executable, Macro, ArchiveBlockedContent, ArchiveBomb, ArchiveEncrypted, ScanUnavailable }

/// <summary>
/// Yuklash tekshiruvi natijasi. <see cref="Code"/> — API javobidagi barqaror kod
/// ("malware_detected", "executable_blocked", "macro_blocked", "archive_blocked", "archive_bomb", "archive_encrypted", "scan_unavailable").
/// <see cref="Detail"/> — ClamAV imzosi yoki arxivdagi aybdor fayl nomi (tozalangan, qisqartirilgan); fayl mazmuni hech qachon emas.
/// </summary>
public sealed record UploadVerdict(bool Allowed, UploadRejection Rejection, string? Code, string? Detail)
{
    public static UploadVerdict Ok { get; } = new(true, UploadRejection.None, null, null);

    public static UploadVerdict Reject(UploadRejection r, string? detail = null) => new(false, r, CodeOf(r), Clean(detail));

    public static string? CodeOf(UploadRejection r) => r switch
    {
        UploadRejection.None => null,
        UploadRejection.Malware => "malware_detected",
        UploadRejection.Executable => "executable_blocked",
        UploadRejection.Macro => "macro_blocked",
        UploadRejection.ArchiveBlockedContent => "archive_blocked",
        UploadRejection.ArchiveBomb => "archive_bomb",
        UploadRejection.ArchiveEncrypted => "archive_encrypted",
        UploadRejection.ScanUnavailable => "scan_unavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    /// <summary>Tafsilot logga, auditga va javobga tushadi: boshqaruv/yo'nalish belgilari olib tashlanadi, 160 belgigacha.</summary>
    internal static string? Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var sb = new System.Text.StringBuilder(Math.Min(s.Length, 160));
        foreach (var ch in s)
        {
            if (sb.Length >= 160) { sb.Append('…'); break; }
            var cat = char.GetUnicodeCategory(ch);
            sb.Append(char.IsControl(ch) || cat is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Surrogate
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator ? '_' : ch);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Yuklangan faylni saqlashdan oldin tekshiradi: ichki tekshiruv (dastur, makros, arxiv) va antivirus (ClamAV).
/// Antivirus majburiy rejimda ishlamasa — fayl O'TKAZILMAYDI (<see cref="UploadRejection.ScanUnavailable"/>).
/// Singleton, oqimlar bo'yicha xavfsiz.
/// </summary>
public interface IUploadGuard
{
    /// <summary>
    /// content: seek qilinadigan oqim, istalgan joyda (tekshiruv 0 ga qaytaradi va oxirida ham 0 da qoldiradi).
    /// safeFileName: allaqachon tozalangan ko'rinadigan nom (kengaytmasi muhim).
    /// </summary>
    Task<UploadVerdict> CheckAsync(Stream content, string safeFileName, CancellationToken ct);
}

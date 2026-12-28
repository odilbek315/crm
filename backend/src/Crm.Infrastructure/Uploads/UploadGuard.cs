using Microsoft.Extensions.Logging;

namespace Crm.Infrastructure.Uploads;

/// <summary>
/// Tartib: nom kengaytmasi (UploadSafety:ArchiveBlockedExtensions) → <see cref="FileInspector"/> (tez, mahalliy) → ClamAV (Antivirus:Mode=required bo'lsa).
/// Antivirus javob bermasa, vaqt tugasa yoki xato qaytarsa — <see cref="UploadRejection.ScanUnavailable"/> (tekshirilmagan fayl o'tmaydi).
/// Holatsiz singleton; oqimlar bo'yicha xavfsiz.
/// </summary>
public sealed class UploadGuard(FileInspector inspector, IMalwareScanner scanner, AntivirusOptions av, UploadSafetyOptions opt, ILogger<UploadGuard> log) : IUploadGuard
{
    private readonly AntivirusMode _mode = av.ParsedMode;
    private readonly HashSet<string> _blocked = opt.BlockedSet();

    /// <summary>Nom bo'yicha: makrosli Office — Macro, boshqa taqiqlangan tur (.iso, .reg, .chm ...) — ArchiveBlockedContent (detail = kengaytma).</summary>
    internal UploadVerdict? ByName(string safeFileName)
    {
        // Windows oxiridagi nuqta/bo'shliqni tashlaydi ("x.iso." → x.iso)
        var ext = Path.GetExtension(safeFileName.TrimEnd('.', ' ')).ToLowerInvariant();
        if (ext.Length < 2 || !_blocked.Contains(ext)) return null;
        return UploadVerdict.Reject(UploadSafetyOptions.MacroExtensions.Contains(ext) ? UploadRejection.Macro : UploadRejection.ArchiveBlockedContent, ext);
    }

    /// <summary>Logga yoziladigan yagona nom qismi: qisqa [a-z0-9] kengaytma (".pdf"), boshqasi — null.</summary>
    public static string? LogExtension(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return null;
        var ext = Path.GetExtension(fileName.TrimEnd('.', ' ')).ToLowerInvariant();
        if (ext.Length is < 2 or > 11) return null;
        foreach (var ch in ext.AsSpan(1))
            if (ch is not (>= 'a' and <= 'z' or >= '0' and <= '9')) return null;
        return ext;
    }

    public async Task<UploadVerdict> CheckAsync(Stream content, string safeFileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanSeek || !content.CanRead) throw new ArgumentException("Oqim o'qiladigan va seek qilinadigan bo'lishi kerak", nameof(content));
        try
        {
            var v = ByName(safeFileName) ?? inspector.Inspect(content, safeFileName, allowOpaqueArchives: _mode == AntivirusMode.Required);
            if (!v.Allowed)
            {
                // Fayl va arxiv ichidagi yozuv nomlari — shaxsiy (chat) ma'lumot: logga faqat kengaytma va kod yoziladi
                log.LogWarning("Yuklash rad etildi: {Code}, kengaytma {Ext}", v.Code, LogExtension(safeFileName));
                return v;
            }
            if (_mode == AntivirusMode.Off) return UploadVerdict.Ok;

            content.Position = 0;
            ScanResult r;
            try { r = await scanner.ScanAsync(content, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e)
            {
                log.LogError(e, "Antivirus tekshiruvi xato bilan tugadi");
                r = new ScanResult(ScanStatus.Error, "exception");
            }
            switch (r.Status)
            {
                case ScanStatus.Clean:
                    return UploadVerdict.Ok;
                case ScanStatus.Infected:
                    var m = UploadVerdict.Reject(UploadRejection.Malware, r.Signature);
                    log.LogWarning("Zararli fayl aniqlandi: {Signature}, kengaytma {Ext}", m.Detail, LogExtension(safeFileName));
                    return m;
                default:
                    log.LogError("Antivirus tekshira olmadi ({Reason}) — fayl rad etildi, kengaytma {Ext}", UploadVerdict.Clean(r.Signature), LogExtension(safeFileName));
                    return UploadVerdict.Reject(UploadRejection.ScanUnavailable);
            }
        }
        finally { content.Position = 0; }
    }
}

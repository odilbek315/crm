using Microsoft.Extensions.Logging;

namespace Crm.Infrastructure.Uploads;

/// <summary>
/// Tartib: <see cref="FileInspector"/> (tez, mahalliy) → ClamAV (Antivirus:Mode=required bo'lsa).
/// Antivirus javob bermasa, vaqt tugasa yoki xato qaytarsa — <see cref="UploadRejection.ScanUnavailable"/> (tekshirilmagan fayl o'tmaydi).
/// Holatsiz singleton; oqimlar bo'yicha xavfsiz.
/// </summary>
public sealed class UploadGuard(FileInspector inspector, IMalwareScanner scanner, AntivirusOptions av, ILogger<UploadGuard> log) : IUploadGuard
{
    private readonly AntivirusMode _mode = av.ParsedMode;

    public async Task<UploadVerdict> CheckAsync(Stream content, string safeFileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanSeek || !content.CanRead) throw new ArgumentException("Oqim o'qiladigan va seek qilinadigan bo'lishi kerak", nameof(content));
        try
        {
            var v = inspector.Inspect(content);
            if (!v.Allowed)
            {
                log.LogWarning("Yuklash rad etildi: {Code} ({Detail}), fayl {FileName}, {Size} bayt", v.Code, v.Detail, UploadVerdict.Clean(safeFileName), content.Length);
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
                    log.LogWarning("Zararli fayl aniqlandi: {Signature}, fayl {FileName}, {Size} bayt", m.Detail, UploadVerdict.Clean(safeFileName), content.Length);
                    return m;
                default:
                    log.LogError("Antivirus tekshira olmadi ({Reason}) — fayl rad etildi: {FileName}", UploadVerdict.Clean(r.Signature), UploadVerdict.Clean(safeFileName));
                    return UploadVerdict.Reject(UploadRejection.ScanUnavailable);
            }
        }
        finally { content.Position = 0; }
    }
}

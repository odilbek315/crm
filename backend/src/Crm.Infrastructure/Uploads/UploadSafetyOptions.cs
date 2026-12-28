namespace Crm.Infrastructure.Uploads;

public enum AntivirusMode { Required, Off }

/// <summary>Antivirus:* sozlamalari (muhitdan: Antivirus__Mode, Antivirus__Host ...).</summary>
public sealed class AntivirusOptions
{
    /// <summary>
    /// "required" (standart) — har fayl ClamAV'dan o'tadi, ClamAV ishlamasa yuklash rad etiladi (fail-closed).
    /// "off" — faqat lokal ishlab chiqish uchun; Production'da o'chirilsa ishga tushishda Error darajasida ogohlantiriladi.
    /// </summary>
    public string Mode { get; set; } = "required";
    public string Host { get; set; } = "clamav";
    public int Port { get; set; } = 3310;
    /// <summary>Bitta faylni tekshirishning eng uzoq vaqti (ulanish + yuborish + javob).</summary>
    public int TimeoutSeconds { get; set; } = 60;

    public AntivirusMode ParsedMode => Mode.Trim().ToLowerInvariant() switch
    {
        "required" => AntivirusMode.Required,
        "off" => AntivirusMode.Off,
        _ => throw new InvalidOperationException("Antivirus__Mode: required yoki off"),
    };
}

/// <summary>UploadSafety:* sozlamalari.</summary>
public sealed class UploadSafetyOptions
{
    /// <summary>
    /// Arxiv (zip, docx, xlsx, jar ...) ichida va yuqori darajada ham (hujjat/chat fayli nomi) bo'lishi mumkin bo'lmagan kengaytmalar (vergul bilan).
    /// Standart: hujjatlardagi taqiqlangan ro'yxat + makrosli Office, disk obrazlari va boshqa bajariladigan turlar.
    /// </summary>
    public string ArchiveBlockedExtensions { get; set; } =
        ".exe,.bat,.cmd,.com,.msi,.scr,.ps1,.vbs,.js,.mjs,.jar,.dll,.sh,.apk,.lnk,.hta," +
        ".docm,.xlsm,.pptm,.dotm,.xltm,.iso,.img,.vhd," +
        ".vhdx,.pif,.cpl,.msp,.wsf,.wsh,.vbe,.jse,.ps1xml,.psm1,.psd1,.reg,.scf,.chm,.xlam,.ppam,.potm,.ppsm,.sldm,.appx,.msix,.appxbundle,.msixbundle,.application,.gadget";

    /// <summary>Arxivdagi yozuvlar soni chegarasi (undan ko'p — bomba deb rad).</summary>
    public int MaxArchiveEntries { get; set; } = 10_000;
    /// <summary>Arxivdagi jami ochilgan hajm chegarasi.</summary>
    public long MaxArchiveUncompressedBytes { get; set; } = 1L << 30;
    /// <summary>Arxiv ichidagi arxivlar soni chegarasi (kengaytma bo'yicha sanaladi; ZIP/OLE bir daraja ochib tekshiriladi, qolgani — ClamAV).</summary>
    public int MaxNestedArchives { get; set; } = 100;
    /// <summary>Bir yuklashda ichki (arxiv ichidagi) ZIP/OLE'larni ochib tekshirish uchun jami bayt byudjeti. Oshsa — faqat ClamAV.</summary>
    public long MaxNestedInspectBytes { get; set; } = 50L * 1024 * 1024;
    /// <summary>Bir vaqtda qayta kodlanadigan rasmlar soni (har biri 200 MB gacha xotira olishi mumkin).</summary>
    public int MaxConcurrentImageDecodes { get; set; } = 2;

    /// <summary>Makrosli Office kengaytmalari (yuqori darajada ham, arxiv ichida ham — "macro_blocked").</summary>
    public static readonly HashSet<string> MacroExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".docm", ".dotm", ".xlsm", ".xltm", ".xlam", ".pptm", ".potm", ".ppam", ".ppsm", ".sldm" };

    public HashSet<string> BlockedSet() =>
        ArchiveBlockedExtensions.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => (e.StartsWith('.') ? e : "." + e).ToLowerInvariant()).ToHashSet();
}

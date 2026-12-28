using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace Crm.Infrastructure.Uploads;

/// <summary>
/// Fayl mazmunini (foydalanuvchi aytgan kengaytmaga qaramay) tekshiradi. Sof: tarmoq, disk, holat yo'q — faqat berilgan oqim.
/// <list type="bullet">
/// <item>Bajariladigan fayllar imzo bo'yicha: PE (MZ), ELF, Mach-O, Java class / fat Mach-O, shebang (#!), Windows .lnk, MSI.</item>
/// <item>OLE2 (eski .doc/.xls/.ppt): ichida VBA loyihasi bo'lsa — makros.</item>
/// <item>ZIP (docx/xlsx/pptx/odt/jar/apk ham): markaziy katalog o'zimiz o'qiymiz (ochmasdan) — makros, taqiqlangan kengaytma,
/// shifrlangan yozuv, bomba belgilari, lokal sarlavha bilan nomuvofiqlik (antivirusni aylanib o'tish usuli).
/// Har yozuvning boshi (ochib) ko'riladi: ichidagi dastur — rad; ichidagi ZIP/OLE — BIR daraja chuqurlikkacha ochib tekshiriladi
/// (jami <see cref="UploadSafetyOptions.MaxNestedInspectBytes"/> gacha). Undan chuqurrog'i yoki kattarog'i — faqat ClamAV.</item>
/// <item>Boshida boshqa ma'lumot bo'lgan ZIP (poliglot, o'zi ochiladigan arxiv uslubi: EOCD oxirida, lekin fayl PK\x03\x04 bilan
/// boshlanmaydi) va ZIP asosidagi kengaytmali (docx, xlsx ...), lekin ZIP bo'lmagan fayl — buzilgan deb rad.</item>
/// <item>RAR, 7z, gzip, xz, bzip2, tar, cab, zstd: ichini o'qiy olmaymiz — antivirus bo'lsa unga qoldiriladi (clamd ScanArchive),
/// antivirus o'chiq bo'lsa "uninspectable" deb rad (fail-closed).</item>
/// </list>
/// Xotira chegaralangan: oqim 64 KB bo'laklarda o'qiladi, butun fayl xotiraga olinmaydi (faqat ichki arxiv — byudjet doirasida).
/// </summary>
public sealed class FileInspector
{
    private readonly UploadSafetyOptions _opt;
    private readonly HashSet<string> _blocked;

    public FileInspector(UploadSafetyOptions opt)
    {
        _opt = opt;
        _blocked = opt.BlockedSet();
    }

    public static FileInspector Default { get; } = new(new UploadSafetyOptions());

    private const long TenMiB = 10L * 1024 * 1024;
    private const int MaxRatio = 200;
    private static readonly HashSet<string> ArchiveExt = new(StringComparer.OrdinalIgnoreCase)
    { ".zip", ".7z", ".rar", ".gz", ".tgz", ".tar", ".bz2", ".tbz2", ".xz", ".txz", ".zst", ".cab", ".arj", ".lzh", ".lha", ".z", ".zipx", ".jar", ".war", ".ear", ".apk" };

    /// <summary>ZIP asosidagi formatlar: shunday kengaytmali fayl PK\x03\x04 bilan boshlanishi shart.</summary>
    private static readonly HashSet<string> ZipBasedExt = new(StringComparer.OrdinalIgnoreCase)
    { ".zip", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp", ".odg", ".jar", ".apk", ".epub", ".dotx", ".xltx", ".potx", ".ppsx", ".xlsb" };

    private sealed class Ctx(bool allowOpaque, long budget, long maxDecompressed)
    {
        public readonly bool AllowOpaque = allowOpaque;
        /// <summary>Ichki arxivlarni xotiraga ochish byudjeti (bayt).</summary>
        public long Budget = budget;
        /// <summary>Barcha darajalarda haqiqatda ochilgan baytlar chegarasi (vaqt chegarasi ham shu).</summary>
        public long Decompress = maxDecompressed;
    }

    /// <summary>Nomsiz, antivirus bor deb (ichini o'qib bo'lmaydigan arxivlar ClamAV'ga qoldiriladi).</summary>
    public UploadVerdict Inspect(Stream s) => Inspect(s, null, allowOpaqueArchives: true);

    /// <param name="fileName">Tozalangan nom (ZIP asosidagi kengaytma va mazmun mosligi uchun); null — tekshirilmaydi.</param>
    /// <param name="allowOpaqueArchives">false — antivirus yo'q: ichini ko'rib bo'lmaydigan arxiv (rar/7z/... yoki chuqur ichki arxiv) rad etiladi.</param>
    public UploadVerdict Inspect(Stream s, string? fileName, bool allowOpaqueArchives)
    {
        if (!s.CanSeek || !s.CanRead) throw new ArgumentException("Oqim o'qiladigan va seek qilinadigan bo'lishi kerak", nameof(s));
        try
        {
            var ctx = new Ctx(allowOpaqueArchives, _opt.MaxNestedInspectBytes, _opt.MaxArchiveUncompressedBytes);
            return InspectBlob(s, fileName, ctx, 0);
        }
        finally { s.Position = 0; }
    }

    /// <summary>
    /// Bitta "blob"ni (yuklangan fayl yoki arxiv ichidan xotiraga ochilgan ZIP/OLE yozuv) tekshiradi — yuqori daraja va ichki
    /// yozuvlar uchun YAGONA yo'l, tekshiruvlar bir-biridan ajralib qolmasin. Oqim boshidan o'qiladi.
    /// Detail blob'ga nisbatan ("malformed", "uninspectable", ichki yozuv nomi ...).
    /// </summary>
    private UploadVerdict InspectBlob(Stream s, string? name, Ctx ctx, int depth)
    {
        var buf = new byte[HeadSize];
        s.Position = 0;
        var n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
        ReadOnlySpan<byte> head = buf.AsSpan(0, n);
        if (IsExecutable(head)) return UploadVerdict.Reject(UploadRejection.Executable);
        if (head.StartsWith(ZipLocalMagic)) return InspectZip(s, ctx, depth);
        if (head.StartsWith(Ole2Magic))
        {
            var v = InspectOle(s); // parolli docx/xlsx aslida OLE — "shifrlangan" deb aniq aytiladi
            if (!v.Allowed) return v;
        }
        // docx/zip nomli, lekin ZIP emas
        if (name is not null && ZipBasedExt.Contains(Path.GetExtension(name.TrimEnd('.', ' ')))) return Malformed;
        // oxirida EOCD + ichida markaziy sarlavha: oldiga ma'lumot qo'shilgan ZIP (poliglot) — ochuvchilar uni topadi
        if (HasHiddenZip(s)) return Malformed;
        // rar/7z/...: faqat yuqori darajada va antivirus bo'lsa (ClamAV ichini ko'radi); ichki yozuvda — doim rad
        if (IsOpaqueArchive(head) && (depth > 0 || !ctx.AllowOpaque)) return Uninspectable(null);
        return UploadVerdict.Ok;
    }

    private const int HeadSize = 262; // tar: "ustar" 257-baytda

    private static UploadVerdict Uninspectable(string? name) =>
        UploadVerdict.Reject(UploadRejection.ArchiveBlockedContent, name is null ? "uninspectable" : $"{name}: uninspectable");

    /// <summary>Ichini o'zimiz o'qiy olmaydigan arxivlar (faqat antivirus tekshiradi).</summary>
    internal static bool IsOpaqueArchive(ReadOnlySpan<byte> h)
    {
        if (h.StartsWith("Rar!\x1A\x07"u8)) return true;                                          // RAR 4/5
        if (h.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C])) return true;     // 7z
        if (h.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B, 0x08])) return true;                       // gzip (deflate)
        if (h.StartsWith((ReadOnlySpan<byte>)[0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00])) return true;     // xz
        if (h.StartsWith((ReadOnlySpan<byte>)[0x28, 0xB5, 0x2F, 0xFD])) return true;                 // zstd
        if (h.Length >= 10 && h.StartsWith("BZh"u8) && h[3] is >= (byte)'1' and <= (byte)'9'
            && (h[4..10].SequenceEqual((ReadOnlySpan<byte>)[0x31, 0x41, 0x59, 0x26, 0x53, 0x59]) || h[4..10].SequenceEqual((ReadOnlySpan<byte>)[0x17, 0x72, 0x45, 0x38, 0x50, 0x90])))
            return true;                                                                              // bzip2 (blok yoki bo'sh oqim)
        if (h.Length >= 12 && h.StartsWith("MSCF"u8) && BinaryPrimitives.ReadUInt32LittleEndian(h[4..]) == 0) return true; // cab
        return h.Length >= 262 && h.Slice(257, 5).SequenceEqual("ustar"u8);                          // tar (POSIX/GNU)
    }

    private const int TailSize = 22 + 65535;
    private static ReadOnlySpan<byte> EocdMagic => [0x50, 0x4B, 0x05, 0x06];
    private static ReadOnlySpan<byte> CentralMagic => [0x50, 0x4B, 0x01, 0x02];

    /// <summary>
    /// PK\x03\x04 bilan boshlanmagan faylda yashirin ZIP bormi: oxirgi 64 KB + 22 bayt ichida EOCD imzosi VA faylning istalgan
    /// joyida markaziy sarlavha imzosi (PK\x01\x02). EOCD maydonlariga (izoh uzunligi, ofsetlar) ishonilmaydi — "yumshoq"
    /// ochuvchilar ularni tuzatib, baribir ochadi. Ikki imzo tasodifan birga uchrashi amalda imkonsiz.
    /// </summary>
    private static bool HasHiddenZip(Stream s)
    {
        var len = s.Length;
        if (len < 22) return false;
        var tailLen = (int)Math.Min(len, TailSize);
        var buf = ArrayPool<byte>.Shared.Rent(Math.Max(tailLen, 64 * 1024 + 3));
        try
        {
            if (!ReadAt(s, len - tailLen, buf.AsSpan(0, tailLen))) return true; // o'qib bo'lmadi — ishonmaymiz
            if (buf.AsSpan(0, tailLen).IndexOf(EocdMagic) < 0) return false;
            // markaziy sarlavha imzosini butun fayl bo'ylab qidiramiz (bo'laklar chegarasida 3 bayt ustma-ust)
            s.Position = 0;
            var keep = 0;
            int n;
            while ((n = s.Read(buf, keep, 64 * 1024)) > 0)
            {
                var total = keep + n;
                if (buf.AsSpan(0, total).IndexOf(CentralMagic) >= 0) return true;
                keep = Math.Min(3, total);
                buf.AsSpan(total - keep, keep).CopyTo(buf); // Span.CopyTo ustma-ust nusxani to'g'ri bajaradi
            }
            return false;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    // ---------- bajariladigan fayllar ----------
    private static ReadOnlySpan<byte> Ole2Magic => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static ReadOnlySpan<byte> ZipLocalMagic => [0x50, 0x4B, 0x03, 0x04];
    private static ReadOnlySpan<byte> LnkMagic => [0x4C, 0x00, 0x00, 0x00, 0x01, 0x14, 0x02, 0x00];

    internal static bool IsExecutable(ReadOnlySpan<byte> h)
    {
        if (h.StartsWith("MZ"u8) || h.StartsWith("#!"u8)) return true;   // PE/DOS dastur; skript (shebang)
        if (h.StartsWith((ReadOnlySpan<byte>)[0x7F, 0x45, 0x4C, 0x46])) return true; // ELF
        if (h.Length >= 4)
        {
            var m = BinaryPrimitives.ReadUInt32BigEndian(h);
            // Mach-O 32/64 (ikkala bayt tartibi) va CAFEBABE (fat Mach-O / Java class)
            if (m is 0xFEEDFACE or 0xFEEDFACF or 0xCEFAEDFE or 0xCFFAEDFE or 0xCAFEBABE) return true;
        }
        return h.StartsWith(LnkMagic); // Windows yorlig'i (.lnk) — istalgan buyruqni ishga tushiradi
    }

    // ---------- OLE2 (eski Office) ----------
    private static readonly string[] VbaNames = ["_VBA_PROJECT", "_VBA_PROJECT_CUR", "VBA", "Macros"];
    // MSI / MSP o'rnatuvchilarning ildiz CLSID'lari ({000C1084-...-46}, {000C1086-...-46}) — bu dasturlar
    private static ReadOnlySpan<byte> MsiClsid => [0x84, 0x10, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46];
    private static ReadOnlySpan<byte> MspClsid => [0x86, 0x10, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46];

    /// <summary>
    /// OLE katalog yozuvlari 128 baytli va sektor chegarasida (512/4096) turadi, demak fayl boshidan 128 ga karrali joyda.
    /// FAT zanjiriga ishonmasdan butun fayldagi shunday joylar ko'rib chiqiladi (yetim sektorlardagi yozuvlar ham) —
    /// nomi VBA/_VBA_PROJECT/Macros bo'lgan storage/stream bo'lsa makros. Xotira: 64 KB.
    /// </summary>
    private static UploadVerdict InspectOle(Stream s)
    {
        const int BufSize = 64 * 1024; // 128 ga karrali — yozuvlar bo'lak chegarasida bo'linmaydi
        var buf = ArrayPool<byte>.Shared.Rent(BufSize);
        try
        {
            s.Position = 0;
            long offset = 0;
            int n;
            while ((n = s.ReadAtLeast(buf.AsSpan(0, BufSize), BufSize, throwOnEndOfStream: false)) > 0)
            {
                for (var i = 0; i + 128 <= n; i += 128)
                {
                    if (offset + i < 512) continue; // fayl sarlavhasi
                    var r = OleEntry(buf.AsSpan(i, 128));
                    if (r is not null) return r;
                }
                offset += n;
                if (n < BufSize) break;
            }
            return UploadVerdict.Ok;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    private static UploadVerdict? OleEntry(ReadOnlySpan<byte> e)
    {
        int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(e[64..]);
        var type = e[66];
        if (nameLen is < 4 or > 64 || (nameLen & 1) != 0 || type is not (1 or 2 or 5)) return null;
        if (e[nameLen - 2] != 0 || e[nameLen - 1] != 0) return null; // nom NUL bilan tugaydi
        var name = Encoding.Unicode.GetString(e[..(nameLen - 2)]);
        if (type == 5)
        {
            var clsid = e.Slice(80, 16);
            if (name == "Root Entry" && (clsid.SequenceEqual(MsiClsid) || clsid.SequenceEqual(MspClsid)))
                return UploadVerdict.Reject(UploadRejection.Executable, "msi");
            return null;
        }
        // Parolli Office 2007+ hujjati (docx/xlsx ichi shifrlangan OLE konteynerda) — ichini tekshirib bo'lmaydi
        if (type == 2 && name == "EncryptedPackage") return UploadVerdict.Reject(UploadRejection.ArchiveEncrypted, name);
        foreach (var v in VbaNames)
            if (string.Equals(name, v, StringComparison.OrdinalIgnoreCase)) return UploadVerdict.Reject(UploadRejection.Macro, name);
        return null;
    }

    // ---------- ZIP ----------
    private const uint SigLocal = 0x04034b50, SigCentral = 0x02014b50, SigEocd = 0x06054b50, SigZip64Eocd = 0x06064b50,
        SigZip64Locator = 0x07064b50, SigDescriptor = 0x08074b50;

    private static UploadVerdict Malformed => UploadVerdict.Reject(UploadRejection.ArchiveBlockedContent, "malformed");

    private sealed class Entry
    {
        public long LocalOffset, Compressed, Uncompressed;
        public ushort Flags, Method;
        public uint Crc;
        public byte[] RawName = [];
        public bool Zip64;
        public long DataStart, DataEnd;
        public string Name = "";
    }

    private UploadVerdict InspectZip(Stream s, Ctx ctx, int depth)
    {
        var len = s.Length;
        if (len < 22 + 30) return Malformed;

        // 1) EOCD: oxirgi 64 KB + 22 bayt ichida. Oxiridan birinchi uchragan imzo (ochuvchilar shuni oladi) izoh uzunligi bilan
        //    fayl oxiriga aniq to'g'ri kelishi shart — aks holda (masalan, izoh ichiga soxta EOCD) rad. Bir nechta mos EOCD —
        //    turli dasturlar turli katalogni ko'radi (aylanib o'tish) — rad.
        var tailLen = (int)Math.Min(len, 22 + 65535);
        var tail = ArrayPool<byte>.Shared.Rent(tailLen);
        long eocdPos = -1;
        ushort diskNo, cdDisk, entriesDisk, entriesTotal;
        uint cdSize32, cdOffset32;
        try
        {
            if (!ReadAt(s, len - tailLen, tail.AsSpan(0, tailLen))) return Malformed;
            var t = tail.AsSpan(0, tailLen);
            var found = 0;
            var last = true;
            // oxirgi 22 baytdan keyingi joylarda ham imzo bo'lishi mumkin (EOCD to'liq sig'maydi) — ular ham "oxirgi" hisoblanadi
            if (t[Math.Max(0, tailLen - 21)..].IndexOf(EocdMagic) >= 0) return Malformed;
            for (var i = tailLen - 22; i >= 0; i--)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(t[i..]) != SigEocd) continue;
                var commentLen = BinaryPrimitives.ReadUInt16LittleEndian(t[(i + 20)..]);
                var consistent = len - tailLen + i + 22 + commentLen == len;
                if (last && !consistent) return Malformed;
                last = false;
                if (!consistent) continue;
                if (++found > 1) return Malformed;
                eocdPos = len - tailLen + i;
            }
            if (found != 1) return Malformed;
            var eo = t[(int)(eocdPos - (len - tailLen))..];
            diskNo = BinaryPrimitives.ReadUInt16LittleEndian(eo[4..]);
            cdDisk = BinaryPrimitives.ReadUInt16LittleEndian(eo[6..]);
            entriesDisk = BinaryPrimitives.ReadUInt16LittleEndian(eo[8..]);
            entriesTotal = BinaryPrimitives.ReadUInt16LittleEndian(eo[10..]);
            cdSize32 = BinaryPrimitives.ReadUInt32LittleEndian(eo[12..]);
            cdOffset32 = BinaryPrimitives.ReadUInt32LittleEndian(eo[16..]);
        }
        finally { ArrayPool<byte>.Shared.Return(tail); }

        long totalEntries = entriesTotal, cdSize = cdSize32, cdOffset = cdOffset32, cdEnd = eocdPos;
        var needs64 = diskNo == 0xFFFF || cdDisk == 0xFFFF || entriesDisk == 0xFFFF || entriesTotal == 0xFFFF || cdSize32 == 0xFFFFFFFF || cdOffset32 == 0xFFFFFFFF;
        Span<byte> loc = stackalloc byte[20];
        var hasLocator = eocdPos >= 20 && ReadAt(s, eocdPos - 20, loc) && BinaryPrimitives.ReadUInt32LittleEndian(loc) == SigZip64Locator;
        if (needs64 && !hasLocator) return Malformed;
        if (hasLocator)
        {
            var locDisk = BinaryPrimitives.ReadUInt32LittleEndian(loc[4..]);
            var z64Pos = BinaryPrimitives.ReadUInt64LittleEndian(loc[8..]);
            var disks = BinaryPrimitives.ReadUInt32LittleEndian(loc[16..]);
            if (locDisk != 0 || disks > 1 || z64Pos > (ulong)(eocdPos - 20 - 56)) return Malformed;
            Span<byte> z = stackalloc byte[56];
            if (!ReadAt(s, (long)z64Pos, z) || BinaryPrimitives.ReadUInt32LittleEndian(z) != SigZip64Eocd) return Malformed;
            var recSize = BinaryPrimitives.ReadUInt64LittleEndian(z[4..]);
            if (recSize < 44 || (ulong)z64Pos + 12 + recSize != (ulong)(eocdPos - 20)) return Malformed;
            if (BinaryPrimitives.ReadUInt32LittleEndian(z[16..]) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(z[20..]) != 0) return Malformed;
            var e64Disk = BinaryPrimitives.ReadUInt64LittleEndian(z[24..]);
            var e64Total = BinaryPrimitives.ReadUInt64LittleEndian(z[32..]);
            var cd64Size = BinaryPrimitives.ReadUInt64LittleEndian(z[40..]);
            var cd64Off = BinaryPrimitives.ReadUInt64LittleEndian(z[48..]);
            if (e64Disk != e64Total || cd64Size > (ulong)len || cd64Off > (ulong)len) return Malformed;
            if (e64Total > (ulong)_opt.MaxArchiveEntries) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, $"entries>{_opt.MaxArchiveEntries}");
            totalEntries = (long)e64Total; cdSize = (long)cd64Size; cdOffset = (long)cd64Off; cdEnd = (long)z64Pos;
        }
        else
        {
            if (diskNo != 0 || cdDisk != 0 || entriesDisk != entriesTotal) return Malformed;
        }
        if (totalEntries > _opt.MaxArchiveEntries) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, $"entries>{_opt.MaxArchiveEntries}");
        // Katalog EOCD'dan darhol oldin turadi; oradagi bo'shliq — yashirin ma'lumot
        if (cdOffset < 0 || cdSize < 0 || cdOffset + cdSize != cdEnd) return Malformed;
        if (totalEntries == 0) return Malformed; // PK\x03\x04 bilan boshlangan, lekin yozuvsiz

        // 2) Markaziy katalog yozuvlari
        var entries = new List<Entry>((int)Math.Min(totalEntries, 1024));
        bool hasManifest = false, hasMimetype = false, odfScript = false;
        string? odfScriptName = null;
        long totalUncompressed = 0;
        var nested = 0;
        var nameBuf = new byte[65535 * 2];
        using (var cd = new BufferedStream(new SubReadStream(s, cdOffset, cdSize), 64 * 1024))
        {
            Span<byte> h = stackalloc byte[46];
            for (long k = 0; k < totalEntries; k++)
            {
                if (cd.ReadAtLeast(h, 46, throwOnEndOfStream: false) != 46 || BinaryPrimitives.ReadUInt32LittleEndian(h) != SigCentral) return Malformed;
                var e = new Entry
                {
                    Flags = BinaryPrimitives.ReadUInt16LittleEndian(h[8..]),
                    Crc = BinaryPrimitives.ReadUInt32LittleEndian(h[16..]),
                    Method = BinaryPrimitives.ReadUInt16LittleEndian(h[10..]),
                };
                uint comp = BinaryPrimitives.ReadUInt32LittleEndian(h[20..]), uncomp = BinaryPrimitives.ReadUInt32LittleEndian(h[24..]);
                int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(h[28..]), extraLen = BinaryPrimitives.ReadUInt16LittleEndian(h[30..]),
                    commentLen = BinaryPrimitives.ReadUInt16LittleEndian(h[32..]);
                var diskStart = BinaryPrimitives.ReadUInt16LittleEndian(h[34..]);
                uint localOff = BinaryPrimitives.ReadUInt32LittleEndian(h[42..]);
                if (nameLen == 0) return Malformed;
                var ne = nameBuf.AsSpan(0, nameLen + extraLen);
                if (cd.ReadAtLeast(ne, ne.Length, throwOnEndOfStream: false) != ne.Length) return Malformed;
                if (commentLen > 0 && !Skip(cd, commentLen)) return Malformed;
                e.RawName = ne[..nameLen].ToArray();
                var extra = ne[nameLen..];
                if (!ExtraWellFormed(extra)) return Malformed;

                long c64 = comp, u64 = uncomp, o64 = localOff;
                if (comp == 0xFFFFFFFF || uncomp == 0xFFFFFFFF || localOff == 0xFFFFFFFF || diskStart == 0xFFFF)
                {
                    // ZIP64 extra: faqat 0xFFFFFFFF bo'lgan maydonlar, shu tartibda (ochilgan, siqilgan, lokal ofset, disk)
                    var z = FindExtra(extra, 0x0001);
                    var p = 0;
                    if (uncomp == 0xFFFFFFFF && !Next64(z, ref p, out u64)) return Malformed;
                    if (comp == 0xFFFFFFFF && !Next64(z, ref p, out c64)) return Malformed;
                    if (localOff == 0xFFFFFFFF && !Next64(z, ref p, out o64)) return Malformed;
                    if (diskStart == 0xFFFF && (p + 4 > z.Length || BinaryPrimitives.ReadUInt32LittleEndian(z[p..]) != 0)) return Malformed;
                    e.Zip64 = true;
                }
                else if (diskStart != 0) return Malformed;
                e.Compressed = c64; e.Uncompressed = u64; e.LocalOffset = o64;
                if (!e.Zip64 && !FindExtra(extra, 0x0001).IsEmpty) e.Zip64 = true;
                if (e.Method == 0 && e.Compressed != e.Uncompressed && (e.Flags & 1) == 0) return Malformed; // "stored", lekin hajmlar farqli

                // Nomlar: asosiy (UTF-8 yoki CP437) va Info-ZIP Unicode Path (ba'zi dasturlar shuni ishlatadi)
                // Ikkalasi farq qilsa — turli dasturlar turli nomni ko'radi (biri "hisobot.pdf", boshqasi "hisobot.exe") — rad.
                var primary = DecodeName(e.RawName, (e.Flags & 0x0800) != 0);
                var names = new List<string>(2) { primary };
                if (!UnicodePath(extra, e.RawName, out var up)) return Malformed;
                if (up is not null)
                {
                    if (!SameName(primary, up)) return Malformed;
                    names.Add(up);
                }

                foreach (var name in names)
                {
                    var v = CheckName(name, ref hasManifest, ref hasMimetype, ref nested);
                    if (v is not null) return v;
                    if (IsOdfScript(name)) { odfScript = true; odfScriptName ??= name; }
                }
                e.Name = names[0];
                if ((e.Flags & 0x0001) != 0) return UploadVerdict.Reject(UploadRejection.ArchiveEncrypted, names[0]);
                if (e.Uncompressed > TenMiB && (e.Compressed == 0 || e.Uncompressed / e.Compressed > MaxRatio))
                    return UploadVerdict.Reject(UploadRejection.ArchiveBomb, names[0]);
                totalUncompressed += e.Uncompressed;
                if (totalUncompressed > _opt.MaxArchiveUncompressedBytes) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, "total");
                if (nested > _opt.MaxNestedArchives) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, "nested");
                entries.Add(e);
            }
            if (cd.ReadByte() != -1) return Malformed; // katalog hajmi yozuvlar bilan aniq to'g'ri kelishi kerak
        }
        if (hasManifest && hasMimetype && odfScript) return UploadVerdict.Reject(UploadRejection.Macro, odfScriptName);

        // 3) Lokal sarlavhalar: katalog bilan bir xil nom/bayroq/usul; yozuvlar ketma-ket, bo'shliqsiz va ustma-ust emas
        Span<byte> lh = stackalloc byte[30];
        foreach (var e in entries)
        {
            if (e.LocalOffset + 30 > cdOffset || !ReadAt(s, e.LocalOffset, lh) || BinaryPrimitives.ReadUInt32LittleEndian(lh) != SigLocal) return Malformed;
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(lh[6..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(lh[8..]);
            int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(lh[26..]), extraLen = BinaryPrimitives.ReadUInt16LittleEndian(lh[28..]);
            if ((flags & 0x0001) != (e.Flags & 0x0001) || method != e.Method || nameLen != e.RawName.Length) return Malformed;
            var ne = nameBuf.AsSpan(0, nameLen + extraLen);
            if (!ReadAt(s, e.LocalOffset + 30, ne) || !ne[..nameLen].SequenceEqual(e.RawName)) return Malformed;
            var lextra = ne[nameLen..];
            if (!ExtraWellFormed(lextra)) return Malformed;
            if (!UnicodePath(lextra, e.RawName, out var localUp)) return Malformed;
            if (localUp is not null && !SameName(e.Name, localUp)) return Malformed;
            if (!FindExtra(lextra, 0x0001).IsEmpty) e.Zip64 = true;
            // Data descriptor bo'lmasa lokal CRC/hajmlar katalog bilan aynan teng bo'lishi shart: oqimli ochuvchilar (lokal
            // sarlavhaga tayanadi) va katalogga tayanuvchilar bir xil ma'lumotni ko'rsin
            if ((flags & 0x0008) == 0)
            {
                var lcrc = BinaryPrimitives.ReadUInt32LittleEndian(lh[14..]);
                long lcomp = BinaryPrimitives.ReadUInt32LittleEndian(lh[18..]), luncomp = BinaryPrimitives.ReadUInt32LittleEndian(lh[22..]);
                if (lcomp == 0xFFFFFFFF || luncomp == 0xFFFFFFFF)
                {
                    var z = FindExtra(lextra, 0x0001);
                    var p = 0;
                    if (luncomp == 0xFFFFFFFF && !Next64(z, ref p, out luncomp)) return Malformed;
                    if (lcomp == 0xFFFFFFFF && !Next64(z, ref p, out lcomp)) return Malformed;
                }
                if (lcrc != e.Crc || lcomp != e.Compressed || luncomp != e.Uncompressed) return Malformed;
            }
            else
            {
                // Data descriptor: lokal qiymatlar 0 (ZIP64 da hajm 0xFFFFFFFF ham) yoki katalogdagi bilan teng;
                // haqiqiy qiymatlar DataEnd dagi descriptor'da (GapOk tekshiradi). "Stored" + descriptor — oqimli ochuvchi
                // ma'lumot oxirini bila olmaydi (talqin farqi) — rad.
                if ((e.Flags & 0x0008) == 0 || e.Method == 0) return Malformed;
                var lcrc = BinaryPrimitives.ReadUInt32LittleEndian(lh[14..]);
                uint lcomp = BinaryPrimitives.ReadUInt32LittleEndian(lh[18..]), luncomp = BinaryPrimitives.ReadUInt32LittleEndian(lh[22..]);
                if (lcrc != 0 && lcrc != e.Crc) return Malformed;
                if (lcomp is not (0 or 0xFFFFFFFF) && lcomp != e.Compressed) return Malformed;
                if (luncomp is not (0 or 0xFFFFFFFF) && luncomp != e.Uncompressed) return Malformed;
            }
            if (((flags ^ e.Flags) & 0x0008) != 0) return Malformed; // 3-bit lokal va katalogda bir xil
            e.DataStart = e.LocalOffset + 30 + nameLen + extraLen;
            e.DataEnd = e.DataStart + e.Compressed;
            if (e.DataEnd > cdOffset) return Malformed;
        }
        entries.Sort((a, b) => a.LocalOffset.CompareTo(b.LocalOffset));
        long expected = 0;
        Entry? prev = null;
        foreach (var e in entries)
        {
            if (e.LocalOffset < expected) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, "overlap"); // ustma-ust yozuvlar (bomba usuli)
            if (prev is not null ? !GapOk(s, prev, e.LocalOffset - prev.DataEnd) : e.LocalOffset != 0) return Malformed;
            expected = e.DataEnd;
            prev = e;
        }
        if (prev is null || cdOffset < prev.DataEnd || !GapOk(s, prev, cdOffset - prev.DataEnd)) return Malformed;
        return InspectContents(s, entries, ctx, depth);
    }

    /// <summary>
    /// 4) Tuzilma to'g'ri: endi HAR yozuv to'liq ochiladi (nomiga qarab o'tkazib yuborilmaydi). To'liq tekshirib bo'lmaydigan
    /// har narsa — antivirus rejimidan qat'i nazar — rad (fail-closed):
    /// <list type="bullet">
    /// <item>ochilgan hajm katalogdagi bilan aniq teng bo'lishi shart (ko'p — bomba, kam — buzilgan); barcha darajalarda
    /// jami ochilgan bayt <see cref="UploadSafetyOptions.MaxArchiveUncompressedBytes"/> dan oshmaydi (vaqt ham chegaralangan);</item>
    /// <item>bosh baytlar: dastur — rad; ZIP/OLE — faqat birinchi daraja va byudjet ichida ochib tekshiriladi, aks holda rad;
    /// rar/7z/gz/... — rad; ZIP asosidagi kengaytma (docx, zip ...) lekin ZIP emas — buzilgan;</item>
    /// <item>ZIP bilan boshlanmagan yozuv oxirida EOCD + ichida markaziy sarlavha — yashirin ZIP, buzilgan;</item>
    /// <item>deflate/stored'dan boshqa siqish usuli — rad.</item>
    /// <item>ochilgan mazmun CRC-32 si katalogdagi bilan teng bo'lishi shart.</item>
    /// <item>deflate oqimi aynan e.Compressed baytda tugashi shart (oxirgi 64 bayt 1 tadan beriladi — o'qib-oldi bufer
    /// iste'mol qilinmagan baytni yashira olmaydi); oldinroq tugasa — yashirin ma'lumot, buzilgan.</item>
    /// </list>
    /// </summary>
    private UploadVerdict InspectContents(Stream s, List<Entry> entries, Ctx ctx, int depth)
    {
        var buf = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var tail = ArrayPool<byte>.Shared.Rent(TailSize);
        try
        {
            foreach (var e in entries)
            {
                var v = InspectEntry(s, e, ctx, depth, buf, tail);
                if (v is not null) return v;
            }
            return UploadVerdict.Ok;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
            ArrayPool<byte>.Shared.Return(tail);
        }
    }

    private UploadVerdict? InspectEntry(Stream s, Entry e, Ctx ctx, int depth, byte[] buf, byte[] tail)
    {
        if (e.Name.EndsWith('/') || e.Name.EndsWith('\\'))
            return e.Compressed == 0 && e.Uncompressed == 0 && e.Crc == 0 ? null : MalformedIn(e.Name); // katalog — mazmuni bo'lmaydi
        var zipExt = ZipBasedExt.Contains(Path.GetExtension(e.Name.TrimEnd('.', ' ')));
        if (e.Compressed == 0 && e.Uncompressed == 0) return zipExt || e.Crc != 0 ? MalformedIn(e.Name) : null; // bo'sh fayl (CRC 0)
        if (e.Method is not (0 or 8)) return Uninspectable(e.Name);
        if (e.Compressed == 0) return MalformedIn(e.Name);
        if (e.Uncompressed == 0) return !zipExt && e.Method == 8 && e.Compressed <= 16 ? EmptyEntryCheck(s, e) : MalformedIn(e.Name);
        if (e.Uncompressed > ctx.Decompress) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, "total");

        var head = new byte[HeadSize];
        int headLen = 0, tailLen = 0;
        long total = 0;
        var sawCentral = false;
        var carry = 0;
        MemoryStream? copy = null;
        var gateHeld = false;
        try
        {
            using var es = OpenEntry(s, e, out var raw);
            var crc = Crc32.Seed;
            int n;
            // decided: null — bosh hali to'lmagan; true — ichki ZIP/OLE (nusxa olinadi); false — oddiy fayl
            bool? nestedKind = null;
            var nestedZip = false;
            while ((n = es.Read(buf, 3, 64 * 1024 - 3)) > 0)
            {
                total += n;
                ctx.Decompress -= n;
                if (total > e.Uncompressed) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, $"{e.Name}: size");
                if (ctx.Decompress < 0) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, "total");
                var chunk = buf.AsSpan(3, n);
                crc = Crc32.Update(crc, chunk);

                if (headLen < HeadSize)
                {
                    var take = Math.Min(HeadSize - headLen, n);
                    chunk[..take].CopyTo(head.AsSpan(headLen));
                    headLen += take;
                }
                if (nestedKind is null && (headLen == HeadSize || total == e.Uncompressed))
                {
                    var h = head.AsSpan(0, headLen);
                    if (IsExecutable(h)) return UploadVerdict.Reject(UploadRejection.ArchiveBlockedContent, e.Name);
                    nestedZip = h.StartsWith(ZipLocalMagic);
                    // ZIP asosidagi nom, lekin ZIP emas (OLE bo'lsa — InspectBlob shifrlanganini aytadi, keyin baribir rad)
                    if (zipExt && !nestedZip && !h.StartsWith(Ole2Magic)) return MalformedIn(e.Name);
                    if (IsOpaqueArchive(h)) return Uninspectable(e.Name);
                    nestedKind = nestedZip || h.StartsWith(Ole2Magic);
                    if (nestedKind == true)
                    {
                        // ikkinchi daraja yoki byudjetdan katta ichki arxivni ochib bo'lmaydi — rad
                        if (depth > 0) return Uninspectable(e.Name);
                        if (e.Uncompressed > ctx.Budget) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, $"{e.Name}: nested-budget");
                        if (!NestedGate.Wait(TimeSpan.FromSeconds(30))) return Uninspectable(e.Name);
                        gateHeld = true;
                        ctx.Budget -= e.Uncompressed;
                        copy = new MemoryStream((int)e.Uncompressed);
                        copy.Write(head, 0, (int)Math.Min(headLen, total)); // shu paytgacha o'qilgan qism (bosh) — quyida qolgani
                        var already = (int)total - headLen;
                        if (already > 0) copy.Write(chunk[^already..]);
                        continue;
                    }
                }
                if (copy is not null) { copy.Write(chunk); continue; }
                if (nestedKind == true) continue;

                // markaziy sarlavha imzosi (bo'laklar chegarasida 3 bayt ustma-ust)
                if (!sawCentral)
                {
                    sawCentral = buf.AsSpan(3 - carry, carry + n).IndexOf(CentralMagic) >= 0;
                }
                carry = Math.Min(3, carry + n);
                buf.AsSpan(3 + n - carry, carry).CopyTo(buf.AsSpan(3 - carry));
                // aylanma "dum": oxirgi 64 KB + 22 bayt
                if (n >= TailSize) { chunk[^TailSize..].CopyTo(tail); tailLen = TailSize; }
                else
                {
                    var keep = Math.Min(tailLen, TailSize - n);
                    tail.AsSpan(tailLen - keep, keep).CopyTo(tail);
                    chunk.CopyTo(tail.AsSpan(keep));
                    tailLen = keep + n;
                }
            }
            if (total != e.Uncompressed || Crc32.Final(crc) != e.Crc) return MalformedIn(e.Name);
            // deflate oqimi e.Compressed dan oldin tugagan — yozuv ichida "yashirin" baytlar (trickle tufayli aniq)
            if (raw.Position != e.Compressed) return MalformedIn(e.Name);
            if (copy is not null)
            {
                var v = InspectBlob(copy, e.Name, ctx, depth + 1); // yuqori daraja bilan aynan bir xil tekshiruvlar
                if (v.Allowed) return null;
                return v.Detail switch
                {
                    "malformed" => MalformedIn(e.Name),
                    "uninspectable" => Uninspectable(e.Name),
                    null => UploadVerdict.Reject(v.Rejection, e.Name),
                    _ => UploadVerdict.Reject(v.Rejection, $"{e.Name} → {v.Detail}"),
                };
            }
            if (sawCentral && tail.AsSpan(0, tailLen).IndexOf(EocdMagic) >= 0) return MalformedIn(e.Name); // yashirin ZIP
            return null;
        }
        catch (InvalidDataException) { return MalformedIn(e.Name); }
        finally
        {
            copy?.Dispose();
            if (gateHeld) NestedGate.Release();
        }
    }

    /// <summary>Bo'sh yozuv (deflate): hech narsa chiqmasligi kerak.</summary>
    private static UploadVerdict? EmptyEntryCheck(Stream s, Entry e)
    {
        try
        {
            using var es = OpenEntry(s, e, out var raw);
            if (es.ReadByte() != -1) return UploadVerdict.Reject(UploadRejection.ArchiveBomb, $"{e.Name}: size");
            return e.Crc == 0 && raw.Position == e.Compressed ? null : MalformedIn(e.Name);
        }
        catch (InvalidDataException) { return MalformedIn(e.Name); }
    }

    private static UploadVerdict MalformedIn(string name) => UploadVerdict.Reject(UploadRejection.ArchiveBlockedContent, $"{name}: malformed");

    private static Stream OpenEntry(Stream s, Entry e, out SubReadStream raw)
    {
        raw = new SubReadStream(s, e.DataStart, e.Compressed, e.Method == 8 ? 64 : 0);
        return e.Method == 8 ? new System.IO.Compression.DeflateStream(raw, System.IO.Compression.CompressionMode.Decompress) : raw;
    }

    /// <summary>
    /// Ichki arxivlarni xotiraga ochish uchun jarayon bo'yicha chegara: bir vaqtda ko'pi bilan 4 ta (har biri
    /// <see cref="UploadSafetyOptions.MaxNestedInspectBytes"/> gacha) — jami ~200 MB. Navbat 30 soniyadan oshsa — rad.
    /// </summary>
    private static readonly SemaphoreSlim NestedGate = new(4, 4);

    /// <summary>Ikki yozuv orasida faqat "data descriptor" bo'lishi mumkin (bayroq 3-bit): 12/16 yoki ZIP64 da 20/24 bayt.</summary>
    private static bool GapOk(Stream s, Entry prev, long gap)
    {
        if ((prev.Flags & 0x0008) == 0) return gap == 0;
        if (gap is not (12 or 16 or 20 or 24)) return false;
        // Descriptor: [imzo] CRC, siqilgan, ochilgan (4 yoki ZIP64 da 8 baytdan). Uchala qiymat katalog bilan aynan teng.
        Span<byte> d = stackalloc byte[24];
        if (!ReadAt(s, prev.DataEnd, d[..(int)gap])) return false;
        var hasSig = BinaryPrimitives.ReadUInt32LittleEndian(d) == SigDescriptor && gap is 16 or 24;
        var v = hasSig ? d[4..(int)gap] : d[..(int)gap];
        if (v.Length is not (12 or 20)) return false;
        var wide = v.Length == 20;
        var crc = BinaryPrimitives.ReadUInt32LittleEndian(v);
        long comp = wide ? (long)BinaryPrimitives.ReadUInt64LittleEndian(v[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(v[4..]);
        long uncomp = wide ? (long)BinaryPrimitives.ReadUInt64LittleEndian(v[12..]) : BinaryPrimitives.ReadUInt32LittleEndian(v[8..]);
        return crc == prev.Crc && comp == prev.Compressed && uncomp == prev.Uncompressed;
    }

    private UploadVerdict? CheckName(string name, ref bool hasManifest, ref bool hasMimetype, ref int nested)
    {
        var path = name.Replace('\\', '/');
        if (path.Equals("META-INF/manifest.xml", StringComparison.OrdinalIgnoreCase)) hasManifest = true;
        if (path.Equals("mimetype", StringComparison.Ordinal)) hasMimetype = true;
        if (path.EndsWith('/')) return null; // katalog
        var leaf = path[(path.LastIndexOf('/') + 1)..];
        // Windows oxiridagi nuqta va bo'shliqlarni tashlab yuboradi ("setup.exe." → setup.exe)
        leaf = leaf.TrimEnd('.', ' ');
        if (leaf.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase)) return UploadVerdict.Reject(UploadRejection.Macro, name);
        if (path.StartsWith("xl/macrosheets/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("xl/intlmacrosheets/", StringComparison.OrdinalIgnoreCase))
            return UploadVerdict.Reject(UploadRejection.Macro, name); // Excel 4.0 (XLM) makroslari
        // NTFS oqimi: "a.exe::$DATA" diskka a.exe bo'lib yoziladi — ikkala ko'rinish ham tekshiriladi
        var colon = leaf.IndexOf(':');
        foreach (var candidate in colon >= 0 ? new[] { leaf, leaf[..colon].TrimEnd('.', ' ') } : [leaf])
        {
            var ext = Path.GetExtension(candidate).ToLowerInvariant();
            if (ext.Length > 1 && _blocked.Contains(ext)) return UploadVerdict.Reject(UploadRejection.ArchiveBlockedContent, name);
            if (ext.Length > 1 && ArchiveExt.Contains(ext)) nested++;
        }
        return null;
    }

    /// <summary>OpenDocument makroslari: Basic/ (StarBasic) yoki Scripts/ (Python/JS/BeanShell) papkalari.</summary>
    private static bool IsOdfScript(string name)
    {
        var p = name.Replace('\\', '/');
        return (p.StartsWith("Basic/", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase)) && !p.EndsWith('/');
    }

    private static string DecodeName(byte[] raw, bool utf8)
    {
        // CP437 kengaytma harflari ASCII bilan bir xil; boshqa baytlar uchun Latin-1 yetarli (faqat kengaytma/yo'l solishtiriladi)
        return utf8 ? Encoding.UTF8.GetString(raw) : Encoding.Latin1.GetString(raw);
    }

    /// <summary>Info-ZIP Unicode Path (0x7075). false — blok bor, lekin buzilgan/noma'lum versiya (ishonmaymiz).</summary>
    private static bool UnicodePath(ReadOnlySpan<byte> extra, byte[] rawName, out string? name)
    {
        name = null;
        if (!HasExtra(extra, 0x7075)) return true;
        var f = FindExtra(extra, 0x7075);
        if (f.Length < 6 || f[0] != 1) return false;
        // NameCRC32 sarlavhadagi asosiy nomniki bo'lishi shart (aks holda ba'zi ochuvchilar blokni e'tiborsiz qoldiradi, ba'zilari — yo'q)
        if (BinaryPrimitives.ReadUInt32LittleEndian(f[1..]) != Crc32.Compute(rawName)) return false;
        try { name = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(f[5..]); }
        catch (DecoderFallbackException) { return false; }
        return true;
    }

    /// <summary>Extra maydon bloklari aniq tugaydi (kesilgan/ortiqcha bayt yo'q) va Unicode Path (0x7075) ko'pi bilan bitta.</summary>
    private static bool ExtraWellFormed(ReadOnlySpan<byte> extra)
    {
        var p = 0;
        var unicode = 0;
        while (p < extra.Length)
        {
            if (p + 4 > extra.Length) return false;
            var hid = BinaryPrimitives.ReadUInt16LittleEndian(extra[p..]);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(p + 2)..]);
            if (p + 4 + size > extra.Length) return false;
            if (hid == 0x7075 && ++unicode > 1) return false;
            p += 4 + size;
        }
        return true;
    }

    private static bool HasExtra(ReadOnlySpan<byte> extra, ushort id)
    {
        var p = 0;
        while (p + 4 <= extra.Length)
        {
            var hid = BinaryPrimitives.ReadUInt16LittleEndian(extra[p..]);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(p + 2)..]);
            if (hid == id) return true;
            p += 4 + size;
        }
        return false;
    }

    /// <summary>Normallashtirilgan (NFC) nomlar aynan teng. Eski (UTF-8 bayrog'isiz, ASCII bo'lmagan) nomli arxivlar ham shu sababli rad bo'lishi mumkin.</summary>
    private static bool SameName(string a, string b)
    {
        try { return string.Equals(a.Normalize(NormalizationForm.FormC), b.Normalize(NormalizationForm.FormC), StringComparison.Ordinal); }
        catch (ArgumentException) { return false; } // yaroqsiz Unicode
    }

    /// <summary>Extra maydondan berilgan ID li blok; topilmasa bo'sh. Buzilgan tuzilma ham bo'sh (katalog tekshiruvi buni boshqa joyda ushlaydi).</summary>
    private static ReadOnlySpan<byte> FindExtra(ReadOnlySpan<byte> extra, ushort id)
    {
        var p = 0;
        while (p + 4 <= extra.Length)
        {
            var hid = BinaryPrimitives.ReadUInt16LittleEndian(extra[p..]);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(p + 2)..]);
            if (p + 4 + size > extra.Length) return default;
            if (hid == id) return extra.Slice(p + 4, size);
            p += 4 + size;
        }
        return default;
    }

    private static bool Next64(ReadOnlySpan<byte> z, ref int p, out long v)
    {
        v = 0;
        if (p + 8 > z.Length) return false;
        var x = BinaryPrimitives.ReadUInt64LittleEndian(z[p..]);
        p += 8;
        if (x > long.MaxValue) return false;
        v = (long)x;
        return true;
    }

    private static bool ReadAt(Stream s, long offset, Span<byte> dst)
    {
        if (offset < 0 || offset + dst.Length > s.Length) return false;
        s.Position = offset;
        return s.ReadAtLeast(dst, dst.Length, throwOnEndOfStream: false) == dst.Length;
    }

    private static bool Skip(Stream s, int count)
    {
        Span<byte> b = stackalloc byte[512];
        while (count > 0)
        {
            var n = s.Read(b[..Math.Min(b.Length, count)]);
            if (n <= 0) return false;
            count -= n;
        }
        return true;
    }

    /// <summary>Asosiy oqimning [offset, offset+length) oralig'ini ketma-ket o'qish (katalogni BufferedStream bilan o'qish uchun).</summary>
    /// <param name="trickleTail">
    /// &gt;0 bo'lsa oxirgi shuncha baytdan oldin katta o'qish chegarada to'xtaydi, oxirgi baytlar esa 1 tadan beriladi.
    /// DeflateStream o'qib-oldi buferi shunda ortiqcha bayt ushlamaydi: oqim tugaganda Position = haqiqatda iste'mol qilingan bayt.
    /// </param>
    private sealed class SubReadStream(Stream inner, long offset, long length, int trickleTail = 0) : Stream
    {
        private long _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int off, int count) => Read(buffer.AsSpan(off, count));
        public override int Read(Span<byte> buffer)
        {
            var left = length - _pos;
            if (left <= 0) return 0;
            if (buffer.Length > left) buffer = buffer[..(int)left];
            if (trickleTail > 0 && buffer.Length > 1)
                buffer = buffer[..(int)(left > trickleTail ? Math.Min(buffer.Length, left - trickleTail) : 1)];
            inner.Position = offset + _pos;
            var n = inner.Read(buffer);
            _pos += n;
            return n;
        }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int off, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { } // asosiy oqim chaqiruvchiniki
    }
}

/// <summary>CRC-32 (IEEE 802.3, ZIP) — jadval bilan.</summary>
internal static class Crc32
{
    public const uint Seed = 0xFFFFFFFF;
    private static readonly uint[] Table = Build();

    private static uint[] Build()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        var t = Table;
        foreach (var b in data) crc = t[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    public static uint Final(uint crc) => ~crc;
    public static uint Compute(ReadOnlySpan<byte> data) => Final(Update(Seed, data));
}

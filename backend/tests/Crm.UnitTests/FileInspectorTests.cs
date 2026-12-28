using System.IO.Compression;
using System.Text;
using Crm.Infrastructure.Uploads;

namespace Crm.UnitTests;

public class FileInspectorTests
{
    private static UploadVerdict Inspect(byte[] b, UploadSafetyOptions? o = null) =>
        (o is null ? FileInspector.Default : new FileInspector(o)).Inspect(new MemoryStream(b));

    /// <summary>Haqiqiy deflate oqimi (boshi ochiladi) + to'ldiruvchi — kerakli siqilgan hajm uchun.</summary>
    private static byte[] Deflated(int totalLen)
    {
        var ms = new MemoryStream();
        using (var d = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) d.Write(new byte[1000]);
        var head = ms.ToArray();
        return [.. head, .. new byte[Math.Max(0, totalLen - head.Length)]];
    }

    private static UploadVerdict InspectNamed(byte[] b, string name, bool av = true, UploadSafetyOptions? o = null) =>
        (o is null ? FileInspector.Default : new FileInspector(o)).Inspect(new MemoryStream(b), name, av);

    private static void Rejected(UploadRejection r, UploadVerdict v, string? detail = null)
    {
        Assert.False(v.Allowed);
        Assert.Equal(r, v.Rejection);
        Assert.Equal(UploadVerdict.CodeOf(r), v.Code);
        if (detail is not null) Assert.Equal(detail, v.Detail);
    }

    public static TheoryData<byte[]> Executables => new()
    {
        { [0x4D, 0x5A, 0x90, 0x00, 0x03] },                       // PE / DOS
        { [0x7F, 0x45, 0x4C, 0x46, 0x02, 0x01] },                 // ELF
        { [0xFE, 0xED, 0xFA, 0xCE, 0, 0, 0, 7] },                 // Mach-O 32 BE
        { [0xFE, 0xED, 0xFA, 0xCF, 0, 0, 0, 7] },                 // Mach-O 64 BE
        { [0xCE, 0xFA, 0xED, 0xFE, 7, 0, 0, 0] },                 // Mach-O 32 LE
        { [0xCF, 0xFA, 0xED, 0xFE, 7, 0, 0, 1] },                 // Mach-O 64 LE
        { [0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 0x34] },              // fat Mach-O / Java class
        { "#!/bin/sh\nrm -rf /\n"u8.ToArray() },                  // shebang
        { [0x4C, 0x00, 0x00, 0x00, 0x01, 0x14, 0x02, 0x00, 0, 0, 0, 0, 0xC0, 0, 0, 0] }, // .lnk
    };

    [Theory, MemberData(nameof(Executables))]
    public void Executables_are_detected_by_content_regardless_of_name(byte[] b) =>
        Rejected(UploadRejection.Executable, Inspect([.. b, .. new byte[64]]));

    [Fact]
    public void Ordinary_files_pass_and_stream_is_rewound()
    {
        foreach (var b in new[] { "%PDF-1.4\n%%EOF"u8.ToArray(), "Salom, dunyo"u8.ToArray(), [], [0x4D], new byte[900 * 1024],
                     "X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*"u8.ToArray() })
        {
            var s = new MemoryStream(b) { Position = b.Length / 2 };
            Assert.Equal(UploadVerdict.Ok, FileInspector.Default.Inspect(s));
            Assert.Equal(0, s.Position);
        }
    }

    // ---------- OLE2 ----------
    [Theory]
    [InlineData("_VBA_PROJECT", 2)]
    [InlineData("VBA", 1)]
    [InlineData("_vba_project_cur", 1)]
    [InlineData("Macros", 1)]
    public void Ole_with_vba_project_is_macro(string name, byte type) =>
        Rejected(UploadRejection.Macro, Inspect(OleCraft.Build(null, ("WordDocument", 2), (name, type))));

    [Fact]
    public void Ole_without_macros_passes_and_text_mentioning_vba_is_not_a_false_positive()
    {
        var doc = OleCraft.Build(null, ("WordDocument", 2), ("1Table", 2), ("\u0005SummaryInformation", 2));
        Assert.True(Inspect(doc).Allowed);
        // "_VBA_PROJECT" matn sifatida (katalog yozuvi emas, 128 chegarasida emas)
        var text = Encoding.Unicode.GetBytes("xx _VBA_PROJECT haqida maqola");
        var withText = doc.Concat(new byte[37]).Concat(text).ToArray();
        Assert.True(Inspect(withText).Allowed);
    }

    [Fact]
    public void Msi_installer_is_executable()
    {
        byte[] msi = [0x84, 0x10, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46];
        Rejected(UploadRejection.Executable, Inspect(OleCraft.Build(msi, ("\u0005SummaryInformation", 2))));
    }

    // ---------- ZIP: haqiqiy arxivlar ----------
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // data descriptor bilan
    public void Real_docx_and_zip_pass(bool nonSeekable)
    {
        var docx = ZipCraft.Real(nonSeekable, ("[Content_Types].xml", "<Types/>"u8.ToArray()), ("word/document.xml", Encoding.UTF8.GetBytes(new string('a', 50_000))),
            ("word/_rels/document.xml.rels", "<Relationships/>"u8.ToArray()), ("docProps/core.xml", "<x/>"u8.ToArray()));
        Assert.Equal(UploadVerdict.Ok, Inspect(docx));
        var zip = ZipCraft.Real(nonSeekable, ("hisobot.pdf", "%PDF-1.4"u8.ToArray()), ("rasmlar/", []), ("rasmlar/a.png", new byte[1000]),
            ("ichki.zip", ZipCraft.Real(false, ("a.txt", "salom"u8.ToArray()))), ("bo'sh.txt", []));
        Assert.Equal(UploadVerdict.Ok, Inspect(zip));
    }

    [Fact]
    public void Docx_with_vba_project_is_macro()
    {
        var docm = ZipCraft.Real(false, ("[Content_Types].xml", "<Types/>"u8.ToArray()), ("word/document.xml", "<w/>"u8.ToArray()), ("word/vbaProject.bin", OleCraft.Build()));
        Rejected(UploadRejection.Macro, Inspect(docm), "word/vbaProject.bin");
        Rejected(UploadRejection.Macro, Inspect(ZipCraft.Real(false, ("x/y/VBAPROJECT.BIN", [1]))));
        Rejected(UploadRejection.Macro, Inspect(ZipCraft.Real(false, ("xl/macrosheets/sheet1.xml", [1]))));
    }

    [Fact]
    public void Odf_with_basic_macros_is_macro_but_plain_basic_folder_is_not()
    {
        Rejected(UploadRejection.Macro, Inspect(ZipCraft.Real(false, ("mimetype", "application/vnd.oasis.opendocument.text"u8.ToArray()),
            ("content.xml", "<x/>"u8.ToArray()), ("META-INF/manifest.xml", "<m/>"u8.ToArray()), ("Basic/Standard/Module1.xml", "<s/>"u8.ToArray()))));
        Assert.True(Inspect(ZipCraft.Real(false, ("Basic/qoidalar.txt", "a"u8.ToArray()))).Allowed);
    }

    [Theory]
    [InlineData("setup.exe")]
    [InlineData("papka/Ichki/SETUP.EXE")]
    [InlineData("papka\\run.bat")]
    [InlineData("hisob.pdf.exe")]
    [InlineData("setup.exe.")]
    [InlineData("setup.exe  ")]
    [InlineData("a.exe::$DATA")]
    [InlineData("disk.iso")]
    [InlineData("report.docm")]
    [InlineData("x.vhd")]
    [InlineData("y.lnk")]
    public void Archive_with_blocked_entry_is_rejected_with_entry_name(string entry) =>
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("ok.txt", "a"u8.ToArray()), (entry, [0x4D, 0x5A]))), entry);

    [Fact]
    public void Blocked_list_is_configurable()
    {
        var zip = ZipCraft.Real(false, ("skript.py", "print(1)"u8.ToArray()));
        Assert.True(Inspect(zip).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(zip, new UploadSafetyOptions { ArchiveBlockedExtensions = "py, .exe" }), "skript.py");
    }

    [Fact]
    public void Unicode_path_extra_field_name_is_checked_too()
    {
        // asosiy nom va Unicode Path farq qilsa — turli dasturlar turli nom ko'radi: buzilgan
        var zip = ZipCraft.Build([new("hisobot.txt", "a"u8.ToArray(), CdExtra: ZipCraft.UnicodePathExtra("hisobot.exe"))]);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(zip), "malformed");
        var local = ZipCraft.Build([new("hisobot.txt", "a"u8.ToArray(), LocalExtra: ZipCraft.UnicodePathExtra("hisobot.scr"))]);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(local), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("papka/a.txt", "a"u8.ToArray(), CdExtra: ZipCraft.UnicodePathExtra("papka/b.txt"))])), "malformed");
        // mos kelsa — o'tadi; taqiqlangan nom ikkalasida bo'lsa — nom bo'yicha rad
        Assert.True(Inspect(ZipCraft.Build([new("hisobot.txt", "a"u8.ToArray(), CdExtra: ZipCraft.UnicodePathExtra("hisobot.txt"))])).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("setup.exe", "a"u8.ToArray(), CdExtra: ZipCraft.UnicodePathExtra("setup.exe"))])), "setup.exe");
        // buzilgan Unicode Path bloki (noma'lum versiya) — ishonmaymiz
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", "a"u8.ToArray(), CdExtra: [0x75, 0x70, 6, 0, 9, 0, 0, 0, 0, (byte)'a'])])), "malformed");
    }

    [Fact]
    public void Encrypted_entry_is_rejected()
    {
        var zip = ZipCraft.Build([new("ochiq.txt", "a"u8.ToArray()), new("maxfiy.txt", new byte[40], Flags: 1, Method: 8, ClaimUncompressed: 20)]);
        Rejected(UploadRejection.ArchiveEncrypted, Inspect(zip), "maxfiy.txt");
    }

    // ---------- ZIP: bomba belgilari ----------
    [Fact]
    public void High_ratio_entry_is_a_bomb()
    {
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build([new("big.txt", Deflated(1000), Method: 8, ClaimUncompressed: 2L * 1024 * 1024 * 1024)])));
        // nisbat katta, lekin hajm kichik (10 MB dan kam) — oddiy siqilgan matn
        Assert.True(Inspect(ZipCraft.Real(false, ("ok.txt", new byte[5 * 1024 * 1024]))).Allowed);
    }

    [Fact]
    public void Total_uncompressed_over_limit_is_a_bomb()
    {
        // katalogdagi da'vo: 200 MB / 1.1 MB ≈ 190 < 200 — alohida yozuvlar o'tadi, jami 1.2 GB (ochishdan oldin rad)
        var part = Deflated(1_100_000);
        var entries = Enumerable.Range(0, 6).Select(i => new ZEntry($"f{i}.bin", part, Method: 8, ClaimUncompressed: 200L * 1024 * 1024)).ToList();
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build(entries)), "total");
        // haqiqiy ochish bilan: kichik chegara, 300 KB tasodifiy ma'lumotli yozuvlar
        var rnd = new Random(7);
        var files = Enumerable.Range(0, 4).Select(i => { var b = new byte[300_000]; rnd.NextBytes(b); return ($"r{i}.bin", b); }).ToArray();
        var opt = new UploadSafetyOptions { MaxArchiveUncompressedBytes = 1_000_000 };
        Assert.True(Inspect(ZipCraft.Real(false, files[..3]), opt).Allowed);
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Real(false, files), opt), "total");
    }

    [Fact]
    public void Too_many_entries_or_nested_archives_is_a_bomb()
    {
        var opt = new UploadSafetyOptions { MaxArchiveEntries = 5, MaxNestedArchives = 2 };
        var six = Enumerable.Range(0, 6).Select(i => new ZEntry($"f{i}.txt", [1])).ToList();
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build(six), opt));
        Assert.True(Inspect(ZipCraft.Build(six.Take(5).ToList()), opt).Allowed);
        var nested = Enumerable.Range(0, 3).Select(i => new ZEntry($"n{i}.zip", [1])).ToList();
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build(nested), opt), "nested");
        // standart: 10 000 dan ko'p yozuv
        var many = Enumerable.Range(0, 10_001).Select(i => new ZEntry($"{i}", [])).ToList();
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build(many)));
    }

    [Fact]
    public void Overlapping_entries_are_a_bomb()
    {
        var zip = ZipCraft.Build([new("a.txt", new byte[100]), new("a.txt", new byte[100], CdOffsetOverride: 0)]);
        Rejected(UploadRejection.ArchiveBomb, Inspect(zip), "overlap");
    }

    // ---------- ZIP: ZIP64 ----------
    [Fact]
    public void Zip64_archives_are_parsed()
    {
        var clean = ZipCraft.Build([new("a.txt", "salom"u8.ToArray()), new("b/c.txt", new byte[300])], zip64: true);
        using (var z = new ZipArchive(new MemoryStream(clean))) Assert.Equal(2, z.Entries.Count); // to'g'ri yasalganini .NET ham tasdiqlaydi
        Assert.Equal(UploadVerdict.Ok, Inspect(clean));
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", [1]), new("setup.exe", [1])], zip64: true)), "setup.exe");
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build([new("big", Deflated(100), Method: 8, ClaimUncompressed: 5L << 30)], zip64: true)));
    }

    // ---------- ZIP: buzilgan / aylanib o'tishga urinish ----------
    [Fact]
    public void Malformed_or_ambiguous_zips_are_rejected()
    {
        void Bad(byte[] b) => Rejected(UploadRejection.ArchiveBlockedContent, Inspect(b), "malformed");
        var good = ZipCraft.Build([new("a.txt", "salom"u8.ToArray())]);
        Assert.True(Inspect(good).Allowed);

        Bad(good[..^5]);                                                               // kesilgan
        Bad([.. good, .. "trailing"u8.ToArray()]);                                     // EOCD oxirda emas
        Bad("PK\x03\x04 bu zip emas"u8.ToArray());                                     // EOCD yo'q
        // katalogda yo'q yashirin lokal yozuv (oqimli ochuvchilar uni chiqaradi)
        var hidden = ZipCraft.Build([new("a.txt", "salom"u8.ToArray())], beforeCd: Hdr("setup.exe", [0x4D, 0x5A]));
        Bad(hidden);
        // lokal sarlavha nomi katalogdagidan farqli
        Bad(ZipCraft.Build([new("a.txt", "salom"u8.ToArray(), LocalName: "a.exe")]));
        // izohda ikkinchi (soxta) EOCD — turli dasturlar turli katalogni ko'radi
        var fakeEocd = Encoding.Latin1.GetString([0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Bad(ZipCraft.Build([new("a.txt", "salom"u8.ToArray())], comment: fakeEocd));
        // "stored", lekin hajmlar farqli
        Bad(ZipCraft.Build([new("a.txt", new byte[10], ClaimUncompressed: 99)]));
        // katalog ofseti noto'g'ri
        var shifted = (byte[])good.Clone();
        shifted[^6] ^= 1;
        Bad(shifted);
    }

    // ---------- oldiga ma'lumot qo'shilgan ZIP, ZIP nomli boshqa fayl ----------
    [Fact]
    public void Zip_with_prefixed_data_is_malformed()
    {
        var zip = ZipCraft.Real(false, ("setup.exe", [0x4D, 0x5A]));
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect([.. "%PDF-1.4\n%%EOF\n"u8.ToArray(), .. zip]), "malformed"); // PDF + ZIP poliglot
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect([0xFF, 0xD8, 0xFF, 0xE0, .. new byte[5000], .. zip]), "malformed"); // JPEG + ZIP
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect([.. "salom"u8.ToArray(), .. ZipCraft.Build([new("a.txt", [1])], comment: "izoh")]), "malformed");
        // EOCD maydonlari "buzilgan" (izoh uzunligi, katalog ofseti) — yumshoq ochuvchilar baribir ochadi: rad
        var badComment = (byte[])zip.Clone(); badComment[^2] = 0x40;                       // izoh uzunligi 64, izoh yo'q
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect([.. "%PDF-1.4\n"u8.ToArray(), .. badComment]), "malformed");
        var badOffset = (byte[])zip.Clone(); badOffset[^6] = 0xFF; badOffset[^5] = 0xFF;    // katalog ofseti fayldan tashqarida
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect([0xFF, 0xD8, 0xFF, 0xE0, .. badOffset]), "malformed");
        // markaziy sarlavha faylning boshida, EOCD oxirida (oraliq 2 MB)
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect([.. "PK\x01\x02"u8.ToArray(), .. new byte[2_000_000], 0x50, 0x4B, 0x05, 0x06, .. new byte[18]]), "malformed");
        // EOCD imzosi tasodifan uchrasa ham, markaziy sarlavha imzosi yo'q bo'lsa — oddiy fayl
        byte[] noise = [.. new byte[100], 0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 1, 0, 1, 0, 0xFF, 0xFF, 0xFF, 0x7F, 0xFF, 0xFF, 0xFF, 0x7F, 0, 0, 1, 2, 3];
        Assert.True(Inspect(noise).Allowed);
    }

    [Fact]
    public void Fake_eocd_in_comment_is_malformed()
    {
        // haqiqiy EOCD izohi ichida soxta EOCD: orqadan qidiruvchi ochuvchilar soxtasini oladi
        var fake = Encoding.Latin1.GetString([0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", [1])], comment: "x" + fake)), "malformed");
        Assert.True(Inspect(ZipCraft.Build([new("a.txt", [1])], comment: "oddiy izoh")).Allowed);
    }

    [Theory]
    [InlineData("hisobot.docx")]
    [InlineData("jadval.XLSX")]
    [InlineData("arxiv.zip")]
    [InlineData("kitob.epub")]
    [InlineData("taqdimot.odp")]
    public void Zip_based_extension_must_be_a_zip(string name)
    {
        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed("Rar!\x1A\x07\x00 rar ichida"u8.ToArray(), name), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed("oddiy matn"u8.ToArray(), name), "malformed");
        Assert.True(InspectNamed(ZipCraft.Real(false, ("a.xml", "<a/>"u8.ToArray())), name).Allowed);
        Assert.True(InspectNamed("oddiy matn"u8.ToArray(), "hisobot.txt").Allowed);
    }

    [Fact]
    public void Password_protected_office_document_is_encrypted()
    {
        var enc = OleCraft.Build(null, ("EncryptionInfo", 2), ("EncryptedPackage", 2));
        Rejected(UploadRejection.ArchiveEncrypted, InspectNamed(enc, "maxfiy.docx"));
        Rejected(UploadRejection.ArchiveEncrypted, Inspect(enc));
    }

    // ---------- ichini o'qib bo'lmaydigan arxivlar ----------
    public static TheoryData<string, byte[]> Opaque => new()
    {
        { "rar4", [.. "Rar!\x1A\x07\x00"u8.ToArray(), .. new byte[50]] },
        { "rar5", [.. "Rar!\x1A\x07\x01\x00"u8.ToArray(), .. new byte[50]] },
        { "7z", [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4, .. new byte[50]] },
        { "gzip", [0x1F, 0x8B, 0x08, 0, .. new byte[50]] },
        { "xz", [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00, .. new byte[50]] },
        { "bzip2", [.. "BZh9"u8.ToArray(), 0x31, 0x41, 0x59, 0x26, 0x53, 0x59, .. new byte[50]] },
        { "cab", [.. "MSCF"u8.ToArray(), 0, 0, 0, 0, .. new byte[50]] },
        { "zstd", [0x28, 0xB5, 0x2F, 0xFD, .. new byte[50]] },
        { "tar", [.. new byte[257], .. "ustar\x0000"u8.ToArray(), .. new byte[300]] },
    };

    [Theory, MemberData(nameof(Opaque))]
    public void Opaque_archives_pass_to_antivirus_but_are_rejected_without_it(string kind, byte[] b)
    {
        Assert.True(InspectNamed(b, "a." + kind, av: true).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed(b, "a." + kind, av: false), "uninspectable");
        Assert.True(Inspect("BZh9 matn bilan boshlanadi, lekin bzip2 emas"u8.ToArray(), null).Allowed);
    }

    // ---------- ichki arxivlar (bir daraja) ----------
    [Fact]
    public void Nested_zip_is_inspected_one_level_deep()
    {
        var docm = ZipCraft.Real(false, ("[Content_Types].xml", "<Types/>"u8.ToArray()), ("word/vbaProject.bin", OleCraft.Build()));
        Rejected(UploadRejection.Macro, Inspect(ZipCraft.Real(false, ("hujjatlar/shartnoma.docx", docm))), "hujjatlar/shartnoma.docx → word/vbaProject.bin");
        var inner = ZipCraft.Real(false, ("readme.txt", "a"u8.ToArray()), ("setup.exe", [0x4D, 0x5A]));
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("ichki.zip", inner))), "ichki.zip → setup.exe");
        // "stored" (siqilmagan) ichki arxiv ham, nomi arxivga o'xshamasa ham (mazmun bo'yicha)
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("rasm.jpg", inner)])), "rasm.jpg → setup.exe");
        // ichki OLE'dagi makros
        Rejected(UploadRejection.Macro, Inspect(ZipCraft.Real(false, ("eski.doc", OleCraft.Build(null, ("Macros", 1))))));
        // toza ichki arxiv
        Assert.True(Inspect(ZipCraft.Real(false, ("ichki.zip", ZipCraft.Real(false, ("a.txt", "salom"u8.ToArray()))))).Allowed);
        // ichki arxiv buzilgan
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("ichki.zip", inner[..^10]))), "ichki.zip: malformed");
    }

    [Fact]
    public void Disguised_executable_inside_archive_is_rejected()
    {
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("faktura.pdf", [0x4D, 0x5A, 0x90, 0, 3]))), "faktura.pdf");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(true, ("o'rnatish", "#!/bin/sh\nid\n"u8.ToArray()))), "o'rnatish");
    }

    // To'liq tekshirib bo'lmaydigan har narsa — antivirus rejimidan qat'i nazar rad
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Uncheckable_nested_content_is_rejected_in_every_mode(bool av)
    {
        var level2 = ZipCraft.Real(false, ("b.zip", ZipCraft.Real(false, ("readme.txt", "a"u8.ToArray())))); // toza, lekin 2-daraja
        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed(ZipCraft.Real(false, ("a.zip", level2)), "x.zip", av), "a.zip → b.zip: uninspectable");

        var big = ZipCraft.Real(false, ("ichki.zip", ZipCraft.Build([new("a.txt", new byte[300_000]), new("b.txt", "a"u8.ToArray())])));
        var small = new UploadSafetyOptions { MaxNestedInspectBytes = 100_000 };
        Rejected(UploadRejection.ArchiveBomb, InspectNamed(big, "x.zip", av, small), "ichki.zip: nested-budget");
        Assert.True(InspectNamed(big, "x.zip", av).Allowed); // standart byudjet (50 MB) yetadi
        // byudjet butun yuklash uchun umumiy: 3 × 40 KB > 100 KB
        var three = ZipCraft.Real(false, Enumerable.Range(0, 3).Select(i => ($"i{i}.zip", ZipCraft.Build([new("a.txt", new byte[40_000])]))).ToArray());
        Rejected(UploadRejection.ArchiveBomb, InspectNamed(three, "x.zip", av, small), "i2.zip: nested-budget");

        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed(ZipCraft.Real(false, ("a.rar", "Rar!\x1A\x07\x00xx"u8.ToArray())), "x.zip", av), "a.rar: uninspectable");
        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed(ZipCraft.Real(false, ("eski.tar.gz", [0x1F, 0x8B, 0x08, 0, 0, 0])), "x.zip", av), "eski.tar.gz: uninspectable");
        var lzma = ZipCraft.Build([new("a.txt", new byte[20], Method: 14, ClaimUncompressed: 40)]); // LZMA
        Rejected(UploadRejection.ArchiveBlockedContent, InspectNamed(lzma, "x.zip", av), "a.txt: uninspectable");
    }

    [Fact]
    public void Decompressed_size_must_match_the_directory_exactly()
    {
        var data = Encoding.UTF8.GetBytes(new string('x', 10_000));
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build([new("a.txt", Def(data), Method: 8, ClaimUncompressed: 5_000)])), "a.txt: size"); // yolg'on kichik hajm
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", Def(data), Method: 8, ClaimUncompressed: 20_000)])), "a.txt: malformed");
        Assert.True(Inspect(ZipCraft.Build([new("a.txt", Def(data), Method: 8, ClaimUncompressed: data.Length)])).Allowed);
        // "bo'sh" deb da'vo, lekin ichida ma'lumot
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build([new("a.txt", Def([1, 2, 3]), Method: 8, ClaimUncompressed: 0)])), "a.txt: size");
        // ichki arxiv ham aniq hajm bilan
        var inner = ZipCraft.Build([new("b.txt", Def(data), Method: 8, ClaimUncompressed: 1_000)]);
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Real(false, ("ichki.zip", inner))), "ichki.zip → b.txt: size");
    }

    [Fact]
    public void Entries_are_never_skipped_by_name()
    {
        // "katalog" nomli, lekin ichida dastur
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("papka/", [0x4D, 0x5A, 0x90, 0])])), "papka/: malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("papka/", Def([0x4D, 0x5A]), Method: 8, ClaimUncompressed: 2)])), "papka/: malformed");
        Assert.True(Inspect(ZipCraft.Build([new("papka/", []), new("papka/a.txt", "a"u8.ToArray())])).Allowed);
    }

    [Fact]
    public void Nested_entries_pass_the_same_gates_as_the_top_level()
    {
        // ZIP asosidagi nom, lekin ZIP emas
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("shartnoma.docx", "oddiy matn"u8.ToArray()))), "shartnoma.docx: malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("bo'sh.xlsx", []))), "bo'sh.xlsx: malformed");
        // ZIP bilan boshlanmaydigan yozuv ichida yashirin ZIP (oldiga PDF qo'shilgan) — 1 MB dan keyin ham
        var hidden = ZipCraft.Real(false, ("setup.exe", [0x4D, 0x5A]));
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("hisobot.pdf", [.. "%PDF-1.4\n"u8.ToArray(), .. new byte[1_000_000], .. hidden]))), "hisobot.pdf: malformed");
        // ichki ZIP ichida yashirin ZIP
        var innerHidden = ZipCraft.Real(false, ("rasm.jpg", [0xFF, 0xD8, 0xFF, .. hidden]));
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("ichki.zip", innerHidden))), "ichki.zip → rasm.jpg: malformed");
        // faqat EOCD imzosi (markaziy sarlavhasiz) — tasodif, o'tadi
        Assert.True(Inspect(ZipCraft.Real(false, ("a.bin", [.. new byte[100], 0x50, 0x4B, 0x05, 0x06, .. new byte[30]]))).Allowed);
    }

    [Fact]
    public void Nested_ole_with_hidden_zip_is_rejected()
    {
        // .doc: haqiqiy OLE (makrossiz) + oxiriga setup.exe li ZIP qo'shilgan
        byte[] doc = [.. OleCraft.Build(), .. ZipCraft.Real(false, ("setup.exe", [0x4D, 0x5A, 0x90, 0]))];
        Assert.True(FileInspector.Default.Inspect(new MemoryStream(OleCraft.Build())).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(doc), "malformed");                                   // yuqori daraja
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Real(false, ("eski.doc", doc))), "eski.doc: malformed"); // ichki
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("eski.doc", doc)])), "eski.doc: malformed");   // ichki, stored
    }

    [Fact]
    public void Nested_entries_get_the_same_verdicts_as_top_level_files()
    {
        // har bir namuna: yuqori darajadagi hukm va xuddi shu fayl arxiv ichida bo'lgandagi hukm bir xil turdagi rad
        var samples = new (string Name, byte[] Data)[]
        {
            ("maxfiy.docx", OleCraft.Build(null, ("EncryptionInfo", 2), ("EncryptedPackage", 2))),
            ("eski.doc", OleCraft.Build(null, ("Macros", 1))),
            ("shartnoma.docx", "oddiy matn"u8.ToArray()),
            ("rasm.jpg", [0xFF, 0xD8, 0xFF, .. ZipCraft.Real(false, ("a.exe", [0x4D, 0x5A]))]),
            ("hujjat.pdf", [0x4D, 0x5A, 0x90, 0]),
            ("ichki.zip", ZipCraft.Real(false, ("setup.exe", [0x4D, 0x5A]))),
        };
        foreach (var (name, data) in samples)
        {
            var top = InspectNamed(data, name, av: true);
            var nested = Inspect(ZipCraft.Real(false, (name, data)));
            Assert.False(top.Allowed, name);
            Assert.False(nested.Allowed, name);
            if (top.Rejection != UploadRejection.Executable) Assert.Equal(top.Rejection, nested.Rejection);
            else Assert.Equal(UploadRejection.ArchiveBlockedContent, nested.Rejection); // ichidagi dastur — arxiv taqiqlangan mazmuni
        }
    }

    [Fact]
    public void Extra_fields_must_be_well_formed_and_unicode_path_crc_must_match()
    {
        var up = ZipCraft.UnicodePathExtra("a.txt");
        byte[] truncated = [0x99, 0x99, 10, 0, 1, 2]; // blok hajmi 10, lekin 2 bayt
        byte[] stray = [.. up, 0x01, 0x02];             // bloklardan keyin ortiqcha bayt
        foreach (var bad in new[] { [.. up, .. up], truncated, stray, ZipCraft.UnicodePathExtra("a.txt", crcOfName: "b.txt") })
        {
            Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", "x"u8.ToArray(), CdExtra: bad)])), "malformed");
            Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", "x"u8.ToArray(), LocalExtra: bad)])), "malformed");
        }
        Assert.True(Inspect(ZipCraft.Build([new("a.txt", "x"u8.ToArray(), CdExtra: up, LocalExtra: up)])).Allowed);
    }

    [Fact]
    public void Local_header_must_agree_with_directory_and_data_must_match_crc()
    {
        var data = Encoding.UTF8.GetBytes(new string('q', 5000));
        ZEntry ok = new("a.txt", Def(data), Method: 8, ClaimUncompressed: data.Length);
        Assert.True(Inspect(ZipCraft.Build([ok])).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { LocalUncompressed = 4000 }])), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { LocalCompressed = ok.Data.Length + 1 }])), "malformed");
        // CRC ochilgan mazmunga mos emas (katalog ham, lokal ham bir xil — lekin ma'lumot boshqa)
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { Crc = 0x12345678 }])), "a.txt: malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("b.txt", "salom"u8.ToArray(), Crc: 1)])), "b.txt: malformed");
        // bo'sh deb da'vo, CRC esa bo'sh emas
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("c.txt", Def([]), Method: 8, ClaimUncompressed: 0, Crc: 5)])), "c.txt: malformed");
    }

    [Fact]
    public void Data_hidden_after_the_deflate_stream_is_malformed()
    {
        var data = Encoding.UTF8.GetBytes(new string('z', 3000));
        // deflate oqimi tugagach yozuv ichida 20 KB "yashirin" bayt (DeflateStream o'qib-oldi buferidan katta)
        var e = new ZEntry("a.txt", [.. Def(data), .. new byte[20_000]], Method: 8, ClaimUncompressed: data.Length);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([e])), "a.txt: malformed");
    }

    // ---------- data descriptor ----------
    private static ZEntry DescEntry(byte[] data, bool sig = true, bool wide = false, uint? crc = null, long? comp = null, long? uncomp = null)
    {
        var d = Def(data);
        var c = Crc32.Compute(data);
        return new ZEntry("a.txt", d, Flags: 8, Method: 8, ClaimUncompressed: data.Length, LocalCrc: 0, LocalCompressed: 0, LocalUncompressed: 0,
            Descriptor: ZipCraft.Descriptor(crc ?? c, comp ?? d.Length, uncomp ?? data.Length, sig, wide));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Data_descriptor_forms_are_accepted_when_they_match(bool sig, bool wide)
    {
        var data = Encoding.UTF8.GetBytes(new string('d', 4000));
        Assert.True(Inspect(ZipCraft.Build([DescEntry(data, sig, wide), new("b.txt", "x"u8.ToArray())])).Allowed);
        Assert.True(Inspect(ZipCraft.Build([DescEntry(data, sig, wide)])).Allowed); // oxirgi yozuv (katalog oldidan)
    }

    [Fact]
    public void Data_descriptor_must_match_the_directory()
    {
        var data = Encoding.UTF8.GetBytes(new string('d', 4000));
        var ok = DescEntry(data);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([DescEntry(data, crc: 1)])), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([DescEntry(data, comp: ok.Data.Length - 1)])), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([DescEntry(data, uncomp: 10)])), "malformed");
        // lokal qiymatlar: 0 yoki katalogdagi bilan teng
        Assert.True(Inspect(ZipCraft.Build([ok with { LocalCrc = Crc32.Compute(data), LocalCompressed = ok.Data.Length, LocalUncompressed = data.Length }])).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { LocalCrc = 7 }])), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { LocalUncompressed = 3 }])), "malformed");
        // 3-bit ikkala yo'nalishda mos bo'lishi shart
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { LocalFlags = 0 }])), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { Flags = 0, LocalFlags = 8 }])), "malformed");
        // descriptor yo'q (bo'shliq 0) yoki noto'g'ri uzunlik
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { Descriptor = null }])), "malformed");
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([ok with { Descriptor = [.. ok.Descriptor!, 0] }])), "malformed");
        // "stored" + descriptor — rad
        var stored = new ZEntry("s.txt", data, Flags: 8, LocalCrc: 0, LocalCompressed: 0, LocalUncompressed: 0,
            Descriptor: ZipCraft.Descriptor(Crc32.Compute(data), data.Length, data.Length));
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([stored])), "malformed");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(5000)]
    public void Any_slack_after_the_deflate_stream_is_malformed(int slack)
    {
        var data = Encoding.UTF8.GetBytes(new string('z', 3000) + "oxiri");
        var e = new ZEntry("a.txt", [.. Def(data), .. new byte[slack]], Method: 8, ClaimUncompressed: data.Length);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([e])), "a.txt: malformed");
        Assert.True(Inspect(ZipCraft.Build([e with { Data = Def(data) }])).Allowed);
        // bo'sh yozuv: [03 00] — bo'sh deflate oqimi
        Assert.True(Inspect(ZipCraft.Build([new("b.txt", [0x03, 0x00], Method: 8, ClaimUncompressed: 0)])).Allowed);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("b.txt", [0x03, 0x00, .. new byte[Math.Min(slack, 14)]], Method: 8, ClaimUncompressed: 0)])), "b.txt: malformed");
    }

    [Fact]
    public void Corrupt_deflate_data_is_malformed() =>
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(ZipCraft.Build([new("a.txt", [0x00, 0x00, 0x00, 0x00, 0x00, 0x13], Method: 8, ClaimUncompressed: 40)])), "a.txt: malformed");

    private static byte[] Def(byte[] data)
    {
        var ms = new MemoryStream();
        using (var d = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) d.Write(data);
        return ms.ToArray();
    }

    private static byte[] Hdr(string name, byte[] data)
    {
        var n = Encoding.UTF8.GetBytes(name);
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x04034b50u); w.Write((ushort)20); w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write(0u);
        w.Write((uint)data.Length); w.Write((uint)data.Length); w.Write((ushort)n.Length); w.Write((ushort)0); w.Write(n); w.Write(data);
        return ms.ToArray();
    }
}

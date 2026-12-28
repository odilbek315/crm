using System.IO.Compression;
using System.Text;
using Crm.Infrastructure.Uploads;

namespace Crm.UnitTests;

public class FileInspectorTests
{
    private static UploadVerdict Inspect(byte[] b, UploadSafetyOptions? o = null) =>
        (o is null ? FileInspector.Default : new FileInspector(o)).Inspect(new MemoryStream(b));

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
        var zip = ZipCraft.Real(nonSeekable, ("hisobot.pdf", "%PDF-1.4"u8.ToArray()), ("rasmlar/", []), ("rasmlar/a.png", new byte[1000]), ("ichki.zip", new byte[100]));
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
        var zip = ZipCraft.Build([new("hisobot.txt", "a"u8.ToArray(), CdExtra: ZipCraft.UnicodePathExtra("hisobot.exe"))]);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(zip), "hisobot.exe");
        var local = ZipCraft.Build([new("hisobot.txt", "a"u8.ToArray(), LocalExtra: ZipCraft.UnicodePathExtra("hisobot.scr"))]);
        Rejected(UploadRejection.ArchiveBlockedContent, Inspect(local), "hisobot.scr");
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
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build([new("big.txt", new byte[1000], Method: 8, ClaimUncompressed: 2L * 1024 * 1024 * 1024)])));
        // nisbat katta, lekin hajm kichik (10 MB dan kam) — oddiy siqilgan matn
        Assert.True(Inspect(ZipCraft.Build([new("ok.txt", new byte[1000], Method: 8, ClaimUncompressed: 5 * 1024 * 1024)])).Allowed);
    }

    [Fact]
    public void Total_uncompressed_over_limit_is_a_bomb()
    {
        var part = new byte[1_100_000]; // 200 MB / 1.1 MB ≈ 190 < 200 — alohida yozuvlar o'tadi, jami 1.2 GB
        var entries = Enumerable.Range(0, 6).Select(i => new ZEntry($"f{i}.bin", part, Method: 8, ClaimUncompressed: 200L * 1024 * 1024)).ToList();
        Assert.True(Inspect(ZipCraft.Build(entries.Take(5).ToList())).Allowed);
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build(entries)), "total");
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
        Rejected(UploadRejection.ArchiveBomb, Inspect(ZipCraft.Build([new("big", new byte[100], Method: 8, ClaimUncompressed: 5L << 30)], zip64: true)));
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

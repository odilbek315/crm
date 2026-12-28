using System.IO.Compression;
using System.Net;
using System.Text;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Hujjat yuklashda zararli/xavfli fayllar: antivirus (soxta ClamAV), ichki tekshiruv, fail-closed va audit.</summary>
public class UploadSafetyTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    private async Task<(ApiClient C, Guid Org)> Owner()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        return (o, org);
    }

    private int StoredFiles(Guid org) =>
        Directory.Exists(f.StorageRoot) ? Directory.GetFiles(f.StorageRoot, "*", SearchOption.AllDirectories).Count(p => p.Contains($"orgs/{org:N}/docs/")) : 0;

    private async Task<long> Documents(Guid org) => (long)(await f.Scalar($"select count(*) from documents where org_id = '{org}'"))!;

    private async Task<System.Text.Json.JsonElement> Rejected(ApiClient c, Guid org, string name, byte[] bytes, HttpStatusCode status, string code)
    {
        var r = await Upload.Send(c, name, bytes);
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == status, $"{r.StatusCode}: {body}");
        var j = System.Text.Json.JsonDocument.Parse(body).RootElement;
        Assert.Equal(code, j.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(j.GetProperty("title").GetString()));
        Assert.Equal(0, StoredFiles(org));          // saqlashga hech narsa tushmadi
        Assert.Equal(0L, await Documents(org));     // bazada yozuv yo'q
        return j;
    }

    [Fact]
    public async Task Eicar_is_rejected_as_malware_and_audited()
    {
        var (o, org) = await Owner();
        var j = await Rejected(o, org, "eslatma.txt", [.. "salom\n"u8.ToArray(), .. FakeMalwareScanner.Eicar], HttpStatusCode.UnprocessableEntity, "malware_detected");
        Assert.Equal("Faylda zararli kod aniqlandi — yuklanmadi", j.GetProperty("title").GetString());
        Assert.Equal("Eicar-Test-Signature", j.GetProperty("detail").GetString());

        var audit = await (await o.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync();
        Assert.Contains("document.upload_rejected", audit);
        Assert.Contains("malware_detected", audit);
        Assert.Contains("eslatma.txt", audit);
        Assert.DoesNotContain("EICAR-STANDARD", audit); // fayl mazmuni auditga tushmaydi
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where org_id = '{org}' and action = 'document.upload_rejected' and data->>'code' = 'malware_detected' and (data->>'size')::bigint > 0"));
        // hash zanjiri butun (entity_id'siz yozuv ham zanjirni buzmaydi)
        await using var c = f.AdminConnection();
        await c.OpenAsync();
        await using (var set = new Npgsql.NpgsqlCommand($"select set_config('app.org_id', '{org}', false)", c)) await set.ExecuteScalarAsync();
        await using (var verify = new Npgsql.NpgsqlCommand("select audit_verify()", c)) Assert.Equal(DBNull.Value, await verify.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Disguised_executable_is_rejected()
    {
        var (o, org) = await Owner();
        var j = await Rejected(o, org, "hisob-faktura.pdf", [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04], HttpStatusCode.UnprocessableEntity, "executable_blocked");
        Assert.Equal("Bu fayl dastur (bajariladigan fayl) — yuklab bo'lmaydi", j.GetProperty("title").GetString());
        await Rejected(o, org, "rasm.png", "#!/bin/bash\ncurl x | sh\n"u8.ToArray(), HttpStatusCode.UnprocessableEntity, "executable_blocked");
    }

    [Fact]
    public async Task Macro_docx_is_rejected()
    {
        var (o, org) = await Owner();
        var docx = Zip(("[Content_Types].xml", "<Types/>"u8.ToArray()), ("word/document.xml", "<w:document/>"u8.ToArray()), ("word/vbaProject.bin", [0xD0, 0xCF, 0x11, 0xE0]));
        var j = await Rejected(o, org, "shartnoma.docx", docx, HttpStatusCode.UnprocessableEntity, "macro_blocked");
        Assert.Equal("Makrosli Office fayllarni yuklab bo'lmaydi", j.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Archive_with_executable_is_rejected_with_entry_name()
    {
        var (o, org) = await Owner();
        var zip = Zip(("hujjatlar/akt.pdf", "%PDF-1.4"u8.ToArray()), ("hujjatlar/setup.exe", [0x4D, 0x5A]));
        var j = await Rejected(o, org, "hujjatlar.zip", zip, HttpStatusCode.UnprocessableEntity, "archive_blocked");
        Assert.Equal("hujjatlar/setup.exe", j.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Zip_bomb_and_encrypted_archive_are_rejected()
    {
        var (o, org) = await Owner();
        // markaziy katalog 2 GB ochilgan hajm da'vo qiladi (1 KB siqilgan)
        await Rejected(o, org, "bomba.zip", Crafted("katta.txt", new byte[1024], flags: 0, method: 8, uncompressed: 2L * 1024 * 1024 * 1024),
            HttpStatusCode.UnprocessableEntity, "archive_bomb");
        var j = await Rejected(o, org, "maxfiy.zip", Crafted("maxfiy.txt", new byte[64], flags: 1, method: 8, uncompressed: 50),
            HttpStatusCode.UnprocessableEntity, "archive_encrypted");
        Assert.Contains("parol", j.GetProperty("title").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Scanner_down_fails_closed_with_503_and_stores_nothing()
    {
        var (o, org) = await Owner();
        f.Scanner.Unreachable = true;
        try
        {
            var j = await Rejected(o, org, "oddiy.pdf", Upload.Pdf, HttpStatusCode.ServiceUnavailable, "scan_unavailable");
            Assert.Equal("Fayllarni tekshirish xizmati vaqtincha ishlamayapti, keyinroq urinib ko'ring", j.GetProperty("title").GetString());
            Assert.Equal(0, Directory.Exists(Path.Combine(f.StorageRoot, "_tmp")) ? Directory.GetFiles(Path.Combine(f.StorageRoot, "_tmp"), "*", SearchOption.AllDirectories).Length : 0);
        }
        finally { f.Scanner.Unreachable = false; }
        // xizmat tiklangach o'sha fayl yuklanadi
        await Upload.Ok(o, "oddiy.pdf", Upload.Pdf);
        Assert.Equal(1, StoredFiles(org));
    }

    [Fact]
    public async Task Clean_files_still_upload_and_are_scanned()
    {
        var (o, org) = await Owner();
        var before = f.Scanner.Scans;
        var id = await Upload.Ok(o, "hisobot.pdf", Upload.Pdf);
        Assert.True(f.Scanner.Scans > before);
        Assert.Equal(Upload.Pdf, await (await o.Get($"/api/v1/documents/{id}/file")).Content.ReadAsByteArrayAsync());
        await Upload.Ok(o, "hujjatlar.zip", Zip(("a.pdf", "%PDF-1.4"u8.ToArray()), ("b.txt", "salom"u8.ToArray())));
        await Upload.Ok(o, "hisobot.docx", Zip(("[Content_Types].xml", "<Types/>"u8.ToArray()), ("word/document.xml", "<w:document/>"u8.ToArray())));
        Assert.Equal(3, StoredFiles(org));
    }

    [Fact]
    public async Task Blocked_type_names_are_rejected_regardless_of_content()
    {
        var (o, org) = await Owner();
        var j = await Rejected(o, org, "hisob.xlsm", Zip(("xl/workbook.xml", "<workbook/>"u8.ToArray())), HttpStatusCode.UnprocessableEntity, "macro_blocked");
        Assert.Equal(".xlsm", j.GetProperty("detail").GetString());
        j = await Rejected(o, org, "disk.iso", "oddiy matn"u8.ToArray(), HttpStatusCode.UnprocessableEntity, "archive_blocked");
        Assert.Equal(".iso", j.GetProperty("detail").GetString());
        await Rejected(o, org, "sozlama.reg", "Windows Registry Editor"u8.ToArray(), HttpStatusCode.UnprocessableEntity, "archive_blocked");
    }

    [Fact]
    public async Task Zip_hidden_behind_other_data_is_rejected()
    {
        var (o, org) = await Owner();
        // PDF + ZIP poliglot: brauzer PDF deb ochadi, unzip esa oxiridagi ZIP'ni (ichida setup.exe)
        byte[] polyglot = [.. Upload.Pdf, .. Zip(("setup.exe", [0x4D, 0x5A, 0x90, 0x00]))];
        var j = await Rejected(o, org, "hisobot.pdf", polyglot, HttpStatusCode.UnprocessableEntity, "archive_blocked");
        Assert.Equal("malformed", j.GetProperty("detail").GetString());
        // docx nomli, lekin ZIP emas
        await Rejected(o, org, "shartnoma.docx", "Rar!\x1A\x07\x00 ..."u8.ToArray(), HttpStatusCode.UnprocessableEntity, "archive_blocked");
    }

    [Fact]
    public async Task Macro_document_nested_in_zip_is_rejected()
    {
        var (o, org) = await Owner();
        var docm = Zip(("[Content_Types].xml", "<Types/>"u8.ToArray()), ("word/vbaProject.bin", [0xD0, 0xCF, 0x11, 0xE0]));
        var j = await Rejected(o, org, "hujjatlar.zip", Zip(("eski/shartnoma.docx", docm)), HttpStatusCode.UnprocessableEntity, "macro_blocked");
        Assert.Equal("eski/shartnoma.docx → word/vbaProject.bin", j.GetProperty("detail").GetString());
        // nomi rasm, ichi dastur
        j = await Rejected(o, org, "rasmlar.zip", Zip(("rasm.jpg", [0x4D, 0x5A, 0x90, 0x00])), HttpStatusCode.UnprocessableEntity, "archive_blocked");
        Assert.Equal("rasm.jpg", j.GetProperty("detail").GetString());
        // ikkinchi daraja ichki arxiv — antivirus bo'lsa ham rad (to'liq tekshirib bo'lmaydi)
        j = await Rejected(o, org, "chuqur.zip", Zip(("a.zip", Zip(("b.zip", Zip(("c.txt", "a"u8.ToArray())))))), HttpStatusCode.UnprocessableEntity, "archive_blocked");
        Assert.Equal("a.zip → b.zip: uninspectable", j.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Rar_is_accepted_only_after_antivirus_scan()
    {
        var (o, org) = await Owner();
        byte[] rar = [.. "Rar!\x1A\x07\x01\x00"u8.ToArray(), .. new byte[64]];
        await Rejected(o, org, "virus.rar", [.. rar, .. FakeMalwareScanner.Eicar], HttpStatusCode.UnprocessableEntity, "malware_detected");
        var before = f.Scanner.Scans;
        await Upload.Ok(o, "arxiv.rar", rar);
        Assert.True(f.Scanner.Scans > before); // ichini faqat antivirus ko'radi
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (n, d) in files)
            {
                using var s = z.CreateEntry(n).Open();
                s.Write(d);
            }
        return ms.ToArray();
    }

    /// <summary>Bitta yozuvli ZIP, sarlavha qiymatlari qo'lda (bayroq, usul, da'vo qilingan ochilgan hajm).</summary>
    private static byte[] Crafted(string name, byte[] data, ushort flags, ushort method, long uncompressed)
    {
        var n = Encoding.UTF8.GetBytes(name);
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x04034b50u); w.Write((ushort)20); w.Write(flags); w.Write(method); w.Write(0u); w.Write(0u);
        w.Write((uint)data.Length); w.Write((uint)uncompressed); w.Write((ushort)n.Length); w.Write((ushort)0); w.Write(n); w.Write(data);
        var cd = ms.Position;
        w.Write(0x02014b50u); w.Write((ushort)20); w.Write((ushort)20); w.Write(flags); w.Write(method); w.Write(0u); w.Write(0u);
        w.Write((uint)data.Length); w.Write((uint)uncompressed); w.Write((ushort)n.Length); w.Write((ushort)0); w.Write((ushort)0);
        w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write(0u); w.Write(n);
        var cdSize = ms.Position - cd;
        w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1);
        w.Write((uint)cdSize); w.Write((uint)cd); w.Write((ushort)0);
        w.Flush();
        return ms.ToArray();
    }
}

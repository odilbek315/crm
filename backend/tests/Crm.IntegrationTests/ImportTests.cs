using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Import: CSV/XLSX o'qish, ustunlarni avtomatik moslash, sinov rejimi, dublikatlar (skip/update/create), xatolar, ko'lam, tarif.</summary>
public class ImportTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }

    static Task<HttpResponseMessage> Upload(ApiClient c, string entity, byte[] file, string name, bool dryRun, string duplicates = "skip", string? mapping = null, string? defaultSource = null)
    {
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(file), "file", name },
            { new StringContent(dryRun ? "true" : "false"), "dryRun" },
            { new StringContent(duplicates), "duplicates" },
        };
        if (mapping is not null) form.Add(new StringContent(mapping), "mapping");
        if (defaultSource is not null) form.Add(new StringContent(defaultSource), "defaultSource");
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/import/{entity}") { Content = form };
        req.Headers.Add("Origin", ApiClient.Origin);
        req.Headers.Add("X-CSRF-Token", c.Csrf);
        return c.Http.SendAsync(req);
    }

    /// <summary>Eng kichik haqiqiy XLSX: umumiy satrlar + son katakchasi (telefon).</summary>
    static byte[] Xlsx(string[][] rows)
    {
        var strings = rows.SelectMany(r => r).Where(x => !x.All(char.IsAsciiDigit) || x.Length == 0).Distinct().ToList();
        var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        for (var i = 0; i < rows.Length; i++)
        {
            sheet.Append($"<row r=\"{i + 1}\">");
            for (var j = 0; j < rows[i].Length; j++)
            {
                var v = rows[i][j]; var cell = $"{(char)('A' + j)}{i + 1}";
                if (v.Length == 0) continue;
                sheet.Append(v.All(char.IsAsciiDigit) ? $"<c r=\"{cell}\"><v>{v}</v></c>" : $"<c r=\"{cell}\" t=\"s\"><v>{strings.IndexOf(v)}</v></c>");
            }
            sheet.Append("</row>");
        }
        sheet.Append("</sheetData></worksheet>");
        var sst = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                  string.Concat(strings.Select(s => $"<si><t>{System.Security.SecurityElement.Escape(s)}</t></si>")) + "</sst>";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string n, string body) { using var w = new StreamWriter(zip.CreateEntry(n).Open(), new UTF8Encoding(false)); w.Write(body); }
            Add("[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            Add("xl/sharedStrings.xml", sst);
            Add("xl/worksheets/sheet1.xml", sheet.ToString());
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task Leads_csv_dry_run_then_import_skip_and_update_duplicates()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var existing = (await J(await o.Post("/api/v1/leads", new { name = "Bor lid", phone = "+998 90 111 22 33" }))).GetProperty("id").GetGuid();
        var csv = "Ism;Telefon;Email;Kompaniya;Manba\n" +
                  "Ali Valiyev;+998 91 000 00 01;ali@example.uz;Ali MChJ;instagram\n" +
                  "\"Vali; aka\";0910000002;;\"Vali \"\"Savdo\"\"\";\n" +
                  "Bor lid yangi;998901112233;;Yangi kompaniya;\n" +
                  "Xato;;notanemail;;\n" +
                  "Takror Ali;;ali@example.uz;;\n";
        var bytes = Encoding.UTF8.GetBytes(csv);

        var dry = await J(await Upload(o, "leads", bytes, "lidlar.csv", dryRun: true, defaultSource: "import_2026"));
        Assert.True(dry.GetProperty("dryRun").GetBoolean());
        Assert.Equal(5, dry.GetProperty("total").GetInt32());
        Assert.Equal(2, dry.GetProperty("created").GetInt32());
        Assert.Equal(2, dry.GetProperty("skipped").GetInt32()); // bazadagi telefon + fayl ichidagi email
        Assert.Equal(1, dry.GetProperty("failed").GetInt32());
        Assert.Equal(5, dry.GetProperty("errors")[0].GetProperty("row").GetInt32());
        var map = dry.GetProperty("mapping");
        Assert.Equal(0, map.GetProperty("name").GetInt32());
        Assert.Equal(1, map.GetProperty("phone").GetInt32());
        Assert.Equal(4, map.GetProperty("source").GetInt32());
        Assert.Equal(1, (await J(await o.Get("/api/v1/leads"))).GetProperty("items").GetArrayLength()); // sinovda hech narsa yozilmadi

        var res = await J(await Upload(o, "leads", bytes, "lidlar.csv", dryRun: false, defaultSource: "import_2026"));
        Assert.Equal(2, res.GetProperty("created").GetInt32());
        var leads = (await J(await o.Get("/api/v1/leads?limit=100"))).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, leads.Count);
        var vali = leads.Single(l => l.GetProperty("name").GetString() == "Vali; aka");
        Assert.Equal("Vali \"Savdo\"", vali.GetProperty("company").GetString());
        Assert.Equal("import_2026", vali.GetProperty("source").GetString());
        Assert.Equal("instagram", leads.Single(l => l.GetProperty("name").GetString() == "Ali Valiyev").GetProperty("source").GetString());

        // Qayta import — hammasi dublikat
        var again = await J(await Upload(o, "leads", bytes, "lidlar.csv", dryRun: false));
        Assert.Equal(0, again.GetProperty("created").GetInt32());
        Assert.Equal(4, again.GetProperty("skipped").GetInt32());

        // Yangilash rejimi: bo'sh bo'lmagan maydonlar yangilanadi
        var upd = await J(await Upload(o, "leads", bytes, "lidlar.csv", dryRun: false, duplicates: "update"));
        Assert.Equal(4, upd.GetProperty("updated").GetInt32()); // "Takror Ali" ham bazadagi Ali'ni yangilaydi
        var bor = await J(await o.Get($"/api/v1/leads/{existing}"));
        Assert.Equal("Bor lid yangi", bor.GetProperty("name").GetString());
        Assert.Equal("Yangi kompaniya", bor.GetProperty("company").GetString());
        Assert.Equal("998901112233", bor.GetProperty("phone").GetString()); // fayldagi to'ldirilgan qiymat yoziladi

        // Noto'g'ri fayl va moslash
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(o, "leads", Encoding.UTF8.GetBytes("faqat sarlavha\n"), "x.csv", true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(o, "leads", bytes, "x.csv", true, mapping: "{\"name\":99}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(o, "leads", [1, 2, 3], "x.xls", true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(o, "deals", bytes, "x.csv", true)).StatusCode);
    }

    [Fact]
    public async Task Customers_xlsx_and_windows_1251_csv()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var xlsx = Xlsx([
            ["Mijoz", "E-mail", "Telefon", "Status", "Summa"],
            ["Olmaliq Savdo", "olmaliq@example.uz", "998901234567", "active", "1500000"],
            ["Emailsiz", "", "998900000000", "", ""],
            ["Ikkinchi", "OLMALIQ@example.uz", "", "", ""],
        ]);
        var res = await J(await Upload(o, "customers", xlsx, "mijozlar.xlsx", dryRun: false));
        Assert.Equal(1, res.GetProperty("created").GetInt32());
        Assert.Equal(1, res.GetProperty("skipped").GetInt32()); // fayl ichida takror email
        Assert.Equal("Email bo'sh", res.GetProperty("errors")[0].GetProperty("message").GetString());
        var c = (await J(await o.Get("/api/v1/customers"))).GetProperty("items")[0];
        Assert.Equal("998901234567", c.GetProperty("phone").GetString());
        Assert.Equal("Active", c.GetProperty("status").GetString());
        Assert.Equal(1500000m, c.GetProperty("value").GetDecimal());

        // "create" rejimida ham mijoz emaili takrorlanmaydi
        Assert.Equal(0, (await J(await Upload(o, "customers", xlsx, "mijozlar.xlsx", dryRun: false, duplicates: "create"))).GetProperty("created").GetInt32());

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ru = Encoding.GetEncoding(1251).GetBytes("Имя,Почта,Телефон\r\nООО Ромашка,romashka@example.ru,+7 900 000 00 00\r\n");
        var r2 = await J(await Upload(o, "customers", ru, "clients.csv", dryRun: false));
        Assert.Equal(1, r2.GetProperty("created").GetInt32());
        Assert.Contains((await J(await o.Get("/api/v1/customers?limit=100"))).GetProperty("items").EnumerateArray(), x => x.GetProperty("name").GetString() == "ООО Ромашка");
    }

    [Fact]
    public async Task Scope_and_plan_are_enforced()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        await J(await o.Post("/api/v1/leads", new { name = "Egasi boshqa", email = "shared@example.uz" }));
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales })).StatusCode);
        var s = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await s.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Sotuvchi", password = IdentityTests.Pw })).StatusCode);

        var csv = Encoding.UTF8.GetBytes("name,email\nYangi nom,shared@example.uz\nO'zimniki,mine@example.uz\n");
        var r = await J(await Upload(s, "leads", csv, "a.csv", dryRun: false, duplicates: "update"));
        Assert.Equal(1, r.GetProperty("created").GetInt32());
        Assert.Equal(0, r.GetProperty("updated").GetInt32());
        Assert.Contains("boshqa xodimga", r.GetProperty("errors")[0].GetProperty("message").GetString());

        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await Upload(o, "leads", csv, "a.csv", true)).StatusCode);
    }
}

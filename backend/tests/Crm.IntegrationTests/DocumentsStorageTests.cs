using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Kichik chegaralar bilan: bitta fayl 1 MB, korxona kvotasi 2 MB.</summary>
public sealed class SmallStorageFactory : DbApiFactory
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder b)
    {
        base.ConfigureWebHost(b);
        b.UseSetting("Storage:MaxUploadMb", "1");
        b.UseSetting("Storage:DefaultQuotaMb", "2");
    }
}

public static class Upload
{
    public static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n");
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    public static Task<HttpResponseMessage> Send(ApiClient c, string fileName, byte[] bytes, string contentType = "application/octet-stream",
        Dictionary<string, string>? fields = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (k, v) in fields ?? []) form.Add(new StringContent(v), k);
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", fileName);
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents/upload") { Content = form };
        req.Headers.Add("Origin", ApiClient.Origin);
        if (c.Csrf is not null) req.Headers.Add("X-CSRF-Token", c.Csrf);
        return c.Http.SendAsync(req);
    }

    public static async Task<Guid> Ok(ApiClient c, string fileName, byte[] bytes, Dictionary<string, string>? fields = null)
    {
        var r = await Send(c, fileName, bytes, fields: fields);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await ApiClient.Json(r)).GetProperty("id").GetGuid();
    }
}

public class DocumentsStorageTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    [Fact]
    public async Task Upload_list_download_delete_roundtrip_with_audit()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var cust = (await ApiClient.Json(await o.Post("/api/v1/customers", new { name = "Fayl mijoz", email = "file@x.uz" }))).GetProperty("id").GetGuid();
        var id = await Upload.Ok(o, "../../Shartnoma №1.pdf", Upload.Pdf, new() { ["customerId"] = cust.ToString() });

        var doc = await ApiClient.Json(await o.Get($"/api/v1/documents/{id}"));
        Assert.Equal("Shartnoma №1.pdf", doc.GetProperty("fileName").GetString()); // yo'l qismlari olib tashlandi
        Assert.Equal("application/pdf", doc.GetProperty("contentType").GetString());
        Assert.Equal(Upload.Pdf.Length, doc.GetProperty("size").GetInt32());
        Assert.True(doc.GetProperty("hasFile").GetBoolean());
        Assert.Equal("PDF", doc.GetProperty("type").GetString());
        Assert.Equal(cust, doc.GetProperty("customerId").GetGuid());
        Assert.False(doc.TryGetProperty("storageKey", out _));
        var list = await (await o.Get($"/api/v1/documents?customerId={cust}")).Content.ReadAsStringAsync();
        Assert.Contains(id.ToString(), list);
        Assert.DoesNotContain("orgs/", list); // saqlash kaliti hech qachon chiqmaydi

        var dl = await o.Get($"/api/v1/documents/{id}/file");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
        Assert.Equal(Upload.Pdf, await dl.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", dl.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", dl.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("nosniff", dl.Headers.GetValues("X-Content-Type-Options").Single());

        var storage = await ApiClient.Json(await o.Get("/api/v1/documents/storage"));
        Assert.Equal(Upload.Pdf.Length, storage.GetProperty("usedBytes").GetInt64());
        Assert.True(storage.GetProperty("limitBytes").GetInt64() > 0);

        // Hajmni qo'lda o'zgartirib bo'lmaydi
        await o.Patch($"/api/v1/documents/{id}", new { size = 0, title = "Yangi nom" });
        Assert.Equal(Upload.Pdf.Length, (await ApiClient.Json(await o.Get($"/api/v1/documents/{id}"))).GetProperty("size").GetInt32());

        var key = (string)(await f.Scalar($"select storage_key from documents where id='{id}'"))!;
        var path = Path.Combine(f.StorageRoot, key);
        Assert.True(File.Exists(path));
        Assert.StartsWith($"orgs/{org:N}/docs/", key);

        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/documents/{id}")).StatusCode);
        Assert.False(File.Exists(path));
        Assert.Equal(HttpStatusCode.NotFound, (await o.Get($"/api/v1/documents/{id}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o.Delete($"/api/v1/documents/{id}")).StatusCode);
        Assert.Equal(0L, (await ApiClient.Json(await o.Get("/api/v1/documents/storage"))).GetProperty("usedBytes").GetInt64());

        var audit = await (await o.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync();
        Assert.Contains("document.uploaded", audit);
        Assert.Contains("document.deleted", audit);
    }

    [Fact]
    public async Task Other_org_cannot_read_download_or_delete()
    {
        var (a, _, _) = await IdentityTests.Onboard(f, org: "Doc-A");
        var (b, _, _) = await IdentityTests.Onboard(f, org: "Doc-B");
        var id = await Upload.Ok(a, "maxfiy.pdf", Upload.Pdf);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/documents/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/documents/{id}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Delete($"/api/v1/documents/{id}")).StatusCode);
        Assert.Equal(0L, (await ApiClient.Json(await b.Get("/api/v1/documents/storage"))).GetProperty("usedBytes").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await a.Get($"/api/v1/documents/{id}/file")).StatusCode);
        // boshqa korxona mijoziga bog'lab bo'lmaydi
        var foreign = (await ApiClient.Json(await a.Post("/api/v1/customers", new { name = "A mijoz", email = "a@doc.uz" }))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload.Send(b, "x.pdf", Upload.Pdf, fields: new() { ["customerId"] = foreign.ToString() })).StatusCode);
        // o'z korxonasida ham — faqat o'ziga ko'rinadigan mijoz/bitimga (Sotuvchi: "own" qamrov)
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await a.Post("/api/v1/orgs/current/invites", new { email, roleId = Crm.SharedKernel.SystemRoles.Sales })).StatusCode);
        var sales = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await sales.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Sotuvchi", password = IdentityTests.Pw })).StatusCode);
        var notMine = (await ApiClient.Json(await a.Post("/api/v1/deals", new { title = "Owner bitimi", customerId = foreign, value = 1 }))).GetProperty("id").GetGuid();
        var bad = await Upload.Send(sales, "y.pdf", Upload.Pdf, fields: new() { ["customerId"] = foreign.ToString() });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("bad_reference", await bad.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload.Send(sales, "z.pdf", Upload.Pdf, fields: new() { ["dealId"] = notMine.ToString() })).StatusCode);
        Assert.Contains("bad_reference", await (await sales.Post("/api/v1/tasks", new { title = "Begona bitim", dealId = notMine })).Content.ReadAsStringAsync());
        Assert.Contains("bad_reference", await (await sales.Post("/api/v1/documents", new { title = "Begona bitim", type = "PDF", dealId = notMine })).Content.ReadAsStringAsync());
        var own = (await ApiClient.Json(await sales.Post("/api/v1/customers", new { name = "Mening mijozim", email = "m@doc.uz" }))).GetProperty("id").GetGuid();
        await Upload.Ok(sales, "ok.pdf", Upload.Pdf, new() { ["customerId"] = own.ToString() });
        // anonim
        var anon = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get($"/api/v1/documents/{id}/file")).StatusCode);
    }

    [Fact]
    public async Task Dangerous_files_are_blocked_or_forced_to_download()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var exe = await Upload.Send(o, "setup.EXE", [0x4D, 0x5A, 0x90, 0]);
        Assert.Equal(HttpStatusCode.BadRequest, exe.StatusCode);
        Assert.Equal("blocked_type", (await ApiClient.Json(exe)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload.Send(o, "a.js", "alert(1)"u8.ToArray(), "text/javascript")).StatusCode);

        // HTML/SVG yuklanadi, lekin hech qachon brauzerda ochiladigan tur bilan berilmaydi
        foreach (var name in new[] { "page.html", "logo.svg" })
        {
            var id = await Upload.Ok(o, name, "<html><script>alert(1)</script></html>"u8.ToArray());
            var dl = await o.Get($"/api/v1/documents/{id}/file");
            Assert.Equal("application/octet-stream", dl.Content.Headers.ContentType!.MediaType);
            Assert.Equal("attachment", dl.Content.Headers.ContentDisposition!.DispositionType);
            Assert.Contains("sandbox", dl.Headers.GetValues("Content-Security-Policy").Single());
        }
        // Kengaytmasi .png, lekin ichi PNG emas — rasm sifatida berilmaydi
        var fake = await Upload.Ok(o, "rasm.png", "<svg onload=alert(1)>"u8.ToArray());
        Assert.Equal("application/octet-stream", (await o.Get($"/api/v1/documents/{fake}/file")).Content.Headers.ContentType!.MediaType);
        var real = await Upload.Ok(o, "rasm.png", Upload.Png);
        Assert.Equal("image/png", (await o.Get($"/api/v1/documents/{real}/file")).Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Viewer_can_download_but_not_upload_or_delete()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var id = await Upload.Ok(o, "a.pdf", Upload.Pdf);
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email, roleId = Crm.SharedKernel.SystemRoles.Viewer })).StatusCode);
        var v = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await v.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "V", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await v.Get($"/api/v1/documents/{id}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload.Send(v, "b.pdf", Upload.Pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Delete($"/api/v1/documents/{id}")).StatusCode);
    }
}

public class DocumentLimitsTests(SmallStorageFactory f) : IClassFixture<SmallStorageFactory>
{
    [Fact]
    public async Task File_size_and_org_quota_are_enforced()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var big = await Upload.Send(o, "big.pdf", new byte[1024 * 1024 + 10]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, big.StatusCode);
        Assert.Equal("file_too_large", (await ApiClient.Json(big)).GetProperty("code").GetString());
        // umumiy 1 MB JSON chegarasi oshsa ham (endpoint o'z chegarasini beradi) — 900 KB fayl o'tadi
        await Upload.Ok(o, "a.bin", new byte[900 * 1024]);
        await Upload.Ok(o, "b.bin", new byte[900 * 1024]);
        var over = await Upload.Send(o, "c.bin", new byte[900 * 1024]);
        Assert.Equal(HttpStatusCode.PaymentRequired, over.StatusCode);
        Assert.Equal("storage_quota", (await ApiClient.Json(over)).GetProperty("code").GetString());
        var s = await ApiClient.Json(await o.Get("/api/v1/documents/storage"));
        Assert.Equal(2L * 1024 * 1024, s.GetProperty("limitBytes").GetInt64());
        Assert.Equal(1L * 1024 * 1024, s.GetProperty("maxUploadBytes").GetInt64());
        // rad etilgan yuklashlar diskda qoldiq qoldirmaydi
        Assert.Equal(2, Directory.GetFiles(f.StorageRoot, "*", SearchOption.AllDirectories).Count(p => p.Contains("/docs/")));
        // tarifdagi storage_mb limiti konfiguratsiyadagidan ustun
        await f.Scalar("update plans set limits = limits || '{\"storage_mb\": 5}' returning 1");
        f.Services.GetService(typeof(Crm.SharedKernel.IPlanService)).As<Crm.SharedKernel.IPlanService>().InvalidateAll();
        await Upload.Ok(o, "c.bin", new byte[900 * 1024]);
        Assert.Equal(5L * 1024 * 1024, (await ApiClient.Json(await o.Get("/api/v1/documents/storage"))).GetProperty("limitBytes").GetInt64());
        await f.Scalar("update plans set limits = limits - 'storage_mb' returning 1");
    }
}

internal static class CastExt
{
    public static T As<T>(this object? o) => (T)o!;
}

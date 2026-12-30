using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Chat fayllari: faqat a'zolar, diskda shifrlangan, xavfsizlik tekshiruvi, rasm qayta kodlanadi, o'chirilganda fayl ham o'chadi.</summary>
public class ChatAttachmentTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    async Task<(ApiClient C, Guid Id)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Fayl", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    async Task<(ApiClient Owner, ApiClient A, ApiClient B, Guid Conv)> Pair()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (a, _) = await AddMember(owner, SystemRoles.Sales);
        var (b, bId) = await AddMember(owner, SystemRoles.Sales);
        var r = await a.Post("/api/v1/chat/conversations", new { kind = "direct", userId = bId });
        return (owner, a, b, (await J(r)).GetProperty("id").GetGuid());
    }

    internal static Task<HttpResponseMessage> UploadTo(ApiClient c, Guid conv, string fileName, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/octet-stream");
        form.Add(file, "file", fileName);
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/chat/conversations/{conv}/attachments") { Content = form };
        req.Headers.Add("Origin", ApiClient.Origin);
        if (c.Csrf is not null) req.Headers.Add("X-CSRF-Token", c.Csrf);
        return c.Http.SendAsync(req);
    }

    static async Task<JsonElement> Uploaded(ApiClient c, Guid conv, string fileName, byte[] bytes)
    {
        var r = await UploadTo(c, conv, fileName, bytes);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return await J(r);
    }

    static async Task<JsonElement> SendWith(ApiClient c, Guid conv, string body, params Guid[] ids)
    {
        var r = await c.Post($"/api/v1/chat/conversations/{conv}/messages", new { body, attachmentIds = ids });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return await J(r);
    }

    string[] StoredFiles() => Directory.Exists(f.StorageRoot)
        ? Directory.GetFiles(f.StorageRoot, "*", SearchOption.AllDirectories).Where(p => p.Contains($"{Path.DirectorySeparatorChar}chat{Path.DirectorySeparatorChar}")).ToArray()
        : [];

    [Fact]
    public async Task Image_and_file_reach_members_only_encrypted_and_sanitized()
    {
        var (owner, a, b, conv) = await Pair();
        var png = TestImages.Png(64, 48);
        var img = await Uploaded(a, conv, "../../etc/rasm.png", png);
        Assert.Equal("image", img.GetProperty("kind").GetString());
        Assert.Equal("image/webp", img.GetProperty("contentType").GetString());
        Assert.Equal("rasm.webp", img.GetProperty("name").GetString()); // yo'l qismi olib tashlandi, kengaytma — haqiqiy tur
        Assert.Equal(64, img.GetProperty("width").GetInt32());
        Assert.True(img.GetProperty("hasThumb").GetBoolean());
        var imgId = img.GetProperty("id").GetGuid();

        var marker = "maxfiy-mazmun-" + Guid.NewGuid().ToString("N");
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n% " + marker + "\n%%EOF\n");
        var doc = await Uploaded(a, conv, "shartnoma-" + marker + ".pdf", pdf);
        Assert.Equal("file", doc.GetProperty("kind").GetString());
        var docId = doc.GetProperty("id").GetGuid();

        // Yuborilmagan fayl faqat yuklovchiga ko'rinadi
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/attachments/{docId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Get($"/api/v1/chat/attachments/{docId}")).StatusCode);

        var msg = await SendWith(a, conv, "", imgId, docId); // izohsiz ham bo'ladi
        var atts = msg.GetProperty("attachments");
        Assert.Equal(new[] { imgId, docId }, atts.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToArray());

        // Rasm: brauzerda ko'rsatiladi, lekin sandbox bilan; yuklab olish ham mumkin
        var full = await b.Get($"/api/v1/chat/attachments/{imgId}");
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal("image/webp", full.Content.Headers.ContentType!.MediaType);
        Assert.Contains("sandbox", full.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", full.Headers.GetValues("X-Content-Type-Options").Single());
        var webp = await full.Content.ReadAsByteArrayAsync();
        Assert.Equal("RIFF", Encoding.ASCII.GetString(webp, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(webp, 8, 4));
        Assert.Equal(HttpStatusCode.OK, (await b.Get($"/api/v1/chat/attachments/{imgId}/thumb")).StatusCode);
        var dl = await b.Get($"/api/v1/chat/attachments/{imgId}?download=1");
        Assert.Equal("attachment", dl.Content.Headers.ContentDisposition!.DispositionType);

        // Fayl: har doim yuklab olinadi, turi octet-stream, baytlar aynan asl
        var file = await b.Get($"/api/v1/chat/attachments/{docId}");
        Assert.Equal("application/octet-stream", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal(pdf, await file.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/attachments/{docId}/thumb")).StatusCode);

        // Suhbatda yo'q Owner — ko'rmaydi
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Get($"/api/v1/chat/attachments/{imgId}")).StatusCode);
        // Boshqa korxona — ko'rmaydi
        var (stranger, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/chat/attachments/{docId}")).StatusCode);

        // Diskda shifrlangan; nom bazada shifrlangan
        var mk = Encoding.ASCII.GetBytes(marker);
        Assert.NotEmpty(StoredFiles());
        Assert.All(StoredFiles(), p => Assert.True(File.ReadAllBytes(p).AsSpan().IndexOf(mk) < 0, p));
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where position(convert_to('{marker}','UTF8') in name_enc) > 0"));
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where storage_key like '%{marker}%'"));

        // Tarixda va suhbat ro'yxatida ham ko'rinadi
        var hist = await J(await b.Get($"/api/v1/chat/conversations/{conv}/messages"));
        Assert.Equal(2, hist[0].GetProperty("attachments").GetArrayLength());
        var last = (await J(await b.Get("/api/v1/chat/conversations"))).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == conv).GetProperty("last");
        Assert.Equal(2, last.GetProperty("attachments").GetArrayLength());

        // Xabar o'chirilsa — fayllar saqlashdan ham, bazadan ham o'chadi
        var before = StoredFiles().Length;
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/messages/{msg.GetProperty("id").GetInt64()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/attachments/{imgId}")).StatusCode);
        Assert.Equal(before - 3, StoredFiles().Length); // rasm + kichik rasm + pdf
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where id in ('{imgId}','{docId}')"));
    }

    [Fact]
    public async Task Attachment_ids_cannot_be_reused_stolen_or_overflowed()
    {
        var (_, a, b, conv) = await Pair();
        var id = (await Uploaded(a, conv, "a.txt", "salom"u8.ToArray())).GetProperty("id").GetGuid();
        // Boshqa foydalanuvchi meniki bilan yubora olmaydi
        var stolen = await b.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "x", attachmentIds = new[] { id } });
        Assert.Equal("bad_attachment", (await J(stolen)).GetProperty("code").GetString());
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_messages where conversation_id = '{conv}'")); // yarim xabar qolmaydi
        await SendWith(a, conv, "birinchi", id);
        var again = await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "x", attachmentIds = new[] { id } });
        Assert.Equal("bad_attachment", (await J(again)).GetProperty("code").GetString());
        var dup = await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "x", attachmentIds = new[] { id, id } });
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
        var eleven = await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "x", attachmentIds = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray() });
        Assert.Equal(HttpStatusCode.BadRequest, eleven.StatusCode);
        // Faylsiz bo'sh xabar — yo'q
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = " " })).StatusCode);
        // Faylli xabarning izohini bo'shatish mumkin, faylsizni emas
        var withFile = await SendWith(a, conv, "izoh", (await Uploaded(a, conv, "b.txt", "x"u8.ToArray())).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await a.Patch($"/api/v1/chat/messages/{withFile.GetProperty("id").GetInt64()}", new { body = "" })).StatusCode);
    }

    [Fact]
    public async Task Non_member_cannot_upload_and_other_conversation_files_cannot_be_attached()
    {
        var (owner, a, b, conv) = await Pair();
        Assert.Equal(HttpStatusCode.NotFound, (await UploadTo(owner, conv, "x.txt", "x"u8.ToArray())).StatusCode);
        var other = (await J(await a.Post("/api/v1/chat/conversations", new { kind = "group", title = "G", memberIds = new[] { await UserId(b) } }))).GetProperty("id").GetGuid();
        var foreign = (await Uploaded(a, other, "y.txt", "y"u8.ToArray())).GetProperty("id").GetGuid();
        var r = await a.Post($"/api/v1/chat/conversations/{conv}/messages", new { body = "x", attachmentIds = new[] { foreign } });
        Assert.Equal("bad_attachment", (await J(r)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("virus.txt", "eicar", 422, "malware_detected")]
    [InlineData("hisobot.pdf", "mz", 422, "executable_blocked")]
    [InlineData("setup.exe", "text", 400, "blocked_type")]
    [InlineData("jadval.xlsm", "text", 422, "macro_blocked")]
    [InlineData("tool.sh.pdf", "shebang", 422, "executable_blocked")]
    public async Task Dangerous_files_are_rejected_audited_and_not_stored(string name, string content, int status, string code)
    {
        var (_, a, _, conv) = await Pair();
        byte[] bytes = content switch
        {
            "eicar" => FakeMalwareScanner.Eicar,
            "mz" => [(byte)'M', (byte)'Z', 0x90, 0, 3, 0, 0, 0, 4, 0, 0, 0, 0xFF, 0xFF, 0, 0],
            "shebang" => "#!/bin/sh\nrm -rf /\n"u8.ToArray(),
            _ => "oddiy matn"u8.ToArray(),
        };
        var before = StoredFiles().Length;
        var r = await UploadTo(a, conv, name, bytes);
        Assert.Equal(status, (int)r.StatusCode);
        Assert.Equal(code, (await J(r)).GetProperty("code").GetString());
        Assert.Equal(before, StoredFiles().Length);
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where conversation_id = '{conv}'"));
        if (status == 422)
            Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where action = 'chat.upload_rejected' and entity_id = '{conv}'"));
    }

    [Fact]
    public async Task Upload_fails_closed_when_the_antivirus_is_unreachable()
    {
        var (_, a, _, conv) = await Pair();
        f.Scanner.Unreachable = true;
        try
        {
            var r = await UploadTo(a, conv, "toza.txt", "toza"u8.ToArray());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            Assert.Equal("scan_unavailable", (await J(r)).GetProperty("code").GetString());
            Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where conversation_id = '{conv}'"));
        }
        finally { f.Scanner.Unreachable = false; }
    }

    [Fact]
    public async Task Svg_and_broken_images_are_served_only_as_downloads()
    {
        var (_, a, b, conv) = await Pair();
        var svg = await Uploaded(a, conv, "logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>"u8.ToArray());
        Assert.Equal("file", svg.GetProperty("kind").GetString());
        var fake = await Uploaded(a, conv, "buzuq.png", [.. TestImages.Png(10, 10).Take(40)]); // kesilgan PNG
        Assert.Equal("file", fake.GetProperty("kind").GetString());
        await SendWith(a, conv, "", svg.GetProperty("id").GetGuid(), fake.GetProperty("id").GetGuid());
        foreach (var id in new[] { svg.GetProperty("id").GetGuid(), fake.GetProperty("id").GetGuid() })
        {
            var r = await b.Get($"/api/v1/chat/attachments/{id}");
            Assert.Equal("application/octet-stream", r.Content.Headers.ContentType!.MediaType);
            Assert.Equal("attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        }
    }

    [Fact]
    public async Task Tampered_ciphertext_is_never_served()
    {
        var (_, a, b, conv) = await Pair();
        var id = (await Uploaded(a, conv, "t.txt", Encoding.UTF8.GetBytes(new string('a', 200_000)))).GetProperty("id").GetGuid();
        await SendWith(a, conv, "", id);
        var key = (string)(await f.Scalar($"select storage_key from chat_attachments where id = '{id}'"))!;
        var path = Path.Combine(f.StorageRoot, key);
        var bytes = File.ReadAllBytes(path);
        bytes[100_000] ^= 0x01;
        File.WriteAllBytes(path, bytes);
        var ok = false;
        try
        {
            var r = await b.Get($"/api/v1/chat/attachments/{id}");
            var body = await r.Content.ReadAsByteArrayAsync();
            ok = r.IsSuccessStatusCode && body.Length == 200_000;
        }
        catch (Exception) { /* ulanish uzildi — kutilgan */ }
        Assert.False(ok, "buzilgan fayl to'liq berilmasligi kerak");
    }

    [Fact]
    public async Task Pending_uploads_can_be_cancelled_and_are_swept_after_a_day()
    {
        var (_, a, b, conv) = await Pair();
        var id1 = (await Uploaded(a, conv, "1.txt", "1"u8.ToArray())).GetProperty("id").GetGuid();
        var id2 = (await Uploaded(a, conv, "2.txt", "2"u8.ToArray())).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await b.Delete($"/api/v1/chat/attachments/{id1}")).StatusCode); // birovniki
        var before = StoredFiles().Length;
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/attachments/{id1}")).StatusCode);
        Assert.Equal(before - 1, StoredFiles().Length);

        await f.Sql($"update chat_attachments set created_at = now() - interval '25 hours' where id = '{id2}'");
        var swept = await f.Services.GetRequiredService<Crm.Modules.Chat.ChatSweeper>().RunOnce();
        Assert.True(swept >= 1);
        Assert.Equal(before - 2, StoredFiles().Length);
        Assert.Equal(0L, await f.Scalar($"select count(*) from chat_attachments where id = '{id2}'"));
        // Yuborilgan fayl tozalanmaydi
        var sent = (await Uploaded(a, conv, "3.txt", "3"u8.ToArray())).GetProperty("id").GetGuid();
        await SendWith(a, conv, "", sent);
        await f.Sql($"update chat_attachments set created_at = now() - interval '25 hours' where id = '{sent}'");
        await f.Services.GetRequiredService<Crm.Modules.Chat.ChatSweeper>().RunOnce();
        Assert.Equal(HttpStatusCode.OK, (await b.Get($"/api/v1/chat/attachments/{sent}")).StatusCode);
    }

    [Fact]
    public async Task Removed_group_member_loses_file_access()
    {
        var (owner, a, b, _) = await Pair();
        var bId = await UserId(b);
        var g = (await J(await a.Post("/api/v1/chat/conversations", new { kind = "group", title = "Fayllar", memberIds = new[] { bId } }))).GetProperty("id").GetGuid();
        var id = (await Uploaded(a, g, "g.txt", "g"u8.ToArray())).GetProperty("id").GetGuid();
        await SendWith(a, g, "", id);
        Assert.Equal(HttpStatusCode.OK, (await b.Get($"/api/v1/chat/attachments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Delete($"/api/v1/chat/conversations/{g}/members/{bId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/chat/attachments/{id}")).StatusCode);
        _ = owner;
    }
}

/// <summary>Kvota chat fayllari va hujjatlar uchun umumiy (1 MB fayl, 2 MB korxona).</summary>
public class ChatQuotaTests(SmallStorageFactory f) : IClassFixture<SmallStorageFactory>
{
    internal static Task<HttpResponseMessage> UploadTo(ApiClient c, Guid conv, string fileName, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", fileName);
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/chat/conversations/{conv}/attachments") { Content = form };
        req.Headers.Add("Origin", ApiClient.Origin);
        if (c.Csrf is not null) req.Headers.Add("X-CSRF-Token", c.Csrf);
        return c.Http.SendAsync(req);
    }

    [Fact]
    public async Task Chat_files_and_documents_share_one_quota_even_in_parallel()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var email = IdentityTests.Email();
        await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales });
        var b = await ApiClient.Create(f);
        await b.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "B", password = IdentityTests.Pw });
        var bId = (await ApiClient.Json(await b.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();
        var conv = (await ApiClient.Json(await owner.Post("/api/v1/chat/conversations", new { kind = "direct", userId = bId }))).GetProperty("id").GetGuid();

        var big = new byte[1024 * 1024 - 4096]; Array.Fill(big, (byte)'a');
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await UploadTo(owner, conv, "katta.txt", new byte[1024 * 1024 + 1])).StatusCode);
        // Parallel 3 ta ~1 MB: kvota 2 MB — bittasi albatta rad etiladi
        var res = await Task.WhenAll(Enumerable.Range(0, 3).Select(i => UploadTo(owner, conv, $"f{i}.txt", big)));
        Assert.Equal(2, res.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.PaymentRequired));
        // Hujjat yuklash ham chat egallagan joyni hisobga oladi
        var doc = await Upload.Send(owner, "hujjat.pdf", [.. Upload.Pdf, .. new byte[10_000]]); // qolgan ~8 KB dan katta
        Assert.Equal(HttpStatusCode.PaymentRequired, doc.StatusCode);
        var usage = (string)(await f.Scalar($"select org_usage(org_id)->>'storage_mb' from chat_conversations where id = '{conv}'"))!;
        Assert.Equal("2", usage);
    }
}

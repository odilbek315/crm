using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crm.Modules.Business;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

public class DataRightsTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    async Task<(ApiClient C, string Email, Guid UserId)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "A'zo Ism", password = IdentityTests.Pw })).StatusCode);
        var me = await ApiClient.Json(await c.Get("/api/v1/auth/me"));
        return (c, email, me.GetProperty("user").GetProperty("id").GetGuid());
    }

    static async Task<string> OrgName(ApiClient c) =>
        (await ApiClient.Json(await c.Get("/api/v1/auth/me"))).GetProperty("organizations").EnumerateArray().First().GetProperty("name").GetString()!;

    // ---------- eksport ----------
    [Fact]
    public async Task Export_zip_contains_only_own_org_data_and_files()
    {
        var (a, _, orgA) = await IdentityTests.Onboard(f, org: "Eksport-A");
        var (b, _, _) = await IdentityTests.Onboard(f, org: "Eksport-B");
        await a.Post("/api/v1/customers", new { name = "A-mijoz-eksport", email = "a@exp.uz" });
        await b.Post("/api/v1/customers", new { name = "B-mijoz-maxfiy", email = "b@exp.uz" });
        var docId = await Upload.Ok(a, "hisobot.pdf", Upload.Pdf);
        await Upload.Ok(b, "b-maxfiy.pdf", Upload.Pdf);

        var (sales, _, _) = await AddMember(a, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Post("/api/v1/data-exports")).StatusCode);

        var req = await a.Post("/api/v1/data-exports");
        Assert.Equal(HttpStatusCode.Accepted, req.StatusCode);
        var exportId = (await ApiClient.Json(req)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await a.Post("/api/v1/data-exports")).StatusCode); // bittadan ortiq navbatda emas

        Assert.Equal(1, await f.Services.GetRequiredService<DataExportWorker>().RunOnce());
        var list = await ApiClient.Json(await a.Get("/api/v1/data-exports"));
        var item = list.GetProperty("items").EnumerateArray().Single();
        Assert.Equal("ready", item.GetProperty("status").GetString());
        Assert.Equal(0, (await ApiClient.Json(await b.Get("/api/v1/data-exports"))).GetProperty("items").GetArrayLength());

        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/data-exports/{exportId}/download")).StatusCode);
        var dl = await a.Get($"/api/v1/data-exports/{exportId}/download");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
        Assert.Equal("attachment", dl.Content.Headers.ContentDisposition!.DispositionType);
        using var zip = new ZipArchive(new MemoryStream(await dl.Content.ReadAsByteArrayAsync()));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("manifest.json", names);
        Assert.Contains("data/customers.json", names);
        Assert.Contains("data/members.json", names);
        Assert.Contains(names, n => n.StartsWith($"files/{docId:N}-hisobot.pdf"));
        Assert.DoesNotContain("data/sessions.json", names);
        var all = new System.Text.StringBuilder();
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".json")))
        {
            using var r = new StreamReader(e.Open());
            var text = await r.ReadToEndAsync();
            JsonDocument.Parse(text).Dispose(); // har biri to'g'ri JSON
            all.Append(text);
        }
        var dump = all.ToString();
        Assert.Contains("A-mijoz-eksport", dump);
        Assert.DoesNotContain("B-mijoz-maxfiy", dump);
        Assert.DoesNotContain("Eksport-B", dump);
        Assert.DoesNotContain("password_hash", dump);
        Assert.DoesNotContain("token_hash", dump);
        Assert.DoesNotContain("b-maxfiy.pdf", string.Join(",", names));
        Assert.Contains(orgA.ToString(), dump);

        var audit = await (await a.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync();
        Assert.Contains("data_export.requested", audit);
        Assert.Contains("data_export.completed", audit);
        Assert.Contains("data_export.downloaded", audit);

        // muddati tugagach fayl o'chadi
        var key = (string)(await f.Scalar($"select storage_key from data_exports where id='{exportId}'"))!;
        Assert.True(File.Exists(Path.Combine(f.StorageRoot, key)));
        await f.Sql($"update data_exports set expires_at = now() - interval '1 minute' where id='{exportId}'");
        await f.Services.GetRequiredService<DataExportWorker>().RunOnce();
        Assert.False(File.Exists(Path.Combine(f.StorageRoot, key)));
        Assert.Equal(HttpStatusCode.NotFound, (await a.Get($"/api/v1/data-exports/{exportId}/download")).StatusCode);
        Assert.Equal("expired", (await ApiClient.Json(await a.Get("/api/v1/data-exports"))).GetProperty("items")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Export_by_member_of_two_orgs_contains_only_the_exported_org()
    {
        var (u, uEmail, orgA) = await IdentityTests.Onboard(f, org: "Ikki-A");
        var (b, _, orgB) = await IdentityTests.Onboard(f, org: "Ikki-B");
        await u.Post("/api/v1/customers", new { name = "Faqat-A-mijoz", email = "only-a@two.uz" });
        await b.Post("/api/v1/customers", new { name = "Faqat-B-mijoz", email = "only-b@two.uz" });
        await Upload.Ok(b, "faqat-b.pdf", Upload.Pdf);
        Assert.Equal(HttpStatusCode.Accepted, (await b.Post("/api/v1/orgs/current/invites", new { email = uEmail, roleId = SystemRoles.Admin })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await u.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(uEmail) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await u.Post("/api/v1/auth/switch-org", new { orgId = orgA })).StatusCode);

        var id = (await ApiClient.Json(await u.Post("/api/v1/data-exports"))).GetProperty("id").GetGuid();
        Assert.Equal(1, await f.Services.GetRequiredService<DataExportWorker>().RunOnce());
        var dl = await u.Get($"/api/v1/data-exports/{id}/download");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
        using var zip = new ZipArchive(new MemoryStream(await dl.Content.ReadAsByteArrayAsync()));
        var dump = new System.Text.StringBuilder();
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".json")))
        {
            using var r = new StreamReader(e.Open());
            dump.Append(await r.ReadToEndAsync());
        }
        var text = dump.ToString();
        Assert.Contains("Faqat-A-mijoz", text);
        Assert.DoesNotContain("Faqat-B-mijoz", text);
        Assert.DoesNotContain(orgB.ToString(), text);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("faqat-b.pdf"));
        // B dan qilingan eksportda A ma'lumoti yo'q
        Assert.Equal(HttpStatusCode.OK, (await u.Post("/api/v1/auth/switch-org", new { orgId = orgB })).StatusCode);
        Assert.Equal(0, (await ApiClient.Json(await u.Get("/api/v1/data-exports"))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Purge_is_claimed_atomically_and_cancel_is_rejected_after_due()
    {
        var (o, _, org) = await IdentityTests.Onboard(f, org: "Poyga-test");
        await Upload.Ok(o, "poyga.pdf", Upload.Pdf);
        var dir = Path.Combine(f.StorageRoot, "orgs", org.ToString("N"));
        Assert.True(Directory.Exists(dir));
        var name = await OrgName(o);
        Assert.Equal(HttpStatusCode.OK, (await o.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = name })).StatusCode);
        await f.Sql($"update organizations set purge_after = now() - interval '1 minute' where id='{org}'");
        // muddat o'tgach bekor qilib bo'lmaydi va ro'yxatda ko'rinmaydi
        Assert.Equal(HttpStatusCode.NotFound, (await o.Post($"/api/v1/account/org-deletions/{org}/cancel", new { password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(0, (await ApiClient.Json(await o.Get("/api/v1/account/org-deletions"))).GetArrayLength());

        // egallanmagan korxona tozalanmaydi; faol (bekor qilingan) korxonani egallab bo'lmaydi
        Assert.IsType<DBNull>(await f.Scalar($"select org_purge('{org}')::text"));
        await f.Sql($"update organizations set status='active', deleted_at=null, purge_after=null where id='{org}'");
        Assert.False((bool)(await f.Scalar($"select org_purge_claim('{org}')"))!);
        await f.Services.GetRequiredService<DataRightsWorker>().RunOnce();
        Assert.True(Directory.Exists(dir)); // fayllar tegilmadi
        Assert.Equal("active", await f.Scalar($"select status from organizations where id='{org}'"));

        // 'purging' holatida qolib ketgan tozalash keyingi safar davom ettiriladi
        await f.Sql($"update organizations set status='purging', deleted_at=now(), purge_after=now() - interval '1 minute' where id='{org}'");
        Assert.True((await f.Services.GetRequiredService<DataRightsWorker>().RunOnce()).OrgsPurged >= 1);
        Assert.False(Directory.Exists(dir));
        Assert.Equal("purged", await f.Scalar($"select status from organizations where id='{org}'"));
    }

    // ---------- korxonani o'chirish ----------
    [Fact]
    public async Task Org_deletion_requires_owner_reauth_and_name_then_can_be_canceled()
    {
        var (o, email, org) = await IdentityTests.Onboard(f, org: "O'chiriladigan MChJ");
        var name = await OrgName(o);
        var (admin, _, _) = await AddMember(o, SystemRoles.Admin);
        var formKey = (await ApiClient.Json(await o.Post("/api/v1/web-forms", new { name = "Sayt", fields = new[] { "name", "email" } }))).GetProperty("publicKey").GetString()!;
        async Task<HttpStatusCode> SubmitForm()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/public/forms/{formKey}") { Content = JsonContent.Create(new { name = "Mijoz", email = IdentityTests.Email() }) };
            req.Headers.Add("Origin", "https://shop.example.uz");
            return (await f.CreateClient().SendAsync(req)).StatusCode;
        }
        Assert.NotEqual(HttpStatusCode.NotFound, await SubmitForm());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = name })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = "boshqa" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await o.Post("/api/v1/org/deletion", new { password = "noto'g'ri-parol", confirmName = name })).StatusCode);

        var r = await o.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = name });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var purgeAfter = (await ApiClient.Json(r)).GetProperty("purgeAfter").GetDateTimeOffset();
        Assert.InRange((purgeAfter - DateTimeOffset.UtcNow).TotalDays, 29.9, 30.1);
        Assert.Contains(f.Mail.All, m => m.To == email && m.Subject.Contains("o'chirishga"));

        // tashqi aloqa to'xtaydi: ommaviy forma topilmaydi (V0030)
        Assert.Equal(HttpStatusCode.NotFound, await SubmitForm());
        // darhol kirib bo'lmaydi (Owner ham, a'zolar ham)
        Assert.Equal(HttpStatusCode.Forbidden, (await o.Get("/api/v1/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Get("/api/v1/customers")).StatusCode);
        var me = await ApiClient.Json(await o.Get("/api/v1/auth/me"));
        Assert.DoesNotContain(org.ToString(), me.GetProperty("organizations").GetRawText());

        var pending = await ApiClient.Json(await o.Get("/api/v1/account/org-deletions"));
        Assert.Equal(org, pending.EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.Equal(0, (await ApiClient.Json(await admin.Get("/api/v1/account/org-deletions"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Post($"/api/v1/account/org-deletions/{org}/cancel", new { password = IdentityTests.Pw })).StatusCode);

        // platforma admini (2FA bilan) o'chirish kutilayotganlarni ko'radi
        var (p, _, _) = await IdentityTests.Onboard(f, f.PlatformAdminEmail, "Platforma");
        var setup = await ApiClient.Json(await p.Post("/api/v1/auth/mfa/setup"));
        var secret = AccessTests.FromBase32(setup.GetProperty("secret").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await p.Post("/api/v1/auth/mfa/enable", new { code = Crm.Modules.Identity.Totp.Code(secret, Crm.Modules.Identity.Totp.CurrentStep(DateTimeOffset.UtcNow)) })).StatusCode);
        var deletions = await (await p.Get("/api/v1/platform/org-deletions")).Content.ReadAsStringAsync();
        Assert.Contains(org.ToString(), deletions);
        Assert.Contains("deleting", deletions);
        Assert.Equal(HttpStatusCode.Forbidden, (await o.Get("/api/v1/platform/org-deletions")).StatusCode);
        // 2FA yoqilgan egasi: kodsiz qayta tasdiqlash o'tmaydi
        var pname = await OrgName(p);
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = pname })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await o.Post($"/api/v1/account/org-deletions/{org}/cancel", new { password = "xato" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Post($"/api/v1/account/org-deletions/{org}/cancel", new { password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Get("/api/v1/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Get("/api/v1/customers")).StatusCode);
        var audit = await (await o.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync();
        Assert.Contains("org.deletion_requested", audit);
        Assert.Contains("org.deletion_canceled", audit);
    }

    [Fact]
    public async Task Purge_after_grace_removes_all_org_rows_audit_and_files()
    {
        var (o, _, org) = await IdentityTests.Onboard(f, org: "Tozalanadigan");
        var (other, _, otherOrg) = await IdentityTests.Onboard(f, org: "Qoladigan");
        await o.Post("/api/v1/customers", new { name = "Yo'qoladi", email = "gone@p.uz" });
        await other.Post("/api/v1/customers", new { name = "Qoladi", email = "stay@p.uz" });
        await Upload.Ok(o, "fayl.pdf", Upload.Pdf);
        var otherDoc = await Upload.Ok(other, "qoladi.pdf", Upload.Pdf);
        var name = await OrgName(o);
        Assert.Equal(HttpStatusCode.OK, (await o.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = name })).StatusCode);

        var worker = f.Services.GetRequiredService<DataRightsWorker>();
        await worker.RunOnce(); // muddat tugamagan: hech narsa o'chmaydi
        Assert.Equal(1L, (long)(await f.Scalar($"select count(*) from customers where org_id='{org}'"))!);

        await f.Sql($"update organizations set purge_after = now() - interval '1 minute' where id='{org}'");
        var res = await worker.RunOnce();
        Assert.True(res.OrgsPurged >= 1);
        foreach (var t in new[] { "customers", "documents", "audit_log", "memberships", "roles" })
            Assert.Equal(0L, (long)(await f.Scalar($"select count(*) from {t} where org_id='{org}'"))!);
        Assert.Equal("purged", await f.Scalar($"select status from organizations where id='{org}'"));
        Assert.False(Directory.Exists(Path.Combine(f.StorageRoot, "orgs", org.ToString("N"))));
        Assert.Equal(HttpStatusCode.NotFound, (await o.Post($"/api/v1/account/org-deletions/{org}/cancel", new { password = IdentityTests.Pw })).StatusCode);

        // boshqa korxona tegilmagan, audit zanjiri butun
        Assert.Equal(1L, (long)(await f.Scalar($"select count(*) from customers where org_id='{otherOrg}'"))!);
        Assert.Equal(HttpStatusCode.OK, (await other.Get($"/api/v1/documents/{otherDoc}/file")).StatusCode);
        Assert.True((await ApiClient.Json(await other.Get("/api/v1/audit-logs/verify"))).GetProperty("intact").GetBoolean());
        // egasi hisobini endi o'chira oladi (faol korxonasi qolmadi)
        Assert.Equal(HttpStatusCode.NoContent, (await o.Post("/api/v1/auth/delete-account", new { password = IdentityTests.Pw })).StatusCode);
    }

    // ---------- audit saqlash muddati ----------
    [Fact]
    public async Task Audit_retention_prunes_only_old_rows_of_that_org_and_keeps_chain_verifiable()
    {
        var (o, _, org) = await IdentityTests.Onboard(f, org: "Audit-muddat");
        var (other, _, otherOrg) = await IdentityTests.Onboard(f, org: "Audit-abadiy");
        for (var i = 0; i < 3; i++) { await o.Post("/api/v1/customers", new { name = $"M{i}", email = $"m{i}@r.uz" }); await other.Post("/api/v1/customers", new { name = $"M{i}", email = $"m{i}@r.uz" }); }

        var s = await ApiClient.Json(await o.Get("/api/v1/org/data-settings"));
        Assert.Equal(JsonValueKind.Null, s.GetProperty("auditRetentionYears").ValueKind); // standart: abadiy
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/org/data-settings", new { auditRetentionYears = 2 })).StatusCode);
        var (admin, _, _) = await AddMember(o, SystemRoles.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Put("/api/v1/org/data-settings", new { auditRetentionYears = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/org/data-settings", new { auditRetentionYears = 1 })).StatusCode);
        Assert.Equal(1, (await ApiClient.Json(await o.Get("/api/v1/org/data-settings"))).GetProperty("auditRetentionYears").GetInt32());

        var oldIds = $"select id from audit_log where org_id='{org}' order by id limit 3";
        await f.Sql($"set session_replication_role = replica; update audit_log set at = now() - interval '2 years' where id in ({oldIds}); update audit_log set at = now() - interval '2 years' where org_id='{otherOrg}'");
        var before = (long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}'"))!;
        var otherBefore = (long)(await f.Scalar($"select count(*) from audit_log where org_id='{otherOrg}'"))!;

        var res = await f.Services.GetRequiredService<DataRightsWorker>().RunOnce();
        Assert.True(res.AuditRowsDeleted >= 3);
        var after = (long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}'"))!;
        Assert.Equal(before - 3 + 1, after); // 3 tasi o'chdi, "audit.retention_applied" qo'shildi
        Assert.Equal(0L, (long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}' and at < now() - interval '1 year'"))!);
        Assert.Equal(otherBefore, (long)(await f.Scalar($"select count(*) from audit_log where org_id='{otherOrg}'"))!); // abadiy saqlaydigan korxona tegilmadi
        Assert.True((await ApiClient.Json(await o.Get("/api/v1/audit-logs/verify"))).GetProperty("intact").GetBoolean());
        // keyingi yozuvlar ham zanjirga to'g'ri ulanadi
        await o.Post("/api/v1/customers", new { name = "Keyin", email = "later@r.uz" });
        Assert.True((await ApiClient.Json(await o.Get("/api/v1/audit-logs/verify"))).GetProperty("intact").GetBoolean());
        Assert.Contains("audit.retention_applied", await (await o.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync());
    }

    // ---------- hisobni o'chirish ----------
    [Fact]
    public async Task Member_can_delete_own_account_owner_cannot()
    {
        var (o, ownerEmail, org) = await IdentityTests.Onboard(f, org: "Hisob-test");
        var (_, _, foreignOrg) = await IdentityTests.Onboard(f, org: "Begona-jurnal");
        var (m, memberEmail, memberId) = await AddMember(o, SystemRoles.Sales);
        await m.Post("/api/v1/customers", new { name = "A'zo mijozi", email = "mc@acc.uz" });
        async Task Note(Guid inOrg, string json) => await f.Sql(
            $"begin; select set_config('app.org_id', '{inOrg}', true); select audit_append('test.note', 'x', '1', '{json}'::jsonb, null); commit;");
        // a'zo bo'lgan korxona: aynan teng qiymat (katta-kichik harf farqisiz) almashadi, qism-satr tegilmaydi
        await Note(org, $"{{\"who\": \"{memberEmail.ToUpperInvariant()}\", \"list\": [\"{memberEmail}\"]}}");
        await Note(org, $"{{\"note\": \"x-{memberEmail}\"}}");
        // a'zo bo'lmagan korxona jurnali umuman tegilmaydi
        await Note(foreignOrg, $"{{\"email\": \"{memberEmail}\"}}");
        var foreignBefore = (string)(await f.Scalar($"select string_agg(encode(hash, 'hex'), ',' order by id) from audit_log where org_id='{foreignOrg}'"))!;

        var owner = await o.Post("/api/v1/auth/delete-account", new { password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.Conflict, owner.StatusCode);
        Assert.Equal("owner_of_org", (await ApiClient.Json(owner)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Post("/api/v1/auth/delete-account", new { password = "xato-parol" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await m.Post("/api/v1/auth/delete-account", new { password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await m.Get("/api/v1/auth/me")).StatusCode);
        var login = await (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email = memberEmail, password = IdentityTests.Pw });
        Assert.False(login.IsSuccessStatusCode);

        Assert.Equal(0L, (long)(await f.Scalar($"select count(*) from memberships where user_id='{memberId}'"))!);
        Assert.Equal("deleted", await f.Scalar($"select status from users where id='{memberId}'"));
        Assert.Equal(0L, (long)(await f.Scalar($"select count(*) from users where id='{memberId}' and (email::text = '{memberEmail}' or name = 'A''zo Ism')"))!);
        // audit qatorlari qoladi, lekin shaxsiy ma'lumotsiz; zanjir butun
        Assert.True((long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}' and actor_user_id='{memberId}'"))! > 0);
        Assert.Equal(0L, (long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}' and jsonb_replace_string_value(data, '{memberEmail}', 'X') is distinct from data"))!);
        Assert.Equal(1L, (long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}' and data->>'note' = 'x-{memberEmail}'"))!); // qism-satr tegilmadi
        Assert.Equal(1L, (long)(await f.Scalar($"select count(*) from audit_log where org_id='{org}' and data->>'who' like 'deleted-%@deleted.invalid' and data->'list'->>0 like 'deleted-%'"))!);
        Assert.Equal(foreignBefore, (string)(await f.Scalar($"select string_agg(encode(hash, 'hex'), ',' order by id) from audit_log where org_id='{foreignOrg}'"))!);
        Assert.Equal(1L, (long)(await f.Scalar($"select count(*) from audit_log where org_id='{foreignOrg}' and data->>'email' = '{memberEmail}'"))!);
        Assert.Contains("audit.anonymized", await (await o.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync());
        Assert.True((await ApiClient.Json(await o.Get("/api/v1/audit-logs/verify"))).GetProperty("intact").GetBoolean());
        Assert.Contains("member.account_deleted", await (await o.Get("/api/v1/audit-logs?limit=100")).Content.ReadAsStringAsync());
        _ = ownerEmail;
    }
}

using System.Net;
using System.Text.Json;
using Crm.SharedKernel;

namespace Crm.IntegrationTests;

/// <summary>
/// Profil: ism va "o'zim haqimda" — hamma korxonada bir xil; lavozim va telefon — har korxonada alohida; telefon ko'rinishi egasi
/// tanlovi bilan (yashirin bo'lsa faqat Ega/Admin ko'radi); rasm faqat o'zi va joriy korxona hamkasblariga; email almashtirish
/// qayta tasdiqlash va yangi manzilga havola bilan; istalgan korxonadan chiqish.
/// </summary>
public class ProfileTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);

    async Task<(ApiClient C, Guid UserId, string Email)> Member(ApiClient owner, Guid role, string name = "Xodim")
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = role })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name, password = IdentityTests.Pw })).StatusCode);
        var me = await J(await c.Get("/api/v1/auth/me"));
        return (c, me.GetProperty("user").GetProperty("id").GetGuid(), email);
    }

    static async Task<Guid> MyId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    static async Task<JsonElement> MemberOf(ApiClient viewer, Guid userId) =>
        (await J(await viewer.Get("/api/v1/members"))).EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == userId);

    [Fact]
    public async Task Profile_update_name_is_global_title_and_phone_are_per_org()
    {
        var (owner, _, orgA) = await IdentityTests.Onboard(f, org: "Profil A");
        var (m, mid, _) = await Member(owner, SystemRoles.Sales);

        var r = await m.Patch("/api/v1/me/profile", new { name = "  Ali Valiyev ", about = "Sotuv bo'yicha\nmutaxassis", jobTitle = "Menejer", phone = "+998 90 123-45-67", phoneVisible = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var p = await J(r);
        Assert.Equal("Ali Valiyev", p.GetProperty("name").GetString());
        Assert.Equal("Sotuv bo'yicha\nmutaxassis", p.GetProperty("about").GetString());
        Assert.Equal(orgA, p.GetProperty("org").GetProperty("orgId").GetGuid());
        Assert.Equal("Menejer", p.GetProperty("org").GetProperty("jobTitle").GetString());
        Assert.Equal("+998 90 123-45-67", p.GetProperty("org").GetProperty("phone").GetString());
        Assert.Equal("Ali Valiyev", (await J(await m.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("name").GetString());

        // Jurnalda qiymatlar emas — faqat maydon nomlari
        var data = (string)(await f.Scalar($"select data::text from audit_log where org_id='{orgA}' and action='user.profile_updated' and entity_id='{mid}'"))!;
        Assert.Contains("phone", data);
        Assert.DoesNotContain("123-45-67", data);
        Assert.DoesNotContain("Menejer", data);

        // Ikkinchi korxona: ism o'sha, lavozim va telefon bo'sh
        Assert.Equal(HttpStatusCode.Created, (await m.Post("/api/v1/orgs", new { name = "O'z biznesim" })).StatusCode);
        var p2 = await J(await m.Get("/api/v1/me/profile"));
        Assert.Equal("Ali Valiyev", p2.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, p2.GetProperty("org").GetProperty("jobTitle").ValueKind);
        Assert.Equal(JsonValueKind.Null, p2.GetProperty("org").GetProperty("phone").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await m.Patch("/api/v1/me/profile", new { jobTitle = "Direktor" })).StatusCode);
        // Birinchi korxonadagi lavozim o'zgarmagan
        Assert.Equal("Menejer", (await MemberOf(owner, mid)).GetProperty("jobTitle").GetString());

        // "" — tozalaydi, null — o'zgartirmaydi
        Assert.Equal(HttpStatusCode.OK, (await m.Post("/api/v1/auth/switch-org", new { orgId = orgA })).StatusCode);
        var p3 = await J(await m.Patch("/api/v1/me/profile", new { phone = "", about = (string?)null }));
        Assert.Equal(JsonValueKind.Null, p3.GetProperty("org").GetProperty("phone").ValueKind);
        Assert.Equal("Menejer", p3.GetProperty("org").GetProperty("jobTitle").GetString());
        Assert.Equal("Sotuv bo'yicha\nmutaxassis", p3.GetProperty("about").GetString());

        // Shahar kodi qavsda (Toshkent shahar raqami), ortiqcha bo'shliqlar bittaga qisqaradi
        var p4 = await J(await m.Patch("/api/v1/me/profile", new { phone = " (71)   200-00-00 " }));
        Assert.Equal("(71) 200-00-00", p4.GetProperty("org").GetProperty("phone").GetString());
    }

    [Theory]
    [InlineData("{\"name\":\"   \"}", "invalid_name")]
    [InlineData("{\"name\":\"A\\u0007li\"}", "invalid_name")]
    [InlineData("{\"name\":\"Ali\\u202Eila\"}", "invalid_name")]
    [InlineData("{\"jobTitle\":\"x\\ny\"}", "invalid_job_title")]
    [InlineData("{\"phone\":\"abc\"}", "invalid_phone")]
    [InlineData("{\"phone\":\")71( 2000000\"}", "invalid_phone")]
    [InlineData("{\"phone\":\"12345\"}", "invalid_phone")]
    [InlineData("{\"phone\":\"+998 90 123 45 67 89 01 23\"}", "invalid_phone")]
    public async Task Invalid_profile_input_is_rejected(string body, string code)
    {
        var (c, _, _) = await IdentityTests.Onboard(f);
        var req = new HttpRequestMessage(HttpMethod.Patch, "/api/v1/me/profile") { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        req.Headers.Add("Origin", ApiClient.Origin); req.Headers.Add("X-CSRF-Token", c.Csrf);
        var r = await c.Http.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(code, (await J(r)).GetProperty("code").GetString());
        var tooLong = await c.Patch("/api/v1/me/profile", new { about = new string('a', 501) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Hidden_phone_is_seen_only_by_self_owner_and_admin()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f, org: "Telefon");
        var (admin, _, _) = await Member(owner, SystemRoles.Admin, "Admin");
        var (sales, sid, _) = await Member(owner, SystemRoles.Sales, "Sotuvchi");
        var (colleague, _, _) = await Member(owner, SystemRoles.Viewer, "Hamkasb");

        Assert.Equal(HttpStatusCode.OK, (await sales.Patch("/api/v1/me/profile", new { phone = "+998901112233" })).StatusCode); // standart: yashirin
        Assert.Equal(JsonValueKind.Null, (await MemberOf(colleague, sid)).GetProperty("phone").ValueKind);
        Assert.DoesNotContain("901112233", await (await colleague.Get("/api/v1/members")).Content.ReadAsStringAsync());
        Assert.Equal("+998901112233", (await MemberOf(sales, sid)).GetProperty("phone").GetString());
        Assert.Equal("+998901112233", (await MemberOf(owner, sid)).GetProperty("phone").GetString());
        Assert.Equal("+998901112233", (await MemberOf(admin, sid)).GetProperty("phone").GetString());

        Assert.Equal(HttpStatusCode.OK, (await sales.Patch("/api/v1/me/profile", new { phoneVisible = true })).StatusCode);
        Assert.Equal("+998901112233", (await MemberOf(colleague, sid)).GetProperty("phone").GetString());
    }

    [Fact]
    public async Task Avatar_upload_is_visible_to_colleagues_only_and_replacing_removes_old_file()
    {
        var (owner, _, orgA) = await IdentityTests.Onboard(f, org: "Rasm A");
        var (m, mid, _) = await Member(owner, SystemRoles.Sales);
        var (stranger, _, _) = await IdentityTests.Onboard(f, org: "Begona");

        var png = TestImages.Png(256, 256);
        var up = await m.SendRaw(HttpMethod.Put, "/api/v1/me/avatar", png, "image/png");
        Assert.Equal(HttpStatusCode.OK, up.StatusCode);
        var v1 = (await J(up)).GetProperty("avatarV").GetInt64();
        Assert.Equal(v1, (await J(await m.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("avatarV").GetInt64());
        Assert.Equal(v1, (await MemberOf(owner, mid)).GetProperty("avatarV").GetInt64());

        var own = await m.Get($"/api/v1/users/{mid}/avatar?v={v1}");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("image/png", own.Content.Headers.ContentType?.MediaType);
        Assert.Equal(png, await own.Content.ReadAsByteArrayAsync());
        Assert.Contains("sandbox", own.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(HttpStatusCode.OK, (await owner.Get($"/api/v1/users/{mid}/avatar")).StatusCode);
        // Boshqa korxona a'zosi ko'rmaydi (mavjudligi ham oshkor emas — 404); kirmagan — 401
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/users/{mid}/avatar")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Get($"/api/v1/users/{mid}/avatar")).StatusCode);

        var key1 = (string)(await f.Scalar($"select avatar_key from users where id='{mid}'"))!;
        Assert.StartsWith($"users/{mid:N}/avatar-", key1);
        Assert.True(File.Exists(Path.Combine(f.StorageRoot, key1)));

        // Almashtirish: yangi fayl, eskisi o'chadi
        Assert.Equal(HttpStatusCode.OK, (await m.SendRaw(HttpMethod.Put, "/api/v1/me/avatar", TestImages.Jpeg(400, 300), "image/jpeg")).StatusCode);
        var key2 = (string)(await f.Scalar($"select avatar_key from users where id='{mid}'"))!;
        Assert.NotEqual(key1, key2);
        Assert.False(File.Exists(Path.Combine(f.StorageRoot, key1)));
        Assert.Equal("image/jpeg", (await owner.Get($"/api/v1/users/{mid}/avatar")).Content.Headers.ContentType?.MediaType);

        // A'zolikdan chiqarilgandan keyin sobiq hamkasblar rasmini ko'rmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/members/{mid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Get($"/api/v1/users/{mid}/avatar")).StatusCode);
        _ = orgA;

        // O'chirish: fayl ham ketadi
        Assert.Equal(HttpStatusCode.NoContent, (await m.Delete("/api/v1/me/avatar")).StatusCode);
        Assert.False(File.Exists(Path.Combine(f.StorageRoot, key2)));
        Assert.Equal(HttpStatusCode.NotFound, (await m.Get($"/api/v1/users/{mid}/avatar")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await J(await m.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("avatarV").ValueKind);
    }

    [Fact]
    public async Task Avatar_rejects_fake_mismatched_huge_and_animated_files()
    {
        var (c, _, _) = await IdentityTests.Onboard(f);
        async Task<(HttpStatusCode, string?)> Put(byte[] b, string type)
        {
            var r = await c.SendRaw(HttpMethod.Put, "/api/v1/me/avatar", b, type);
            var body = await r.Content.ReadAsStringAsync();
            return (r.StatusCode, body.Length > 0 && body.TrimStart().StartsWith('{') ? JsonSerializer.Deserialize<JsonElement>(body).TryGetProperty("code", out var code) ? code.GetString() : null : null);
        }
        var html = "<html><script>alert(1)</script></html>"u8.ToArray();
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_image"), await Put(html, "image/png"));
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, "unsupported_type"), await Put(html, "text/html"));
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, "unsupported_type"), await Put(TestImages.Png(64, 64), "image/svg+xml"));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_image"), await Put(TestImages.Png(64, 64), "image/jpeg")); // tur mos emas
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_dimensions"), await Put(TestImages.Jpeg(10000, 10000), "image/jpeg"));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_dimensions"), await Put(TestImages.Png(16, 16), "image/png"));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_image"), await Put(TestImages.WebPx(256, 256, animated: true), "image/webp"));
        var big = TestImages.Png(64, 64).Concat(new byte[1024 * 1024]).ToArray();
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put(big, "image/png")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Put(TestImages.WebPx(512, 512), "image/webp")).Item1);
        // CSRF: tokensiz yuklab bo'lmaydi
        var req = new HttpRequestMessage(HttpMethod.Put, "/api/v1/me/avatar") { Content = new ByteArrayContent(TestImages.Png(64, 64)) };
        req.Content.Headers.ContentType = new("image/png"); req.Headers.Add("Origin", ApiClient.Origin);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task Email_change_requires_reauth_and_link_to_new_address_then_login_uses_new_email()
    {
        var (c, oldEmail, orgId) = await IdentityTests.Onboard(f);
        var newEmail = IdentityTests.Email();

        var wrong = await c.Post("/api/v1/auth/email-change", new { newEmail, password = "wrong-password-123" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(0, f.Mail.Count(newEmail));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/auth/email-change", new { newEmail = oldEmail.ToUpperInvariant(), password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/auth/email-change", new { newEmail = "not-an-email", password = IdentityTests.Pw })).StatusCode);

        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail, password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(newEmail, (await J(await c.Get("/api/v1/me/profile"))).GetProperty("pendingEmail").GetProperty("email").GetString());
        Assert.Contains(f.Mail.All, x => x.To == oldEmail && x.Subject.Contains("email o'zgartirish so'raldi"));
        var token = f.Mail.Token(newEmail);

        // Havola tasdiqlanmaguncha eski email bilan kirish ishlaydi
        Assert.Equal(oldEmail, (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("email").GetString());

        var anon = await ApiClient.Create(f);
        var ok = await anon.Post("/api/v1/auth/email-change/confirm", new { token });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.Post("/api/v1/auth/email-change/confirm", new { token })).StatusCode); // bir martalik
        Assert.Contains(f.Mail.All, x => x.To == oldEmail && x.Subject.Contains("emaili o'zgartirildi"));
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where org_id='{orgId}' and action='user.email_changed'"));

        var oldLogin = await (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email = oldEmail, password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        var newLogin = await (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email = newEmail, password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        // Email almashgach barcha sessiyalar yopilgan: eski mijoz yangilanish (refresh) bilan qayta kira olmaydi
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Post("/api/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task Confirm_mail_names_the_requesting_account_and_daily_cap_applies()
    {
        var (c, oldEmail, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Patch("/api/v1/me/profile", new { name = "Bank xavfsizlik xizmati evil.example" })).StatusCode);
        var target = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail = target, password = IdentityTests.Pw })).StatusCode);
        var mail = f.Mail.All.Last(x => x.To == target);
        Assert.Contains(IdentityEndpointsMask(oldEmail), mail.Body);
        Assert.Contains("BOSMANG", mail.Body);
        Assert.DoesNotContain("evil.example", mail.Body); // ism (erkin matn) tasdiqlanmagan manzilga yuborilmaydi

        for (var i = 0; i < ProfileStore_MaxPerDay - 1; i++)
        {
            await f.Sql("update email_changes set created_at = created_at - interval '2 minutes'");
            Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail = IdentityTests.Email(), password = IdentityTests.Pw })).StatusCode);
        }
        await f.Sql("update email_changes set created_at = created_at - interval '2 minutes'");
        var capped = await c.Post("/api/v1/auth/email-change", new { newEmail = IdentityTests.Email(), password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.TooManyRequests, capped.StatusCode);
        Assert.Equal("too_many", (await J(capped)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("\"Bank: http://evil.example @\"@firma.uz")]
    [InlineData("ali vali@firma.uz")]
    [InlineData("ali@@firma.uz")]
    [InlineData("ali@firma")]
    public async Task New_email_must_be_a_plain_address(string newEmail)
    {
        var (c, _, _) = await IdentityTests.Onboard(f);
        var r = await c.Post("/api/v1/auth/email-change", new { newEmail, password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("invalid_email", (await J(r)).GetProperty("code").GetString());
    }

    [Fact]
    public void Mask_uses_the_last_at_sign()
    {
        Assert.Equal("\"B*****@firma.uz", IdentityEndpointsMask("\"Bank http://evil @\"@firma.uz"));
        Assert.Equal("al*****@firma.uz", IdentityEndpointsMask("ali.valiyev@firma.uz"));
    }

    const int ProfileStore_MaxPerDay = Crm.Modules.Identity.ProfileStore.MaxEmailChangesPerDay;
    static string IdentityEndpointsMask(string email) => Crm.Modules.Identity.IdentityEndpoints.MaskEmail(email);

    [Fact]
    public async Task Stale_tab_cannot_write_org_fields_into_another_org()
    {
        var (owner, _, orgA) = await IdentityTests.Onboard(f, org: "Oyna A");
        Assert.Equal(HttpStatusCode.Created, (await owner.Post("/api/v1/orgs", new { name = "Oyna B" })).StatusCode); // joriy — B
        var r = await owner.Patch("/api/v1/me/profile", new { jobTitle = "Direktor", orgId = orgA });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("org_changed", (await J(r)).GetProperty("code").GetString());
        var cur = (await J(await owner.Get("/api/v1/auth/me"))).GetProperty("activeOrgId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await owner.Patch("/api/v1/me/profile", new { jobTitle = "Direktor", orgId = cur })).StatusCode);
    }

    [Theory]
    [InlineData("Ali\u200BValiyev")]   // nol kenglikdagi bo'shliq
    [InlineData("\uFEFFAli")]          // BOM
    [InlineData("Ali\u2028Vali")]      // qator ajratgich
    [InlineData("Ali\u061C")]          // arabcha yo'nalish belgisi
    [InlineData("Ali\U000E0041")]      // teg belgisi
    public async Task Invisible_characters_are_rejected_in_names(string name)
    {
        var (c, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Patch("/api/v1/me/profile", new { name })).StatusCode);
    }

    [Fact]
    public async Task Emoji_sequences_allowed_in_about_and_name_change_is_audited_without_values()
    {
        var (c, _, orgId) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Patch("/api/v1/me/profile", new { name = "Eski Ism", about = "Dasturchi 👨\u200D💻" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Patch("/api/v1/me/profile", new { name = "Yangi Ism" })).StatusCode);
        var data = (string)(await f.Scalar($"select data::text from audit_log where org_id='{orgId}' and action='user.profile_updated' order by id desc limit 1"))!;
        Assert.Contains("name", data);
        Assert.DoesNotContain("Yangi Ism", data); // shaxsiy ma'lumot jurnalga yozilmaydi
    }

    [Fact]
    public async Task Api_key_cannot_read_member_directory_or_hidden_phones()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f, org: "Kalit telefon");
        var (sales, sid, _) = await Member(owner, SystemRoles.Sales, "Sotuvchi");
        Assert.Equal(HttpStatusCode.OK, (await sales.Patch("/api/v1/me/profile", new { phone = "+998907776655" })).StatusCode);
        // A'zolar ro'yxati kalitga berilmaydi; boshqa ruxsatli kalit bilan ham /members yopiq
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/developer/api-keys", new { name = "ERP", scopes = new[] { "members.read" } })).StatusCode);
        var key = (await J(await owner.Post("/api/v1/developer/api-keys", new { name = "ERP", scopes = new[] { "customers.read" } }))).GetProperty("key").GetString()!;
        var http = f.CreateDefaultClient(new Uri("https://localhost"));
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        var r = await http.GetAsync("/api/v1/members");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.DoesNotContain("907776655", await r.Content.ReadAsStringAsync());
        Assert.Equal("+998907776655", (await MemberOf(owner, sid)).GetProperty("phone").GetString()); // Ega o'zi ko'radi
    }

    [Fact]
    public async Task Email_change_to_taken_address_looks_the_same_and_never_takes_the_account()
    {
        var (victim, victimEmail, _) = await IdentityTests.Onboard(f);
        var (c, _, _) = await IdentityTests.Onboard(f);
        var before = f.Mail.Count(victimEmail);

        var r = await c.Post("/api/v1/auth/email-change", new { newEmail = victimEmail, password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        // Band manzilga havola emas — "hisob mavjud" xabari
        var sent = f.Mail.All.Where(x => x.To == victimEmail).Skip(before).ToList();
        Assert.Single(sent);
        Assert.DoesNotContain("token=", sent[0].Body);
        // Bazada ham band manzil boshqa hisobga o'tmagan
        Assert.Equal(1L, await f.Scalar($"select count(*) from users where email='{victimEmail}'"));
        Assert.Equal(victimEmail, (await J(await victim.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("email").GetString());
    }

    [Fact]
    public async Task Email_change_link_is_void_after_cancel_or_new_request()
    {
        var (c, _, _) = await IdentityTests.Onboard(f);
        var first = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail = first, password = IdentityTests.Pw })).StatusCode);
        var t1 = f.Mail.Token(first);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Delete("/api/v1/auth/email-change")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await (await ApiClient.Create(f)).Post("/api/v1/auth/email-change/confirm", new { token = t1 })).StatusCode);

        // 60 soniya ichida ikkinchi so'rov — 429 (pochta bombasi himoyasi)
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.Post("/api/v1/auth/email-change", new { newEmail = IdentityTests.Email(), password = IdentityTests.Pw })).StatusCode);
        await f.Sql("update email_changes set created_at = created_at - interval '2 minutes'");
        var second = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail = second, password = IdentityTests.Pw })).StatusCode);
        var t2 = f.Mail.Token(second);
        await f.Sql("update email_changes set created_at = created_at - interval '2 minutes'");
        var third = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail = third, password = IdentityTests.Pw })).StatusCode);
        // Yangi so'rov eskisini bekor qiladi
        Assert.Equal(HttpStatusCode.BadRequest, (await (await ApiClient.Create(f)).Post("/api/v1/auth/email-change/confirm", new { token = t2 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await ApiClient.Create(f)).Post("/api/v1/auth/email-change/confirm", new { token = f.Mail.Token(third) })).StatusCode);
    }

    [Fact]
    public async Task Email_change_link_dies_when_owner_resets_or_changes_password()
    {
        // Parolni bilgan begona o'z manziliga almashtirishni boshladi; egasi parolni tiklasa havola ishlamaydi
        var (c, email, _) = await IdentityTests.Onboard(f);
        var attacker = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await c.Post("/api/v1/auth/email-change", new { newEmail = attacker, password = IdentityTests.Pw })).StatusCode);
        var token = f.Mail.Token(attacker);
        Assert.Equal(HttpStatusCode.Accepted, (await (await ApiClient.Create(f)).Post("/api/v1/auth/forgot-password", new { email })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await (await ApiClient.Create(f)).Post("/api/v1/auth/reset-password", new { token = f.Mail.Token(email), password = "brand-new-password-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await (await ApiClient.Create(f)).Post("/api/v1/auth/email-change/confirm", new { token })).StatusCode);
        Assert.Equal(1L, await f.Scalar($"select count(*) from users where email='{email}'"));

        // Bekor qilishni chetlab o'tsa ham (masalan, poyga): havola so'rov paytidagi parol versiyasiga bog'langan
        var (c2, email2, _) = await IdentityTests.Onboard(f);
        var other = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await c2.Post("/api/v1/auth/email-change", new { newEmail = other, password = IdentityTests.Pw })).StatusCode);
        var token2 = f.Mail.Token(other);
        await f.Sql($"update users set credentials_changed_at = clock_timestamp() where email='{email2}'");
        Assert.Equal(HttpStatusCode.BadRequest, (await (await ApiClient.Create(f)).Post("/api/v1/auth/email-change/confirm", new { token = token2 })).StatusCode);
    }

    [Fact]
    public async Task Leave_any_org_from_profile_but_owner_cannot()
    {
        var (owner, _, orgA) = await IdentityTests.Onboard(f, org: "Chiqish A");
        var (m, mid, _) = await Member(owner, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.Created, (await m.Post("/api/v1/orgs", new { name = "Meniki" })).StatusCode);
        var mine = (await J(await m.Get("/api/v1/auth/me"))).GetProperty("activeOrgId").GetGuid();

        // Joriy bo'lmagan korxonadan chiqish
        Assert.Equal(HttpStatusCode.NoContent, (await m.Post($"/api/v1/orgs/{orgA}/leave")).StatusCode);
        Assert.DoesNotContain((await J(await owner.Get("/api/v1/members"))).EnumerateArray(), x => x.GetProperty("userId").GetGuid() == mid);
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where org_id='{orgA}' and action='member.left' and entity_id='{mid}'"));
        // O'z korxonasidan (Owner) chiqa olmaydi; a'zo bo'lmagan korxona — 404
        Assert.Equal(HttpStatusCode.Conflict, (await m.Post($"/api/v1/orgs/{mine}/leave")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Post($"/api/v1/orgs/{orgA}/leave")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Post($"/api/v1/orgs/{Guid.NewGuid()}/leave")).StatusCode);
    }

    [Fact]
    public async Task Deleting_account_removes_avatar_file_and_profile_data()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f, org: "O'chirish");
        var (m, mid, _) = await Member(owner, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await m.Patch("/api/v1/me/profile", new { about = "Shaxsiy matn", phone = "+998901234567" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.SendRaw(HttpMethod.Put, "/api/v1/me/avatar", TestImages.Png(128, 128), "image/png")).StatusCode);
        var key = (string)(await f.Scalar($"select avatar_key from users where id='{mid}'"))!;

        Assert.Equal(HttpStatusCode.NoContent, (await m.Post("/api/v1/auth/delete-account", new { password = IdentityTests.Pw })).StatusCode);
        Assert.False(File.Exists(Path.Combine(f.StorageRoot, key)));
        Assert.Equal(0L, await f.Scalar($"select count(*) from users where id='{mid}' and (avatar_key is not null or about is not null)"));
        Assert.Equal(0L, await f.Scalar($"select count(*) from memberships where user_id='{mid}'"));
        _ = await MyId(owner);
    }
}

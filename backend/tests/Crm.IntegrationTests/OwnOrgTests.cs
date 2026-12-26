using System.Net;
using System.Text.Json;
using Crm.Modules.Identity;
using Crm.SharedKernel;

namespace Crm.IntegrationTests;

/// <summary>
/// O'z korxonasini yaratish: taklif orqali kelgan xodim ham o'z biznesini yurita oladi. Egalik, bepul tarif, limit (platforma
/// sozlamasi), parallel so'rovlar, korxonalar orasidagi izolyatsiya.
/// </summary>
public class OwnOrgTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);

    async Task<(ApiClient C, string Email)> InvitedMember(ApiClient owner)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Xodim", password = IdentityTests.Pw })).StatusCode);
        return (c, email);
    }

    async Task SetLimit(int n) => await f.Sql($"update platform_settings set value='{n}' where key='orgs.max_per_user'");

    [Fact]
    public async Task Invited_member_creates_own_org_becomes_owner_on_free_plan_and_session_switches()
    {
        await SetLimit(3);
        var (owner, _, inviterOrg) = await IdentityTests.Onboard(f, org: "Taklif qiluvchi");
        var (m, email) = await InvitedMember(owner);

        var r = await m.Post("/api/v1/orgs", new { name = "  Mening biznesim  " });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var orgId = (await J(r)).GetProperty("orgId").GetGuid();

        var me = await J(await m.Get("/api/v1/auth/me"));
        Assert.Equal(orgId, me.GetProperty("activeOrgId").GetGuid());
        var orgs = me.GetProperty("organizations").EnumerateArray().ToList();
        Assert.Equal(2, orgs.Count);
        var mine = orgs.Single(o => o.GetProperty("id").GetGuid() == orgId);
        Assert.Equal("Mening biznesim", mine.GetProperty("name").GetString());
        Assert.Equal("owner", mine.GetProperty("role").GetString());

        // darhol bepul tarif, sinovsiz
        Assert.Equal("free", await f.Scalar($"select plan_code from org_subscriptions where org_id='{orgId}'"));
        Assert.Equal("active", await f.Scalar($"select status from org_subscriptions where org_id='{orgId}'"));
        // audit yozuvi yangi korxonada
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where org_id='{orgId}' and action='org.created'"));

        // yangi korxonada egasi sifatida ishlay oladi (taklif qila oladi)
        Assert.Equal(HttpStatusCode.Accepted, (await m.Post("/api/v1/orgs/current/invites", new { email = IdentityTests.Email(), roleId = SystemRoles.Viewer })).StatusCode);
        // eski korxonaga qaytish mumkin, u yerda roli o'zgarmagan (sotuvchi — taklif qila olmaydi)
        Assert.Equal(HttpStatusCode.OK, (await m.Post("/api/v1/auth/switch-org", new { orgId = inviterOrg })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Post("/api/v1/orgs/current/invites", new { email = IdentityTests.Email(), roleId = SystemRoles.Viewer })).StatusCode);
        // ro'yxatdan o'tishdagi korxona esa sinov tarifida (eski xulq o'zgarmagan)
        Assert.Equal("trial", await f.Scalar($"select status from org_subscriptions where org_id='{inviterOrg}'"));
        _ = email;
    }

    [Fact]
    public async Task Data_of_the_new_org_is_isolated_from_the_inviters_org()
    {
        await SetLimit(3);
        var (owner, _, _) = await IdentityTests.Onboard(f, org: "Izolyatsiya A");
        var (m, _) = await InvitedMember(owner);
        var ownerCustomer = (await J(await owner.Post("/api/v1/customers", new { name = "A mijozi", email = "a@a.uz" }))).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Created, (await m.Post("/api/v1/orgs", new { name = "Izolyatsiya B" })).StatusCode);
        var mineCustomer = (await J(await m.Post("/api/v1/customers", new { name = "B mijozi", email = "b@b.uz" }))).GetProperty("id").GetGuid();

        var inB = (await J(await m.Get("/api/v1/customers"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([mineCustomer], inB);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Get($"/api/v1/customers/{ownerCustomer}")).StatusCode);
        var inA = (await J(await owner.Get("/api/v1/customers"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.DoesNotContain(mineCustomer, inA);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Get($"/api/v1/customers/{mineCustomer}")).StatusCode);
    }

    [Fact]
    public async Task Limit_counts_only_owned_orgs_and_is_enforced()
    {
        await SetLimit(3);
        var (owner, _, _) = await IdentityTests.Onboard(f, org: "Birinchi"); // 1 ta egalik
        // boshqa korxonadagi a'zolik hisobga kirmaydi
        var (other, _, _) = await IdentityTests.Onboard(f, org: "Begona");
        var (m, mEmail) = await InvitedMember(other);
        _ = mEmail;

        Assert.Equal(HttpStatusCode.Created, (await owner.Post("/api/v1/orgs", new { name = "Ikkinchi" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await owner.Post("/api/v1/orgs", new { name = "Uchinchi" })).StatusCode);
        var over = await owner.Post("/api/v1/orgs", new { name = "To'rtinchi" });
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        var j = await J(over);
        Assert.Equal("org_limit", j.GetProperty("code").GetString());
        Assert.Equal(3, j.GetProperty("limit").GetInt32());

        // a'zo (0 ta egalik) uchta yarata oladi
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Created, (await m.Post("/api/v1/orgs", new { name = $"M{i}" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Post("/api/v1/orgs", new { name = "M3" })).StatusCode);
    }

    [Fact]
    public async Task Orgs_pending_deletion_still_count_so_delete_and_cancel_cannot_bypass_the_limit()
    {
        await SetLimit(1);
        var name = "O'chiriladigan " + Guid.NewGuid().ToString("N")[..6];
        var (owner, _, _) = await IdentityTests.Onboard(f, org: name);
        Assert.Equal(HttpStatusCode.OK, (await owner.Post("/api/v1/org/deletion", new { password = IdentityTests.Pw, confirmName = name })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post("/api/v1/orgs", new { name = "Yangisi" })).StatusCode);
        await SetLimit(3);
    }

    [Fact]
    public async Task Ownership_transfer_respects_the_receivers_limit()
    {
        await SetLimit(3);
        var (owner, _, _) = await IdentityTests.Onboard(f, org: "Topshiruvchi");
        var (m, mEmail) = await InvitedMember(owner);
        Assert.Equal(HttpStatusCode.Created, (await m.Post("/api/v1/orgs", new { name = "Xodimning o'zi" })).StatusCode); // m: 1 ta egalik
        var mId = (Guid)(await f.Scalar($"select id from users where email='{mEmail}'"))!;

        await SetLimit(1);
        var r = await owner.Post("/api/v1/org/transfer-ownership", new { userId = mId, password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("org_limit", await r.Content.ReadAsStringAsync());
        Assert.Equal(1L, await f.Scalar($"select count(*) from memberships m join users u on u.id=m.user_id where u.email='{mEmail}' and m.is_owner"));

        await SetLimit(2);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = mId, password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(2L, await f.Scalar($"select count(*) from memberships m join users u on u.id=m.user_id where u.email='{mEmail}' and m.is_owner"));
        await SetLimit(3);
    }

    [Fact]
    public async Task Parallel_requests_cannot_exceed_the_limit()
    {
        await SetLimit(2);
        var (owner, email, _) = await IdentityTests.Onboard(f, org: "Parallel"); // 1 ta, bitta joy qoldi
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => owner.Post("/api/v1/orgs", new { name = $"P{i}" })));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(2L, await f.Scalar($"select count(*) from memberships m join users u on u.id=m.user_id where u.email='{email}' and m.is_owner"));
        await SetLimit(3);
    }

    [Fact]
    public async Task Validation_auth_and_csrf()
    {
        await SetLimit(3);
        var (c, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Post("/api/v1/orgs", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/orgs", new { name = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/api/v1/orgs", new { name = new string('a', 101) })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/orgs", new { name = "X" }, csrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/api/v1/orgs", new { name = "X" }, origin: "https://evil.test")).StatusCode);
    }

    [Fact]
    public async Task Platform_admin_changes_the_limit_others_cannot()
    {
        await SetLimit(3);
        var admin = await PlatformAdmin();
        var (user, _, _) = await IdentityTests.Onboard(f, org: "Sozlama");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Put("/api/v1/platform/settings/orgs.max_per_user", new { value = 10 })).StatusCode);

        var list = await J(await admin.Get("/api/v1/platform/settings"));
        Assert.Contains(list.EnumerateArray(), x => x.GetProperty("key").GetString() == "orgs.max_per_user" && x.GetProperty("value").GetInt32() == 3);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Put("/api/v1/platform/settings/orgs.max_per_user", new { value = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Put("/api/v1/platform/settings/orgs.max_per_user", new { value = "5" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Put("/api/v1/platform/settings/unknown.key", new { value = 5 })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.Put("/api/v1/platform/settings/orgs.max_per_user", new { value = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await user.Post("/api/v1/orgs", new { name = "Ortiqcha" })).StatusCode); // 1 ta bor — limit 1
        Assert.Equal(1L, await f.Scalar("select count(*) from platform_audit where action='setting.set' and data->>'key'='orgs.max_per_user' and data->>'new'='1'"));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Put("/api/v1/platform/settings/orgs.max_per_user", new { value = 3 })).StatusCode);
    }

    async Task<ApiClient> PlatformAdmin()
    {
        var existing = (long)(await f.Scalar($"select count(*) from users where email='{f.PlatformAdminEmail}'"))!;
        Assert.Equal(0L, existing); // shu klass uchun yagona chaqiruv
        var (c, _, _) = await IdentityTests.Onboard(f, f.PlatformAdminEmail, "Platforma");
        var setup = await J(await c.Post("/api/v1/auth/mfa/setup"));
        var secret = AccessTests.FromBase32(setup.GetProperty("secret").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/mfa/enable", new { code = Totp.Code(secret, Totp.CurrentStep(DateTimeOffset.UtcNow)) })).StatusCode);
        return c;
    }
}

/// <summary>Ro'yxatdan o'tish "closed" bo'lsa — o'z korxonasini yaratish ham yopiq.</summary>
public class OwnOrgClosedTests(OwnOrgClosedTests.ClosedFactory f) : IClassFixture<OwnOrgClosedTests.ClosedFactory>
{
    public sealed class ClosedFactory : DbApiFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder b)
        {
            base.ConfigureWebHost(b);
            b.UseSetting("Auth:Registration", "closed");
        }
    }

    [Fact]
    public async Task Creating_own_org_is_blocked_when_registration_is_closed()
    {
        await f.Sql("insert into organizations(id,name) values ('11111111-1111-1111-1111-111111111111','Seed')");
        var email = IdentityTests.Email();
        var hash = new PasswordHasher(new AuthOptions()).Hash(IdentityTests.Pw);
        await f.Sql($"insert into users(id,email,name,password_hash,email_verified_at) values (gen_random_uuid(),'{email}','U','{hash}',now())");
        await f.Sql($"insert into memberships(org_id,user_id,role_id,is_owner) select '11111111-1111-1111-1111-111111111111', id, '{SystemRoles.Owner}', true from users where email='{email}'");
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/login", new { email, password = IdentityTests.Pw })).StatusCode);
        var r = await c.Post("/api/v1/orgs", new { name = "Yangi" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("registration_closed", await r.Content.ReadAsStringAsync());
    }
}

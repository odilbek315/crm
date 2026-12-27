using System.Net;
using System.Text.Json;
using Crm.Modules.Identity;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

public class AccessTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static string Email() => IdentityTests.Email();

    /// <summary>Owner taklif qiladi, yangi foydalanuvchi qabul qiladi: tayyor mijoz va uning id'si.</summary>
    async Task<(ApiClient C, string Email, Guid UserId)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        var r = await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Member", password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var me = await ApiClient.Json(await c.Get("/api/v1/auth/me"));
        return (c, email, me.GetProperty("user").GetProperty("id").GetGuid());
    }

    static async Task<Guid> UserId(ApiClient c) =>
        (await ApiClient.Json(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    static async Task<Guid> Id(HttpResponseMessage r) => (await ApiClient.Json(r)).GetProperty("id").GetGuid();

    // ---------- tizim rollari matritsasi ----------
    [Fact]
    public async Task System_role_matrix()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var roles = await ApiClient.Json(await owner.Get("/api/v1/roles"));
        Dictionary<string, string> P(string key) =>
            roles.EnumerateArray().Single(r => r.GetProperty("key").GetString() == key).GetProperty("permissions")
                .EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!);

        var owner_ = P("owner"); var admin = P("admin"); var mgr = P("manager"); var sales = P("sales"); var acc = P("accountant"); var viewer = P("viewer");
        Assert.True(owner_.ContainsKey("org.billing") && owner_.ContainsKey("org.transfer"));
        Assert.False(admin.ContainsKey("org.billing") || admin.ContainsKey("org.transfer"));
        Assert.True(admin.ContainsKey("roles.manage") && admin.ContainsKey("members.manage"));
        Assert.Equal("team", mgr["customers.write"]);
        Assert.Equal("own", sales["customers.read"]);
        Assert.False(sales.ContainsKey("customers.delete") || sales.ContainsKey("members.invite"));
        Assert.Equal("org", acc["invoices.write"]);
        Assert.False(acc.ContainsKey("customers.write"));
        Assert.All(viewer, kv => Assert.True(kv.Key.EndsWith(".read") || kv.Key == "chat.use", kv.Key));
        Assert.All(viewer, kv => Assert.Equal("org", kv.Value));
    }

    [Fact]
    public async Task Endpoints_enforce_permissions()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, _, _) = await AddMember(owner, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await owner.Get("/api/v1/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Get("/api/v1/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.Get("/api/v1/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Post("/api/v1/roles", new { name = "X", permissions = new Dictionary<string, string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Get("/api/v1/members")).StatusCode);
    }

    // ---------- huquqdan oshirmaslik, Owner himoyasi ----------
    [Fact]
    public async Task Cannot_grant_what_you_do_not_have()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        // custom rol: faqat rollarni boshqarish + mijozlarni o'z doirasida ko'rish
        var rid = await Id(await owner.Post("/api/v1/roles", new { name = "Rol-menejer", permissions = new Dictionary<string, string> { ["roles.manage"] = "org", ["members.read"] = "org", ["customers.read"] = "own" } }));
        var (rm, _, _) = await AddMember(owner, rid);

        Assert.Equal(HttpStatusCode.Forbidden, (await rm.Post("/api/v1/roles", new { name = "Kuchli", permissions = new Dictionary<string, string> { ["customers.read"] = "org" } })).StatusCode); // ko'lam oshirish
        Assert.Equal(HttpStatusCode.Forbidden, (await rm.Post("/api/v1/roles", new { name = "Kuchli2", permissions = new Dictionary<string, string> { ["invoices.read"] = "own" } })).StatusCode); // yo'q ruxsat
        Assert.Equal(HttpStatusCode.Created, (await rm.Post("/api/v1/roles", new { name = "Mos", permissions = new Dictionary<string, string> { ["customers.read"] = "own" } })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/roles", new { name = "Egalik", permissions = new Dictionary<string, string> { ["org.billing"] = "org" } })).StatusCode); // owner-only
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/roles", new { name = "Noma'lum", permissions = new Dictionary<string, string> { ["x.y"] = "org" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/roles", new { name = "Ko'lam", permissions = new Dictionary<string, string> { ["audit.read"] = "own" } })).StatusCode); // ko'lamsiz ruxsat
    }

    [Fact]
    public async Task Owner_is_protected_and_admins_are_owner_managed()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var ownerId = await UserId(owner);
        var (admin, _, adminId) = await AddMember(owner, SystemRoles.Admin);
        var (admin2, _, admin2Id) = await AddMember(owner, SystemRoles.Admin);
        var (sales, _, salesId) = await AddMember(owner, SystemRoles.Sales);

        // Admin Ownerga tegolmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Patch($"/api/v1/members/{ownerId}", new { roleId = SystemRoles.Viewer })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Delete($"/api/v1/members/{ownerId}")).StatusCode);
        // o'z rolini o'zgartira olmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Patch($"/api/v1/members/{adminId}", new { roleId = SystemRoles.Viewer })).StatusCode);
        // boshqa adminni faqat Owner o'zgartiradi
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Patch($"/api/v1/members/{admin2Id}", new { roleId = SystemRoles.Viewer })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Delete($"/api/v1/members/{admin2Id}")).StatusCode);
        // Adminni va Ownerlikni berib bo'lmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Patch($"/api/v1/members/{salesId}", new { roleId = SystemRoles.Admin })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Patch($"/api/v1/members/{salesId}", new { roleId = SystemRoles.Owner })).StatusCode);
        // Admin oddiy a'zoni o'zgartira oladi
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Patch($"/api/v1/members/{salesId}", new { roleId = SystemRoles.Manager })).StatusCode);
        // Owner adminni o'zgartira oladi
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/members/{admin2Id}", new { roleId = SystemRoles.Viewer })).StatusCode);
        // oddiy a'zo hech narsa o'zgartira olmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Patch($"/api/v1/members/{adminId}", new { roleId = SystemRoles.Viewer })).StatusCode);
    }

    [Fact]
    public async Task Role_changes_take_effect_immediately_without_new_token()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var rid = await Id(await owner.Post("/api/v1/roles", new { name = "Auditor", permissions = new Dictionary<string, string> { ["audit.read"] = "org", ["members.read"] = "org" } }));
        var (aud, _, _) = await AddMember(owner, rid);
        Assert.Equal(HttpStatusCode.OK, (await aud.Get("/api/v1/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Put($"/api/v1/roles/{rid}", new { name = "Auditor", permissions = new Dictionary<string, string> { ["members.read"] = "org" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await aud.Get("/api/v1/audit-logs")).StatusCode);
    }

    [Fact]
    public async Task Removed_member_loses_access_but_keeps_account()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (m, _, mid) = await AddMember(owner, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await m.Get("/api/v1/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/members/{mid}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Get("/api/v1/members")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Get("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Role_deletion_is_blocked_while_in_use_and_system_roles_are_immutable()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var rid = await Id(await owner.Post("/api/v1/roles", new { name = "Vaqtinchalik", permissions = new Dictionary<string, string> { ["members.read"] = "org" } }));
        await AddMember(owner, rid);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Delete($"/api/v1/roles/{rid}")).StatusCode);
        var free = await Id(await owner.Post("/api/v1/roles", new { name = "Bo'sh", permissions = new Dictionary<string, string>() }));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/roles/{free}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Delete($"/api/v1/roles/{SystemRoles.Sales}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Put($"/api/v1/roles/{SystemRoles.Viewer}", new { name = "X", permissions = new Dictionary<string, string>() })).StatusCode);
    }

    // ---------- tenant izolyatsiyasi ----------
    [Fact]
    public async Task Other_orgs_data_is_invisible_and_untouchable()
    {
        var (a, _, _) = await IdentityTests.Onboard(f, org: "A");
        var (b, _, _) = await IdentityTests.Onboard(f, org: "B");
        var (_, _, bMember) = await AddMember(b, SystemRoles.Sales);
        await b.Post("/api/v1/roles", new { name = "Faqat-B", permissions = new Dictionary<string, string>() });

        var rolesA = await ApiClient.Json(await a.Get("/api/v1/roles"));
        Assert.DoesNotContain(rolesA.EnumerateArray(), r => r.GetProperty("name").GetString() == "Faqat-B");
        Assert.Equal(HttpStatusCode.NotFound, (await a.Patch($"/api/v1/members/{bMember}", new { roleId = SystemRoles.Viewer })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Delete($"/api/v1/members/{bMember}")).StatusCode);
        var membersA = await ApiClient.Json(await a.Get("/api/v1/members"));
        Assert.DoesNotContain(membersA.EnumerateArray(), m => m.GetProperty("userId").GetGuid() == bMember);
    }

    [Fact]
    public async Task Permissions_follow_the_active_org()
    {
        var (a, _, orgA) = await IdentityTests.Onboard(f, org: "Own");           // a = owner of orgA
        var (b, bEmail, _) = await IdentityTests.Onboard(f, org: "Other");       // b = owner of orgB
        Assert.Equal(HttpStatusCode.Accepted, (await b.Post("/api/v1/orgs/current/invites", new { email = Email(), roleId = SystemRoles.Viewer })).StatusCode);
        var (guest, guestEmail, _) = await IdentityTests.Onboard(f);             // guest owns own org
        await b.Post("/api/v1/orgs/current/invites", new { email = guestEmail, roleId = SystemRoles.Viewer });
        Assert.Equal(HttpStatusCode.OK, (await guest.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(guestEmail) })).StatusCode);
        var orgs = (await ApiClient.Json(await guest.Get("/api/v1/auth/me"))).GetProperty("organizations");
        var orgB = orgs.EnumerateArray().Single(o => o.GetProperty("role").GetString() == "viewer").GetProperty("id").GetGuid();

        // o'z korxonasida owner: rol yarata oladi; boshqasida viewer: yarata olmaydi
        Assert.Equal(HttpStatusCode.Created, (await guest.Post("/api/v1/roles", new { name = "Mening", permissions = new Dictionary<string, string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.Post("/api/v1/auth/switch-org", new { orgId = orgB })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.Post("/api/v1/roles", new { name = "Begona", permissions = new Dictionary<string, string>() })).StatusCode);
        _ = a; _ = orgA; _ = bEmail;
    }

    // ---------- jamoa daraxti ----------
    [Fact]
    public async Task Team_tree_scope_cycle_protection_and_settings()
    {
        var (owner, _, orgId) = await IdentityTests.Onboard(f);
        var branch = await Id(await owner.Post("/api/v1/teams", new { name = "Toshkent", kind = "branch" }));
        var dept = await Id(await owner.Post("/api/v1/teams", new { name = "Sotuv", kind = "department", parentId = branch }));
        var group = await Id(await owner.Post("/api/v1/teams", new { name = "Guruh-1", kind = "group", parentId = dept }));
        var branch2 = await Id(await owner.Post("/api/v1/teams", new { name = "Samarqand", kind = "branch" }));

        var (mgr, _, mgrId) = await AddMember(owner, SystemRoles.Manager);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/members/{mgrId}", new { teamId = branch })).StatusCode);
        var acl = f.Services.GetRequiredService<IAccessService>();
        var a1 = await acl.Get(orgId, mgrId);
        Assert.Equal(3, a1!.TeamIds.Count); // Toshkent + Sotuv + Guruh-1
        Assert.Contains(group, a1.TeamIds);

        // ko'chirish: dept → Samarqand; manager Toshkent ichida endi faqat o'zini ko'radi
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/teams/{dept}", new { parentId = branch2 })).StatusCode);
        Assert.Single((await acl.Get(orgId, mgrId))!.TeamIds);
        // sikl: Samarqand ni o'zining quyi jamoasi ostiga ko'chirib bo'lmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Patch($"/api/v1/teams/{branch2}", new { parentId = group })).StatusCode);
        // quyi jamoasi bor jamoani o'chirib bo'lmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Delete($"/api/v1/teams/{branch2}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Delete($"/api/v1/teams/{branch}")).StatusCode); // manager a'zo
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/teams/{group}")).StatusCode);

        // sozlama: quyi jamoalarni kiritmaslik
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/teams/{dept}", new { moveToRoot = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/members/{mgrId}", new { teamId = branch2 })).StatusCode);
        Assert.Single((await acl.Get(orgId, mgrId))!.TeamIds);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch($"/api/v1/teams/{dept}", new { parentId = branch2 })).StatusCode);
        Assert.Equal(2, (await acl.Get(orgId, mgrId))!.TeamIds.Count);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch("/api/v1/org/settings", new { teamScopeIncludesChildren = false })).StatusCode);
        Assert.Single((await acl.Get(orgId, mgrId))!.TeamIds);
        _ = mgr;
    }

    [Fact]
    public async Task Cannot_force_org_mfa_without_own_mfa()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Patch("/api/v1/org/settings", new { mfaRequired = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch("/api/v1/org/settings", new { crossOrgTasksEnabled = false })).StatusCode);
        Assert.False((await ApiClient.Json(await owner.Get("/api/v1/org/settings"))).GetProperty("crossOrgTasksEnabled").GetBoolean());
    }

    // ---------- ownerlikni topshirish ----------
    [Fact]
    public async Task Ownership_transfer()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var ownerId = await UserId(owner);
        var (admin, _, adminId) = await AddMember(owner, SystemRoles.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = IdentityTests.Pw })).StatusCode); // admin qila olmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = "noto'g'ri-parol-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = IdentityTests.Pw })).StatusCode);

        var members = await ApiClient.Json(await admin.Get("/api/v1/members"));
        Assert.Equal(adminId, members.EnumerateArray().Single(m => m.GetProperty("isOwner").GetBoolean()).GetProperty("userId").GetGuid());
        Assert.Equal("Admin", members.EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == ownerId).GetProperty("roleName").GetString());
        // endi eski owner topshira olmaydi, yangisi qila oladi
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = ownerId, password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Get("/api/v1/audit-logs")).StatusCode);
    }

    [Fact]
    public async Task Ownership_transfer_wrong_password_attempts_lock_the_account()
    {
        var (owner, email, _) = await IdentityTests.Onboard(f);
        var (_, _, adminId) = await AddMember(owner, SystemRoles.Admin);
        for (var i = 0; i < 5; i++)
        {
            var r = await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = "noto'g'ri-parol-1" });
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Equal("reauth_failed", (await ApiClient.Json(r)).GetProperty("code").GetString());
        }
        Assert.NotNull(await f.Scalar($"select locked_until from users where email='{email}' and locked_until > now()"));
        // bloklangan hisob: to'g'ri parol bilan ham topshirib bo'lmaydi, kirib ham bo'lmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Post("/api/v1/auth/login", new { email, password = IdentityTests.Pw })).StatusCode);
        var members = await ApiClient.Json(await owner.Get("/api/v1/members"));
        Assert.NotEqual(adminId, members.EnumerateArray().Single(m => m.GetProperty("isOwner").GetBoolean()).GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task Ownership_transfer_requires_second_factor_when_mfa_enabled()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (_, _, adminId) = await AddMember(owner, SystemRoles.Admin);
        var setup = await ApiClient.Json(await owner.Post("/api/v1/auth/mfa/setup"));
        var secret = FromBase32(setup.GetProperty("secret").GetString()!);
        var en = await owner.Post("/api/v1/auth/mfa/enable", new { code = Crm.Modules.Identity.Totp.Code(secret, Crm.Modules.Identity.Totp.CurrentStep(DateTimeOffset.UtcNow)) });
        Assert.Equal(HttpStatusCode.OK, en.StatusCode);
        var recovery = (await ApiClient.Json(en)).GetProperty("recoveryCodes")[0].GetString()!;

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = IdentityTests.Pw, code = "000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Post("/api/v1/org/transfer-ownership", new { userId = adminId, password = IdentityTests.Pw, code = recovery })).StatusCode);
    }

    // ---------- UAT N9: sotuvchi o'z tasdiq so'rovini yaratadi va ko'radi, boshqanikini ko'rmaydi, tasdiqlay olmaydi ----------
    [Fact]
    public async Task Sales_sees_own_approvals_only_and_cannot_decide()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (s1, _, _) = await AddMember(owner, SystemRoles.Sales);
        var (s2, _, _) = await AddMember(owner, SystemRoles.Sales);
        var mine = await Id(await s1.Post("/api/v1/approvals", new { title = "S1 chegirma", amount = 100 }));
        var other = await Id(await s2.Post("/api/v1/approvals", new { title = "S2 chegirma", amount = 200 }));

        var access = await ApiClient.Json(await s1.Get("/api/v1/org/access"));
        Assert.Equal("own", access.GetProperty("permissions").GetProperty("approvals.read").GetString());
        Assert.False(access.GetProperty("permissions").TryGetProperty("approvals.decide", out _));

        var list = await s1.Get("/api/v1/approvals");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var ids = (await ApiClient.Json(list)).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(mine, ids);
        Assert.DoesNotContain(other, ids);
        Assert.Equal(HttpStatusCode.NotFound, (await s1.Get($"/api/v1/approvals/{other}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s1.Post($"/api/v1/approvals/{mine}/decision", new { status = "Approved" })).StatusCode);

        var all = (await ApiClient.Json(await owner.Get("/api/v1/approvals"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(mine, all); Assert.Contains(other, all);
    }

    // ---------- UAT C5: faqat mijozlarni ko'radigan maxsus rolda bosh sahifa xatosiz, boshqa bo'limlar ma'lumoti chiqmaydi ----------
    [Fact]
    public async Task Dashboard_works_for_custom_role_without_analytics_and_shows_only_permitted_parts()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        await owner.Post("/api/v1/customers", new { name = "Ko'rinadigan mijoz", email = Email() });
        await owner.Post("/api/v1/leads", new { name = "Yashirin lid", email = Email() });
        var rid = await Id(await owner.Post("/api/v1/roles", new { name = "Faqat mijozlar", permissions = new Dictionary<string, string> { ["customers.read"] = "org" } }));
        var (m, _, _) = await AddMember(owner, rid);

        var r = await m.Get("/api/v1/analytics/dashboard-summary");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var d = await ApiClient.Json(r);
        Assert.True(d.GetProperty("customers").GetProperty("count").GetInt32() >= 1);
        foreach (var hidden in new[] { "leads", "deals", "tasksToday", "revenue", "topSellers" })
            Assert.True(!d.TryGetProperty(hidden, out var v) || v.ValueKind == System.Text.Json.JsonValueKind.Null, hidden);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Get("/api/v1/leads")).StatusCode);
    }

    [Fact]
    public async Task Owner_cannot_leave_but_member_can()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (m, _, _) = await AddMember(owner, SystemRoles.Viewer);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post("/api/v1/org/leave")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await m.Post("/api/v1/org/leave")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Get("/api/v1/members")).StatusCode);
    }

    // ---------- audit ----------
    [Fact]
    public async Task Audit_keeps_the_name_of_a_removed_member() // UAT: o'chirilgan a'zo ID bo'lib ko'rinardi
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (member, _, memberId) = await AddMember(owner, SystemRoles.Sales);
        Assert.True((await member.Post("/api/v1/customers", new { name = "A", email = "a@x.uz" })).IsSuccessStatusCode);
        Assert.True((await owner.Delete($"/api/v1/members/{memberId}")).IsSuccessStatusCode);
        var log = await ApiClient.Json(await owner.Get("/api/v1/audit-logs"));
        var row = log.EnumerateArray().First(x => x.GetProperty("action").GetString() == "customer.created");
        Assert.Equal("Member", row.GetProperty("actorName").GetString());
    }

    [Fact]
    public async Task Audit_records_changes_and_detects_tampering()
    {
        var (owner, _, orgId) = await IdentityTests.Onboard(f);
        await owner.Post("/api/v1/roles", new { name = "Audit-rol", permissions = new Dictionary<string, string> { ["members.read"] = "org" } });
        await AddMember(owner, SystemRoles.Sales);
        await owner.Post("/api/v1/teams", new { name = "T", kind = "branch" });

        var log = await ApiClient.Json(await owner.Get("/api/v1/audit-logs"));
        var actions = log.EnumerateArray().Select(x => x.GetProperty("action").GetString()).ToList();
        Assert.Contains("org.created", actions);
        Assert.Contains("role.created", actions);
        Assert.Contains("member.invited", actions);
        Assert.Contains("member.joined", actions);
        Assert.Contains("team.created", actions);
        Assert.True((await ApiClient.Json(await owner.Get("/api/v1/audit-logs/verify"))).GetProperty("intact").GetBoolean());

        // DB darajasida buzish urinishi: trigger to'sadi
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => f.Sql($"update audit_log set action='x' where org_id='{orgId}'"));
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => f.Sql($"delete from audit_log where org_id='{orgId}'"));

        // Superuser trigger'ni o'chirib yozuvni o'zgartirsa ham zanjir buzilishi aniqlanadi
        await f.Sql($"alter table audit_log disable trigger audit_no_change; update audit_log set data='{{\"hacked\":true}}' where org_id='{orgId}' and action='role.created'; alter table audit_log enable trigger audit_no_change;");
        var v = await ApiClient.Json(await owner.Get("/api/v1/audit-logs/verify"));
        Assert.False(v.GetProperty("intact").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, v.GetProperty("firstBrokenId").ValueKind);
    }

    [Fact]
    public async Task Audit_is_per_org_and_requires_permission()
    {
        var (a, _, _) = await IdentityTests.Onboard(f, org: "A");
        var (b, _, _) = await IdentityTests.Onboard(f, org: "B");
        await a.Post("/api/v1/teams", new { name = "Faqat-A", kind = "branch" });
        var logB = await b.Get("/api/v1/audit-logs");
        Assert.DoesNotContain("Faqat-A", await logB.Content.ReadAsStringAsync());
        var (sales, _, _) = await AddMember(a, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Get("/api/v1/audit-logs/verify")).StatusCode);
    }

    [Fact]
    public async Task My_access_reflects_role_and_org()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, _, _) = await AddMember(owner, SystemRoles.Sales);
        var o = await ApiClient.Json(await owner.Get("/api/v1/org/access"));
        Assert.True(o.GetProperty("isOwner").GetBoolean());
        Assert.Equal("org", o.GetProperty("permissions").GetProperty("org.transfer").GetString());
        var s = await ApiClient.Json(await sales.Get("/api/v1/org/access"));
        Assert.False(s.GetProperty("isOwner").GetBoolean());
        Assert.Equal("own", s.GetProperty("permissions").GetProperty("customers.read").GetString());
        Assert.False(s.GetProperty("permissions").TryGetProperty("members.manage", out _));
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Get("/api/v1/org/access")).StatusCode);
    }

    internal static byte[] FromBase32(string v)
    {
        const string A = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>(); int buf = 0, bits = 0;
        foreach (var ch in v) { buf = (buf << 5) | A.IndexOf(ch); bits += 5; if (bits >= 8) { bytes.Add((byte)((buf >> (bits - 8)) & 0xff)); bits -= 8; } }
        return [.. bytes];
    }

    [Fact]
    public async Task Org_mfa_policy_is_enforced_centrally_for_every_session_path()
    {
        var (owner, ownerEmail, orgId) = await IdentityTests.Onboard(f);
        // Owner avval o'zi MFA yoqadi, keyin korxonada majburiy qiladi
        var setup = await ApiClient.Json(await owner.Post("/api/v1/auth/mfa/setup"));
        var secret = FromBase32(setup.GetProperty("secret").GetString()!);
        var step = Crm.Modules.Identity.Totp.CurrentStep(DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await owner.Post("/api/v1/auth/mfa/enable", new { code = Crm.Modules.Identity.Totp.Code(secret, step) })).StatusCode);
        var (member, _, _) = await AddMember(owner, SystemRoles.Sales);          // taklif qabul qilingan paytda MFA hali majburiy emas
        Assert.Equal(HttpStatusCode.OK, (await member.Get("/api/v1/members")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Patch("/api/v1/org/settings", new { mfaRequired = true })).StatusCode);
        // Mavjud sessiya (token orgni biladi) — baribir to'siladi: MFA siyosati endi markaziy
        var blocked = await member.Get("/api/v1/members");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Contains("mfa_enrollment_required", await blocked.Content.ReadAsStringAsync());
        Assert.True((await ApiClient.Json(await member.Get("/api/v1/org/access"))).GetProperty("mfaBlocked").GetBoolean());

        // Yangi taklif qabul qilgan foydalanuvchi: sessiya korxonaga bog'lanmaydi va kirib bo'lmaydi
        var email = Email();
        await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Viewer });
        var fresh = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await fresh.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Yangi", password = IdentityTests.Pw })).StatusCode);
        var me = await ApiClient.Json(await fresh.Get("/api/v1/auth/me"));
        Assert.Equal(JsonValueKind.Null, me.GetProperty("activeOrgId").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await fresh.Get("/api/v1/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fresh.Post("/api/v1/auth/switch-org", new { orgId })).StatusCode);
        _ = ownerEmail;
    }
}

using System.Net;
using System.Text.Json;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Tariflar: yangi korxona sinovda (Biznes), sinov tugasa — Bepul: imkoniyatlar yopiladi, limitlar ishlaydi.</summary>
public class BillingTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }

    async Task Expire(Guid org)
    {
        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
    }

    static async Task AssertPlan(HttpResponseMessage r, string code, string? requiredPlan = null)
    {
        Assert.Equal(HttpStatusCode.PaymentRequired, r.StatusCode);
        var b = await ApiClient.Json(r);
        Assert.Equal(code, b.GetProperty("code").GetString());
        if (requiredPlan is not null) Assert.Equal(requiredPlan, b.GetProperty("requiredPlan").GetString());
    }

    [Fact]
    public async Task New_org_gets_business_trial_and_falls_to_free_when_it_ends()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var b = await J(await o.Get("/api/v1/billing"));
        Assert.Equal("business", b.GetProperty("plan").GetProperty("code").GetString());
        Assert.Equal("trial", b.GetProperty("plan").GetProperty("status").GetString());
        var ends = b.GetProperty("plan").GetProperty("trialEndsAt").GetDateTimeOffset().UtcDateTime;
        Assert.InRange((ends - DateTime.UtcNow).TotalDays, 13.9, 14.1);
        Assert.Equal(1, b.GetProperty("usage").GetProperty("users").GetInt32());
        Assert.Equal(3, b.GetProperty("plans").GetArrayLength());

        // Sinov davrida hammasi ochiq: API kalit yaratiladi va ishlaydi
        var key = (await J(await o.Post("/api/v1/developer/api-keys", new { name = "k", scopes = new[] { "customers.read" } }))).GetProperty("key").GetString()!;
        var api = await ApiClient.Create(f);
        api.Http.DefaultRequestHeaders.Authorization = new("Bearer", key);
        Assert.Equal(HttpStatusCode.OK, (await api.Get("/api/v1/customers")).StatusCode);
        var cid = (await J(await o.Post("/api/v1/customers", new { name = "Mijoz", email = IdentityTests.Email() }))).GetProperty("id").GetGuid();

        await Expire(org);
        b = await J(await o.Get("/api/v1/billing"));
        Assert.Equal("free", b.GetProperty("plan").GetProperty("code").GetString());
        Assert.Equal("expired", b.GetProperty("plan").GetProperty("status").GetString());
        Assert.Equal("business", b.GetProperty("plan").GetProperty("subscribedPlan").GetString());

        await AssertPlan(await api.Get("/api/v1/customers"), "plan_required", "Biznes");                // API kalit to'xtaydi
        await AssertPlan(await o.Post("/api/v1/developer/api-keys", new { name = "k2", scopes = new[] { "customers.read" } }), "plan_required", "Biznes");
        Assert.Equal(HttpStatusCode.OK, (await o.Get("/api/v1/developer/api-keys")).StatusCode);          // ko'rish va bekor qilish ochiq
        await AssertPlan(await o.Post($"/api/v1/ai/customers/{cid}/insight", new { }), "plan_required", "Standart");
        await AssertPlan(await o.Post("/api/v1/roles", new { name = "Maxsus", permissions = new Dictionary<string, string> { ["customers.read"] = "org" } }), "plan_required", "Standart");
        await AssertPlan(await o.Put("/api/v1/integrations/ai_openai", new { enabled = true, config = new { }, secrets = new { apiKey = "sk-test-0000" } }), "plan_required", "Biznes");
        await AssertPlan(await o.Put("/api/v1/stock/policy", new { mode = "external" }), "plan_required", "Biznes");
        await AssertPlan(await o.Post("/api/v1/pipelines", new { name = "Ikkinchi" }), "plan_limit", "Standart");
        Assert.Equal(HttpStatusCode.OK, (await o.Get("/api/v1/customers")).StatusCode);                  // asosiy CRM ishlayveradi
    }

    [Fact]
    public async Task Free_plan_limits_users_and_customers_including_lead_conversion_and_late_invite_acceptance()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        // Sinov davrida yuborilgan taklif
        var late = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email = late, roleId = SystemRoles.Viewer })).StatusCode);
        await Expire(org);

        // Bepul: 3 foydalanuvchi (egasi + kutilayotgan taklif + yana bitta)
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email = IdentityTests.Email(), roleId = SystemRoles.Viewer })).StatusCode);
        await AssertPlan(await o.Post("/api/v1/orgs/current/invites", new { email = IdentityTests.Email(), roleId = SystemRoles.Viewer }), "plan_limit", "Standart");

        // Tarif limiti kamaytirilsa — kech qabul qilingan taklif ham to'xtaydi
        await f.Scalar("update plans set limits = jsonb_set(limits, '{users}', '1') where code = 'free' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        var guest = await ApiClient.Create(f);
        var acc = await guest.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(late), name = "Kech", password = IdentityTests.Pw });
        Assert.Equal(HttpStatusCode.PaymentRequired, acc.StatusCode);

        // Mijozlar limiti (oddiy yaratish va liddan aylantirish)
        await f.Scalar("update plans set limits = jsonb_set(limits, '{customers}', '2') where code = 'free' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        for (var i = 0; i < 2; i++) await J(await o.Post("/api/v1/customers", new { name = $"M{i}", email = IdentityTests.Email() }));
        await AssertPlan(await o.Post("/api/v1/customers", new { name = "M3", email = IdentityTests.Email() }), "plan_limit", "Standart");
        var lead = (await J(await o.Post("/api/v1/leads", new { name = "Lid", email = IdentityTests.Email() }))).GetProperty("id").GetGuid();
        await AssertPlan(await o.Post($"/api/v1/leads/{lead}/convert", new { }), "plan_limit");

        var usage = (await J(await o.Get("/api/v1/billing"))).GetProperty("usage");
        Assert.Equal(2, usage.GetProperty("customers").GetInt32());
        await f.Scalar("update plans set limits = '{\"users\": 3, \"customers\": 500, \"pipelines\": 1}' where code = 'free' returning 1");
    }
}

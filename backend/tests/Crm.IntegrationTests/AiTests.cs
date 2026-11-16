using System.Net;
using Xunit;

namespace Crm.IntegrationTests;

public class AiTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await ApiClient.Json(r)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Score_is_local_and_insight_uses_provider_without_contact_details()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var email = IdentityTests.Email();
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Aloqa Mijoz", email, phone = "+998901234567" }));
        var did = await Id(await o.Post("/api/v1/deals", new { title = "Katta bitim", value = 500, customerId = cid }));
        var score = await ApiClient.Json(await o.Get($"/api/v1/ai/deals/{did}/score"));
        Assert.InRange(score.GetProperty("score").GetInt32(), 1, 99);
        Assert.True(score.GetProperty("factors").GetArrayLength() >= 1);

        await Id(await o.Post("/api/v1/activities", new { entity = "deals", entityId = did, kind = "call", body = "Narx so'radi" }));
        var before = f.Ai.Calls;
        var r = await o.Post($"/api/v1/ai/deals/{did}/insight", new { });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var ins = await ApiClient.Json(r);
        Assert.Equal("Sinov xulosa", ins.GetProperty("summary").GetString());
        Assert.Equal(before + 1, f.Ai.Calls);
        Assert.Contains("Narx so'radi", f.Ai.LastPrompt);
        Assert.DoesNotContain(email, f.Ai.LastPrompt);
        Assert.DoesNotContain("+998901234567", f.Ai.LastPrompt);
        await o.Post($"/api/v1/ai/deals/{did}/insight", new { });
        Assert.Equal(before + 1, f.Ai.Calls); // keshdan
    }

    [Fact]
    public async Task Org_can_disable_ai_provider_errors_are_503_and_other_orgs_get_404()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (o2, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "M", email = IdentityTests.Email() }));
        Assert.Equal(HttpStatusCode.NotFound, (await o2.Post($"/api/v1/ai/customers/{cid}/insight", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Post($"/api/v1/ai/customers/{cid}/insight", new { })).StatusCode);
        Assert.True((await o.Patch("/api/v1/org/settings", new { aiEnabled = false })).IsSuccessStatusCode);
        var off = await o.Post($"/api/v1/ai/customers/{cid}/insight", new { });
        Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
        Assert.Contains("ai_disabled", await off.Content.ReadAsStringAsync());
        Assert.True((await o.Patch("/api/v1/org/settings", new { aiEnabled = true })).IsSuccessStatusCode);
        var cid2 = await Id(await o.Post("/api/v1/customers", new { name = "Yangi", email = IdentityTests.Email() }));
        f.Ai.Fail = true;
        try { Assert.Equal(HttpStatusCode.ServiceUnavailable, (await o.Post($"/api/v1/ai/customers/{cid2}/insight", new { })).StatusCode); }
        finally { f.Ai.Fail = false; }
    }
}

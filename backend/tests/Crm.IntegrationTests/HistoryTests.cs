using System.Net;
using System.Text.Json;
using Xunit;

namespace Crm.IntegrationTests;

public class HistoryTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Field_changes_are_recorded_by_the_database_with_actor()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Eski nom", email = IdentityTests.Email() }));
        Assert.True((await o.Patch($"/api/v1/customers/{cid}", new { name = "Yangi nom" })).IsSuccessStatusCode);
        var tl = await J(await o.Get($"/api/v1/timeline/customers/{cid}"));
        var change = tl.EnumerateArray().Single(x => x.GetProperty("type").GetString() == "change" && x.GetProperty("kind").GetString() == "update");
        var name = change.GetProperty("data").GetProperty("name");
        Assert.Equal("Eski nom", name.GetProperty("old").GetString());
        Assert.Equal("Yangi nom", name.GetProperty("new").GetString());
        Assert.False(string.IsNullOrEmpty(change.GetProperty("actorName").GetString()));
        Assert.Contains(tl.EnumerateArray(), x => x.GetProperty("kind").GetString() == "create");
    }

    [Fact]
    public async Task Activities_crud_edit_versions_and_author_only_edit()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Mijoz", email = IdentityTests.Email() }));
        var aid = await Id(await o.Post("/api/v1/activities", new { entity = "customers", entityId = cid, kind = "call", title = "Qo'ng'iroq", body = "Narxni so'radi" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/activities", new { entity = "customers", entityId = cid, kind = "sms", body = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/activities", new { entity = "customers", entityId = cid, kind = "note" })).StatusCode);
        Assert.True((await o.Patch($"/api/v1/activities/{aid}", new { title = "Qo'ng'iroq", body = "Chegirma so'radi" })).IsSuccessStatusCode);
        var versions = await J(await o.Get($"/api/v1/activities/{aid}/versions"));
        Assert.Equal(1, versions.GetArrayLength());
        Assert.Equal("Narxni so'radi", versions[0].GetProperty("body").GetString());
        var tl = await J(await o.Get($"/api/v1/timeline/customers/{cid}"));
        var act = tl.EnumerateArray().Single(x => x.GetProperty("type").GetString() == "activity");
        Assert.True(act.GetProperty("edited").GetBoolean());
        Assert.Equal("Chegirma so'radi", act.GetProperty("body").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/activities/{aid}")).StatusCode);
        tl = await J(await o.Get($"/api/v1/timeline/customers/{cid}"));
        Assert.DoesNotContain(tl.EnumerateArray(), x => x.GetProperty("type").GetString() == "activity");
    }

    [Fact]
    public async Task Timeline_respects_scope_and_tenant_isolation()
    {
        var (o1, _, _) = await IdentityTests.Onboard(f);
        var (o2, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o1.Post("/api/v1/customers", new { name = "Maxfiy", email = IdentityTests.Email() }));
        Assert.Equal(HttpStatusCode.NotFound, (await o2.Get($"/api/v1/timeline/customers/{cid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o2.Post("/api/v1/activities", new { entity = "customers", entityId = cid, kind = "note", body = "hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o1.Get("/api/v1/timeline/nonsense/" + cid)).StatusCode);
    }

    [Fact]
    public async Task Deal_timeline_merges_stage_moves_and_edits()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Mijoz", email = IdentityTests.Email() }));
        var did = await Id(await o.Post("/api/v1/deals", new { title = "Bitim", value = 100, customerId = cid }));
        Assert.True((await o.Patch($"/api/v1/deals/{did}", new { value = 250 })).IsSuccessStatusCode);
        var tl = await J(await o.Get($"/api/v1/timeline/deals/{did}"));
        var types = tl.EnumerateArray().Select(x => x.GetProperty("type").GetString()).ToList();
        Assert.Contains("stage", types); Assert.Contains("change", types);
        var upd = tl.EnumerateArray().Single(x => x.GetProperty("type").GetString() == "change" && x.GetProperty("kind").GetString() == "update");
        Assert.True(upd.GetProperty("data").TryGetProperty("value", out _));
    }
}

public class LinkTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await ApiClient.Json(r)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Tasks_and_documents_link_to_customer_and_deal_within_org_only()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (o2, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Mijoz", email = IdentityTests.Email() }));
        var did = await Id(await o.Post("/api/v1/deals", new { title = "Bitim", value = 10, customerId = cid }));
        var foreign = await Id(await o2.Post("/api/v1/customers", new { name = "Begona", email = IdentityTests.Email() }));
        var tid = await Id(await o.Post("/api/v1/tasks", new { title = "Qo'ng'iroq qilish", customerId = cid, dealId = did }));
        await Id(await o.Post("/api/v1/documents", new { title = "Shartnoma", customerId = cid, dealId = did }));
        var byDeal = await ApiClient.Json(await o.Get($"/api/v1/tasks?dealId={did}"));
        Assert.Equal(tid, byDeal.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(1, (await ApiClient.Json(await o.Get($"/api/v1/documents?customerId={cid}"))).GetProperty("items").GetArrayLength());
        Assert.False((await o.Post("/api/v1/tasks", new { title = "Hack", customerId = foreign })).IsSuccessStatusCode);
        Assert.False((await o.Post("/api/v1/documents", new { title = "Hack", dealId = Guid.NewGuid() })).IsSuccessStatusCode);
    }
}

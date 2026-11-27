using System.Net;
using System.Text.Json;
using Xunit;

namespace Crm.IntegrationTests;

public class ConvertTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Lead_becomes_customer_and_deal_once()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var lead = await Id(await owner.Post("/api/v1/leads", new { name = "Ali", email = "ali@firma.uz", company = "Firma" }));
        var r = await owner.Post($"/api/v1/leads/{lead}/convert", new { dealTitle = "Birinchi bitim", value = 500, currency = "EUR" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = await J(r);
        var customer = await J(await owner.Get($"/api/v1/customers/{body.GetProperty("customerId").GetGuid()}"));
        Assert.Equal("Ali", customer.GetProperty("name").GetString());
        Assert.Equal("Firma", customer.GetProperty("company").GetString());
        var deal = await J(await owner.Get($"/api/v1/deals/{body.GetProperty("dealId").GetGuid()}"));
        Assert.Equal("EUR", deal.GetProperty("currency").GetString());
        Assert.Equal(500, deal.GetProperty("value").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null, deal.GetProperty("stageId").ValueKind);
        Assert.Equal("Converted", (await J(await owner.Get($"/api/v1/leads/{lead}"))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post($"/api/v1/leads/{lead}/convert", new { })).StatusCode);
    }

    [Fact]
    public async Task Duplicate_customer_email_leaves_lead_untouched_and_other_org_cannot_convert()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (other, _, _) = await IdentityTests.Onboard(f);
        await Id(await owner.Post("/api/v1/customers", new { name = "Bor", email = "bor@firma.uz" }));
        var lead = await Id(await owner.Post("/api/v1/leads", new { name = "Bor", email = "bor@firma.uz" }));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post($"/api/v1/leads/{lead}/convert", new { dealTitle = "x" })).StatusCode);
        Assert.Equal("New", (await J(await owner.Get($"/api/v1/leads/{lead}"))).GetProperty("status").GetString());
        Assert.Empty((await J(await owner.Get("/api/v1/deals"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Post($"/api/v1/leads/{lead}/convert", new { })).StatusCode);
    }
}

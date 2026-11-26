using System.Net;
using System.Text.Json;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class ReportTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static JsonElement Month(JsonElement report, int m) => report.GetProperty("months")[m - 1];

    async Task<ApiClient> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "M", password = IdentityTests.Pw })).StatusCode);
        return c;
    }

    [Fact]
    public async Task Overview_shows_only_data_within_scope_and_tenant()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        Assert.True((await owner.Post("/api/v1/customers", new { name = "A", email = "a@x.uz" })).IsSuccessStatusCode);
        static JsonElement Module(JsonElement o, string key) => o.GetProperty("modules").EnumerateArray().First(x => x.GetProperty("key").GetString() == key);

        var mine = await J(await owner.Get("/api/v1/analytics/overview"));
        Assert.Equal(1, Module(mine, "customers").GetProperty("records").GetInt32());
        Assert.Equal(1, mine.GetProperty("changes30").GetInt32());
        Assert.Equal(1, mine.GetProperty("activeUsers30").GetInt32());
        Assert.Equal(1, mine.GetProperty("people")[0].GetProperty("customers").GetInt32());

        var sales = await AddMember(owner, SystemRoles.Sales);
        var s = await J(await sales.Get("/api/v1/analytics/overview"));
        Assert.Equal(0, Module(s, "customers").GetProperty("records").GetInt32());
        Assert.Equal(0, s.GetProperty("changes30").GetInt32());
        Assert.Equal(0, s.GetProperty("people").GetArrayLength());
        Assert.DoesNotContain(s.GetProperty("modules").EnumerateArray(), x => x.GetProperty("key").GetString() == "employees"); // huquq yo'q

        var (other, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(0, (await J(await other.Get("/api/v1/analytics/overview"))).GetProperty("changes30").GetInt32());
    }

    [Fact]
    public async Task Forecast_weights_open_deals_by_stage_probability()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var month = DateTime.UtcNow.AddHours(5).ToString("yyyy-MM-01");
        Assert.True((await owner.Post("/api/v1/deals", new { title = "Shu oy", value = 1000, expectedClose = month })).IsSuccessStatusCode);
        Assert.True((await owner.Post("/api/v1/deals", new { title = "Sanasiz", value = 500 })).IsSuccessStatusCode);

        var r = await J(await owner.Get("/api/v1/analytics/forecast"));
        var stage = r.GetProperty("stages")[0];
        var p = stage.GetProperty("probability").GetInt32();
        Assert.Equal(2, stage.GetProperty("count").GetInt32());
        Assert.Equal(6, r.GetProperty("months").GetArrayLength());
        Assert.Equal(1000m * p / 100, r.GetProperty("months")[0].GetProperty("weightedDeals").GetDecimal());
        Assert.Equal(1, r.GetProperty("unscheduled").GetProperty("count").GetInt32());
        Assert.Equal(500m * p / 100, r.GetProperty("unscheduled").GetProperty("weighted").GetDecimal());

        var sales = await AddMember(owner, SystemRoles.Sales); // "own": boshqaning bitimi prognozga kirmaydi
        Assert.Equal(0, (await J(await sales.Get("/api/v1/analytics/forecast"))).GetProperty("stages").GetArrayLength());
    }

    [Fact]
    public async Task Currency_is_per_org_any_iso_code_and_visible_to_every_member()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal("USD", (await J(await owner.Get("/api/v1/org/access"))).GetProperty("currency").GetString());
        foreach (var bad in new[] { "usd", "SOMM", "S$", "" })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Patch("/api/v1/org/settings", new { currency = bad })).StatusCode);
        Assert.True((await owner.Patch("/api/v1/org/settings", new { currency = "UZS" })).IsSuccessStatusCode);
        var sales = await AddMember(owner, SystemRoles.Sales);
        Assert.Equal("UZS", (await J(await sales.Get("/api/v1/org/access"))).GetProperty("currency").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Patch("/api/v1/org/settings", new { currency = "EUR" })).StatusCode);
    }

    [Fact]
    public async Task Yearly_report_counts_real_data_by_scope_and_tenant()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var now = DateTime.UtcNow.AddHours(5); // Asia/Tashkent
        var customer = (await J(await owner.Post("/api/v1/customers", new { name = "A", email = "a@x.uz" }))).GetProperty("id").GetGuid();
        var invoice = (await J(await owner.Post("/api/v1/invoices", new { customerId = customer, dueDate = "2030-01-01", items = new[] { new { description = "x", quantity = 2, unitPrice = 150 } } }))).GetProperty("id").GetGuid();
        Assert.True((await owner.Post($"/api/v1/invoices/{invoice}/pay", new { })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Put($"/api/v1/analytics/targets/{now.Year}/{now.Month}", new { amount = 1000 })).StatusCode);

        var r = await J(await owner.Get($"/api/v1/analytics/reports?year={now.Year}"));
        Assert.True(r.GetProperty("canEditTargets").GetBoolean());
        Assert.Equal(12, r.GetProperty("months").GetArrayLength());
        var m = Month(r, now.Month);
        Assert.Equal(300, m.GetProperty("paid").GetDecimal());
        Assert.Equal(1, m.GetProperty("newCustomers").GetInt32());
        Assert.Equal(1000, m.GetProperty("target").GetDecimal());

        var d = await J(await owner.Get("/api/v1/analytics/dashboard-summary"));
        Assert.Equal(300, d.GetProperty("revenue").GetProperty("thisMonth").GetDecimal());
        Assert.Equal(7, d.GetProperty("revenue").GetProperty("months").GetArrayLength());
        Assert.Equal(300, d.GetProperty("revenue").GetProperty("months")[6].GetDecimal()); // oxirgisi — joriy oy
        Assert.Equal(1, d.GetProperty("customerTrend")[5].GetInt32());
        Assert.True((await owner.Post("/api/v1/tasks", new { title = "Bugun", status = "DONE", dueDate = DateTimeOffset.UtcNow.ToString("O") })).IsSuccessStatusCode);
        Assert.True((await owner.Post("/api/v1/tasks", new { title = "Keyin", dueDate = DateTimeOffset.UtcNow.AddDays(10).ToString("O") })).IsSuccessStatusCode);
        d = await J(await owner.Get("/api/v1/analytics/dashboard-summary"));
        Assert.Equal(1, d.GetProperty("tasksToday").GetProperty("total").GetInt32());
        Assert.Equal(1, d.GetProperty("tasksToday").GetProperty("done").GetInt32());
        var deal = (await J(await owner.Post("/api/v1/deals", new { title = "Yutuq", value = 700 }))).GetProperty("id").GetGuid();
        var stages = (await J(await owner.Get("/api/v1/pipelines")))[0].GetProperty("stages");
        var wonStage = stages.EnumerateArray().First(x => x.GetProperty("kind").GetString() == "won").GetProperty("id").GetGuid();
        Assert.True((await owner.Patch($"/api/v1/deals/{deal}/stage", new { stageId = wonStage })).IsSuccessStatusCode);
        var top = (await J(await owner.Get("/api/v1/analytics/dashboard-summary"))).GetProperty("topSellers");
        Assert.Equal(700, top[0].GetProperty("wonValue").GetDecimal());

        // "own" ko'lamidagi sotuvchi: boshqaning summasi va korxona rejasi ko'rinmaydi, rejani o'zgartira olmaydi
        var sales = await AddMember(owner, SystemRoles.Sales);
        var s = Month(await J(await sales.Get($"/api/v1/analytics/reports?year={now.Year}")), now.Month);
        Assert.Equal(0, s.GetProperty("paid").GetDecimal());
        Assert.Equal(JsonValueKind.Null, s.GetProperty("target").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Put($"/api/v1/analytics/targets/{now.Year}/1", new { amount = 1 })).StatusCode);

        var (other, _, _) = await IdentityTests.Onboard(f);
        var o = Month(await J(await other.Get($"/api/v1/analytics/reports?year={now.Year}")), now.Month);
        Assert.Equal(0, o.GetProperty("paid").GetDecimal());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("target").ValueKind);

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Put($"/api/v1/analytics/targets/{now.Year}/13", new { amount = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Put($"/api/v1/analytics/targets/{now.Year}/{now.Month}", new { amount = (decimal?)null })).StatusCode);
        Assert.Equal(JsonValueKind.Null, Month(await J(await owner.Get("/api/v1/analytics/reports")), now.Month).GetProperty("target").ValueKind);
    }
}

using System.Net;
using System.Text.Json;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class CurrencyTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }
    static string Today => DateTime.UtcNow.AddHours(5).ToString("yyyy-MM-dd"); // Asia/Tashkent
    static Task<HttpResponseMessage> Rate(ApiClient c, string currency, decimal rate, string? date = null) =>
        c.Put("/api/v1/currencies/rates", new { currency, date = date ?? Today, rate });
    static async Task<JsonElement> Dash(ApiClient c) => await J(await c.Get("/api/v1/analytics/dashboard-summary"));
    static async Task<string[]> Missing(ApiClient c) =>
        (await J(await c.Get("/api/v1/currencies/rates"))).GetProperty("missing").EnumerateArray().Select(x => x.GetString()!).ToArray();

    [Fact]
    public async Task Records_keep_their_currency_and_totals_are_converted_to_base()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var usd = await J(await owner.Post("/api/v1/deals", new { title = "USD", value = 100 }));
        Assert.Equal("USD", usd.GetProperty("currency").GetString()); // berilmasa asosiy valyuta
        var eur = await J(await owner.Post("/api/v1/deals", new { title = "EUR", value = 200, currency = "EUR" }));
        Assert.Equal("EUR", eur.GetProperty("currency").GetString());
        Assert.Equal(200, eur.GetProperty("value").GetDecimal());

        // Kurs yo'q: EUR summasi jimgina qo'shilmaydi, "missing" da ko'rinadi
        Assert.Equal(100, (await Dash(owner)).GetProperty("deals").GetProperty("openValue").GetDecimal());
        Assert.Equal(["EUR"], await Missing(owner));

        Assert.Equal(HttpStatusCode.NoContent, (await Rate(owner, "EUR", 1.1m)).StatusCode);
        Assert.Equal(320, (await Dash(owner)).GetProperty("deals").GetProperty("openValue").GetDecimal());
        Assert.Empty(await Missing(owner));
        var kanban = await J(await owner.Get("/api/v1/deals/kanban"));
        Assert.Equal(320, kanban.GetProperty("stages")[0].GetProperty("total").GetDecimal());
        var funnel = await J(await owner.Get("/api/v1/analytics/funnel"));
        Assert.Equal(320, funnel.GetProperty("totals").GetProperty("openValue").GetDecimal());

        // Asosiy valyuta almashsa yozuvlar o'zgarmaydi; kurs teskari juftlikdan olinadi (1 USD = 1/1.1 EUR)
        Assert.True((await owner.Patch("/api/v1/org/settings", new { currency = "EUR" })).IsSuccessStatusCode);
        Assert.Equal(290.91m, (await Dash(owner)).GetProperty("deals").GetProperty("openValue").GetDecimal());
        var again = await J(await owner.Get($"/api/v1/deals/{usd.GetProperty("id").GetGuid()}"));
        Assert.Equal("USD", again.GetProperty("currency").GetString());
        Assert.Equal(100, again.GetProperty("value").GetDecimal());
    }

    [Fact]
    public async Task Rate_in_force_on_payment_day_is_used_and_rounding_follows_currency()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var customer = await Id(await owner.Post("/api/v1/customers", new { name = "A", email = "a@x.uz" }));
        // 3 kasr xonali (KWD) va kasrsiz (JPY) valyutalar
        var kwd = await Id(await owner.Post("/api/v1/invoices", new { customerId = customer, dueDate = "2030-01-01", currency = "KWD", items = new[] { new { description = "x", quantity = 3, unitPrice = 1.2345m } } }));
        Assert.Equal(3.705m, (await J(await owner.Get($"/api/v1/invoices/{kwd}"))).GetProperty("amount").GetDecimal()); // 1.235 * 3
        var jpy = await J(await owner.Post("/api/v1/deals", new { title = "JPY", value = 1000.6m, currency = "JPY" }));
        Assert.Equal(1001, jpy.GetProperty("value").GetDecimal());

        var past = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-dd");
        var future = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd");
        await Rate(owner, "KWD", 3m, past);
        await Rate(owner, "KWD", 9m, future); // kelajakdagi kurs bugungi to'lovga ta'sir qilmaydi
        Assert.True((await owner.Post($"/api/v1/invoices/{kwd}/pay", new { })).IsSuccessStatusCode);
        Assert.Equal(11.12m, (await Dash(owner)).GetProperty("invoices").GetProperty("paid").GetDecimal()); // 3.705*3 → USD 2 xona
        var finance = await J(await owner.Get("/api/v1/analytics/finance"));
        Assert.Equal(11.12m, finance.GetProperty("totalRevenue").GetDecimal());
    }

    [Fact]
    public async Task Product_price_is_converted_into_invoice_currency_or_rejected_without_rate()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var customer = await Id(await owner.Post("/api/v1/customers", new { name = "A", email = "a@x.uz" }));
        var product = await Id(await owner.Post("/api/v1/products", new { name = "P", sku = "P1", category = "c", price = 10, cost = 4, stock = 5, currency = "EUR" }));
        object Invoice() => new { customerId = customer, dueDate = "2030-01-01", currency = "UZS", items = new[] { new { productId = product, quantity = 1 } } };

        var no = await owner.Post("/api/v1/invoices", Invoice());
        Assert.Equal(HttpStatusCode.BadRequest, no.StatusCode);
        Assert.Equal("missing_rate", (await J(no)).GetProperty("code").GetString());

        // To'g'ridan-to'g'ri EUR→UZS yo'q: asosiy valyuta (USD) orqali
        await Rate(owner, "EUR", 1.2m);
        await Rate(owner, "UZS", 0.0001m);
        var id = await Id(await owner.Post("/api/v1/invoices", Invoice()));
        Assert.Equal(120_000, (await J(await owner.Get($"/api/v1/invoices/{id}"))).GetProperty("amount").GetDecimal());
        Assert.Equal(24m, (await J(await owner.Get("/api/v1/analytics/finance"))).GetProperty("inventoryValuation").GetDecimal()); // 4*5 EUR
    }

    [Fact]
    public async Task Rates_are_validated_permissioned_and_isolated_per_tenant()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await Rate(owner, "USD", 2)).StatusCode); // asosiyning o'zi
        Assert.Equal(HttpStatusCode.BadRequest, (await Rate(owner, "eur", 2)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Rate(owner, "EUR", 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/deals", new { title = "x", currency = "dollar" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/deals", new { title = "x", currency = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Rate(owner, "EUR", 1.1m)).StatusCode);

        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales })).StatusCode);
        var sales = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await sales.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "M", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(1, (await J(await sales.Get("/api/v1/currencies/rates"))).GetProperty("rates").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await Rate(sales, "EUR", 5)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Delete($"/api/v1/currencies/rates/EUR/{Today}")).StatusCode);

        var (other, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(0, (await J(await other.Get("/api/v1/currencies/rates"))).GetProperty("rates").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Delete($"/api/v1/currencies/rates/EUR/{Today}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Delete($"/api/v1/currencies/rates/EUR/{Today}")).StatusCode);
    }
}

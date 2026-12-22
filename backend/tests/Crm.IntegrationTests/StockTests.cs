using System.Net;
using System.Text.Json;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Ombor rejimlari: crm (faktura qoldiqni ko'chiradi), external (tashqi tizim), off; siyosat nusxasi va tarix.</summary>
public class StockTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }
    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();

    static async Task<(ApiClient o, Guid customer)> Org(DbApiFactory f)
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var customer = await Id(await o.Post("/api/v1/customers", new { name = "Ombor mijoz", email = IdentityTests.Email() }));
        return (o, customer);
    }
    static async Task<Guid> Product(ApiClient o, decimal stock, string? sku = null) =>
        await Id(await o.Post("/api/v1/products", new { name = "Sement", sku = sku ?? "S-" + Guid.NewGuid().ToString("N")[..8], category = "Qurilish", price = 10, stock }));
    static Task<HttpResponseMessage> Invoice(ApiClient o, Guid customer, Guid product, decimal qty) =>
        o.Post("/api/v1/invoices", new { customerId = customer, dueDate = "2030-01-01", items = new[] { new { productId = product, quantity = qty } } });
    static async Task<decimal> Stock(ApiClient o, Guid product) => (await J(await o.Get($"/api/v1/products/{product}"))).GetProperty("stock").GetDecimal();
    static async Task<JsonElement[]> Moves(ApiClient o, Guid product) => [.. (await J(await o.Get($"/api/v1/products/{product}/stock-movements"))).EnumerateArray()];

    [Fact]
    public async Task New_org_tracks_stock_in_crm_blocks_negative_and_restores_on_cancel()
    {
        var (o, customer) = await Org(f);
        var pol = await J(await o.Get("/api/v1/stock/policy"));
        Assert.Equal("crm", pol.GetProperty("current").GetProperty("mode").GetString());
        Assert.Equal("issue", pol.GetProperty("current").GetProperty("trigger").GetString());
        Assert.False(pol.GetProperty("current").GetProperty("allowNegative").GetBoolean());

        var p = await Product(o, 10);
        var inv = await Id(await Invoice(o, customer, p, 2.5m));
        Assert.Equal(7.5m, await Stock(o, p));

        var tooMuch = await Invoice(o, customer, p, 8);
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        var body = await tooMuch.Content.ReadAsStringAsync();
        Assert.Contains("insufficient_stock", body);
        Assert.Contains("Sement", body);
        Assert.Contains("7.5", body);
        Assert.Equal(7.5m, await Stock(o, p));
        Assert.Equal(1L, await f.Scalar($"select count(*) from invoices where customer_id='{customer}'")); // faktura yaratilmadi

        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/invoices/{inv}")).StatusCode);
        Assert.Equal(10m, await Stock(o, p));

        Assert.True((await o.Patch($"/api/v1/products/{p}", new { stock = 12 })).IsSuccessStatusCode);
        var moves = await Moves(o, p);
        Assert.Equal(["adjustment", "invoice_cancel", "invoice", "initial"], moves.Select(m => m.GetProperty("reason").GetString()!).ToArray());
        Assert.Equal([2m, 2.5m, -2.5m, 10m], moves.Select(m => m.GetProperty("delta").GetDecimal()).ToArray());
        Assert.Equal(12m, moves[0].GetProperty("balance").GetDecimal());
        Assert.Equal(inv, moves[1].GetProperty("refId").GetGuid());
    }

    [Fact]
    public async Task Cancelling_an_issued_invoice_returns_stock_once()
    {
        var (o, customer) = await Org(f);
        var p = await Product(o, 10);
        var inv = await Id(await Invoice(o, customer, p, 4));
        Assert.Equal(6m, await Stock(o, p));
        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{inv}/cancel", new { })).StatusCode);
        Assert.Equal(10m, await Stock(o, p));
        Assert.Equal("invoice_cancel", (await Moves(o, p))[0].GetProperty("reason").GetString());
        // Keyin o'chirilsa qoldiq ikkinchi marta qaytmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/invoices/{inv}")).StatusCode);
        Assert.Equal(10m, await Stock(o, p));
    }

    [Fact]
    public async Task Service_products_skip_stock_checks_and_movements()
    {
        var (o, customer) = await Org(f);
        var svc = await Id(await o.Post("/api/v1/products", new { name = "Yetkazib berish", sku = "SV-" + Guid.NewGuid().ToString("N")[..8], category = "Xizmat", price = 50, kind = "service" }));
        Assert.Equal("service", (await J(await o.Get($"/api/v1/products/{svc}"))).GetProperty("kind").GetString());
        var goods = await Product(o, 3);
        Assert.Equal("goods", (await J(await o.Get($"/api/v1/products/{goods}"))).GetProperty("kind").GetString());

        // Xizmat qoldig'i 0 bo'lsa ham faktura o'tadi; tovar odatdagidek kamayadi
        var inv = await Id(await o.Post("/api/v1/invoices", new
        {
            customerId = customer,
            dueDate = "2030-01-01",
            items = new object[] { new { productId = svc, quantity = 5 }, new { productId = goods, quantity = 2 } }
        }));
        Assert.Equal(0m, await Stock(o, svc));
        Assert.Equal(1m, await Stock(o, goods));
        Assert.Empty(await Moves(o, svc));

        // Tovar yetmasa — xizmat bo'lgani uchun emas, tovar uchun rad etiladi
        var tooMuch = await o.Post("/api/v1/invoices", new
        {
            customerId = customer,
            dueDate = "2030-01-01",
            items = new object[] { new { productId = svc, quantity = 1 }, new { productId = goods, quantity = 2 } }
        });
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Contains("Sement", await tooMuch.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/invoices/{inv}")).StatusCode);
        Assert.Equal(0m, await Stock(o, svc));
        Assert.Equal(3m, await Stock(o, goods));
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/products/{svc}", new { kind = "rent" })).StatusCode);
    }

    [Fact]
    public async Task Payment_trigger_uses_the_policy_snapshot_of_each_invoice()
    {
        var (o, customer) = await Org(f);
        await J(await o.Put("/api/v1/stock/policy", new { mode = "crm", trigger = "payment", allowNegative = false }));
        var p = await Product(o, 5);

        var a = await Id(await Invoice(o, customer, p, 3)); // to'langanda kamayadi
        Assert.Equal(5m, await Stock(o, p));
        var big = await Id(await Invoice(o, customer, p, 9)); // yaratish mumkin, to'lash — yo'q
        Assert.Equal(2, (await J(await o.Get("/api/v1/stock/policy"))).GetProperty("pendingPaymentInvoices").GetInt32());

        // Rejim almashadi: yangi fakturalar chiqarilganda kamaytiradi, manfiyga ruxsat beriladi
        await J(await o.Put("/api/v1/stock/policy", new { mode = "crm", trigger = "issue", allowNegative = true }));
        var b = await Id(await Invoice(o, customer, p, 1));
        Assert.Equal(4m, await Stock(o, p));

        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{a}/pay", new { })).StatusCode);
        Assert.Equal(1m, await Stock(o, p));
        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{b}/pay", new { })).StatusCode);
        Assert.Equal(1m, await Stock(o, p)); // ikki marta kamaymaydi

        // Eski faktura o'z nusxasidagi "manfiyga ruxsat yo'q" bo'yicha ishlaydi
        var pay = await o.Post($"/api/v1/invoices/{big}/pay", new { });
        Assert.Equal(HttpStatusCode.Conflict, pay.StatusCode);
        Assert.Contains("insufficient_stock", await pay.Content.ReadAsStringAsync());
        Assert.Equal("Unpaid", (string?)await f.Scalar($"select status from invoices where id='{big}'")!);

        // Yangi siyosatda manfiyga ruxsat bor
        var c = await Id(await Invoice(o, customer, p, 4));
        Assert.Equal(-3m, await Stock(o, p));
        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{c}/pay", new { })).StatusCode);
        Assert.Equal(-3m, await Stock(o, p));

        var history = (await J(await o.Get("/api/v1/stock/policy"))).GetProperty("history");
        Assert.Equal(2, history.GetArrayLength());
    }

    [Fact]
    public async Task External_mode_takes_stock_only_from_sync_and_off_mode_ignores_invoices()
    {
        var (o, customer) = await Org(f);
        var sku = "EXT-" + Guid.NewGuid().ToString("N")[..8];
        var p = await Product(o, 3, sku);

        var early = await o.Post("/api/v1/stock/sync", new { items = new[] { new { sku, stock = 50 } } });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode); // crm rejimida tashqi qoldiq qabul qilinmaydi

        await J(await o.Put("/api/v1/stock/policy", new { mode = "external" }));
        var manual = await o.Patch($"/api/v1/products/{p}", new { stock = 99 });
        Assert.Equal(HttpStatusCode.BadRequest, manual.StatusCode);
        Assert.Contains("tashqi ombor", await manual.Content.ReadAsStringAsync());

        var sync = await J(await o.Post("/api/v1/stock/sync", new { items = new object[] { new { sku, stock = 40.5m }, new { sku = "YOQ-SKU", stock = 1m } } }));
        Assert.Equal(1, sync.GetProperty("updated").GetInt32());
        Assert.Equal("YOQ-SKU", sync.GetProperty("notFound")[0].GetString());
        Assert.Equal(40.5m, await Stock(o, p));

        await Id(await Invoice(o, customer, p, 100)); // tashqi rejimda faktura qoldiqqa tegmaydi va bloklamaydi
        Assert.Equal(40.5m, await Stock(o, p));
        Assert.Equal("external_sync", (await Moves(o, p))[0].GetProperty("reason").GetString());

        await J(await o.Put("/api/v1/stock/policy", new { mode = "off" }));
        await Id(await Invoice(o, customer, p, 100));
        Assert.Equal(40.5m, await Stock(o, p));
        Assert.True((await o.Patch($"/api/v1/products/{p}", new { stock = 7 })).IsSuccessStatusCode);

        // Boshqa korxona harakatlarni ko'rmaydi
        var (o2, _) = await Org(f);
        Assert.Empty(await Moves(o2, p));
    }

    [Fact]
    public async Task Policy_can_be_scheduled_but_not_backdated()
    {
        var (o, _) = await Org(f);
        var past = await o.Put("/api/v1/stock/policy", new { mode = "off", effectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        var bad = await o.Put("/api/v1/stock/policy", new { mode = "warehouse" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var pol = await J(await o.Put("/api/v1/stock/policy", new { mode = "external", effectiveFrom = DateTimeOffset.UtcNow.AddDays(3) }));
        Assert.Equal("crm", pol.GetProperty("current").GetProperty("mode").GetString());
        Assert.Equal("external", pol.GetProperty("scheduled")[0].GetProperty("mode").GetString());
    }
}

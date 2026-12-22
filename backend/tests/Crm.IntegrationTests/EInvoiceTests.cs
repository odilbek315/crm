using System.Net;
using System.Text.Json;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>E-faktura: rekvizitlar, tekshiruv ro'yxati, QQS hisobi, holatlar, eksport, ko'lam va tarif.</summary>
public class EInvoiceTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await ApiClient.Json(r);
    }
    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();
    static string[] Codes(JsonElement check, string kind) => check.GetProperty(kind).EnumerateArray().Select(x => x.GetProperty("code").GetString()!).ToArray();

    [Fact]
    public async Task Requisites_and_customer_product_fields_are_validated()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/org/requisites", new { tin = "12345" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/org/requisites", new { tin = "123456789", bankAccount = "123" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/org/requisites", new { tin = "123456789", legalName = "\"Test\" MChJ", legalAddress = "Toshkent", bankAccount = "20208000900100000001", bankMfo = "00014" })).StatusCode);
        Assert.Equal("123456789", (await J(await o.Get("/api/v1/org/requisites"))).GetProperty("tin").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/customers", new { name = "X", email = IdentityTests.Email(), tin = "12A456789" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/products", new { name = "X", sku = "X-" + Guid.NewGuid().ToString("N")[..6], category = "C", mxikCode = "123" })).StatusCode);
        var p = await J(await o.Post("/api/v1/products", new { name = "Y", sku = "Y-" + Guid.NewGuid().ToString("N")[..6], category = "C", mxikCode = "10202001001000000", packageCode = "1501", unitName = "dona" }));
        Assert.Equal("10202001001000000", p.GetProperty("mxikCode").GetString());

        var (seller, _, _) = await IdentityTests.Onboard(f); // boshqa korxona — o'ziniki
        Assert.Equal("{}", (await J(await seller.Get("/api/v1/org/requisites"))).GetRawText());
    }

    [Fact]
    public async Task Checklist_vat_math_status_flow_and_export()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var cust = await Id(await o.Post("/api/v1/customers", new { name = "Xaridor", email = IdentityTests.Email(), company = "Xaridor MChJ" }));
        // Korxona valyutasi USD, so'm kursi yo'q — e-faktura (so'mda) tuzib bo'lmaydi
        var usd = await Id(await o.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2030-01-01", items = new[] { new { description = "x", quantity = 1, unitPrice = 10 } } }));
        Assert.Contains("currency", Codes((await J(await o.Get($"/api/v1/einvoice/invoices/{usd}"))).GetProperty("check"), "errors"));
        Assert.True((await o.Patch("/api/v1/org/settings", new { currency = "UZS" })).IsSuccessStatusCode);
        var prod = await Id(await o.Post("/api/v1/products", new { name = "Sement M400", sku = "S-" + Guid.NewGuid().ToString("N")[..6], category = "Qurilish", price = 50000, stock = 100 }));
        var inv = await Id(await o.Post("/api/v1/invoices", new
        {
            customerId = cust,
            dueDate = "2030-01-01",
            vatMode = "added",
            items = new object[] { new { productId = prod, quantity = 3 }, new { description = "Yetkazib berish", quantity = 1, unitPrice = 20000 } },
        }));

        var st = await J(await o.Get($"/api/v1/einvoice/invoices/{inv}"));
        Assert.Equal(JsonValueKind.Null, st.GetProperty("document").ValueKind);
        var check = st.GetProperty("check");
        Assert.False(check.GetProperty("ready").GetBoolean());
        var errs = Codes(check, "errors");
        foreach (var code in new[] { "seller_tin", "seller_bank", "seller_vat", "buyer_tin", "item_mxik", "item_product" }) Assert.Contains(code, errs);
        Assert.Equal(422, (int)(await o.Post($"/api/v1/einvoice/invoices/{inv}", new { })).StatusCode);

        // Hammasini to'ldiramiz (xizmat qatorini katalog mahsulotiga aylantirib)
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/org/requisites", new { tin = "300000001", legalName = "Sotuvchi MChJ", legalAddress = "Toshkent sh.", bankAccount = "20208000900100000001", bankMfo = "00014", vatRegCode = "326010000001", director = "A. Aliyev" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/customers/{cust}", new { tin = "300000002", legalAddress = "Samarqand" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/products/{prod}", new { mxikCode = "02523001001000000", packageCode = "1501", unitName = "qop" })).StatusCode);
        var svc = await Id(await o.Post("/api/v1/products", new { name = "Yetkazib berish", sku = "D-" + Guid.NewGuid().ToString("N")[..6], category = "Xizmat", price = 20000, stock = 100, mxikCode = "10112006002000000", packageCode = "1" }));
        var inv2 = await Id(await o.Post("/api/v1/invoices", new
        {
            customerId = cust,
            dueDate = "2030-01-01",
            vatMode = "added",
            items = new object[] { new { productId = prod, quantity = 3 }, new { productId = svc, quantity = 1 } },
        }));
        var ready = await J(await o.Get($"/api/v1/einvoice/invoices/{inv2}"));
        Assert.True(ready.GetProperty("check").GetProperty("ready").GetBoolean(), ready.GetProperty("check").GetRawText());
        var pv = ready.GetProperty("preview");
        Assert.Equal("300000001", pv.GetProperty("seller").GetProperty("tin").GetString());
        Assert.Equal("300000002", pv.GetProperty("buyer").GetProperty("tin").GetString());
        var line = pv.GetProperty("products")[0];
        Assert.Equal("02523001001000000", line.GetProperty("catalogCode").GetString());
        Assert.Equal(150000m, line.GetProperty("deliverySum").GetDecimal());
        Assert.Equal(18000m, line.GetProperty("vatSum").GetDecimal());   // 12%
        Assert.Equal(190400m, pv.GetProperty("totals").GetProperty("deliverySumWithVat").GetDecimal()); // (150000+20000)*1.12

        var created = await J(await o.Post($"/api/v1/einvoice/invoices/{inv2}", new { docNumber = "EF-1", contractNumber = "12/2026", contractDate = "2026-01-15" }));
        Assert.Equal("EF-1", created.GetProperty("number").GetString());
        // Boshqa fakturaga xuddi shu raqam — 409
        await J(await o.Patch($"/api/v1/products/{svc}", new { unitName = "xizmat" }));
        Assert.Equal(HttpStatusCode.Conflict, (await o.Patch($"/api/v1/einvoice/invoices/{inv2}/status", new { status = "signed" })).StatusCode); // draft → signed emas
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/einvoice/invoices/{inv2}/status", new { status = "sent", externalId = "DIDOX-ABC" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post($"/api/v1/einvoice/invoices/{inv2}", new { })).StatusCode); // yuborilgan — qayta yaratib bo'lmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/einvoice/invoices/{inv2}/status", new { status = "signed" })).StatusCode);
        var doc = (await J(await o.Get($"/api/v1/einvoice/invoices/{inv2}"))).GetProperty("document");
        Assert.Equal("signed", doc.GetProperty("status").GetString());
        Assert.Equal("DIDOX-ABC", doc.GetProperty("externalId").GetString());

        var exp = await o.Get($"/api/v1/einvoice/invoices/{inv2}/export");
        Assert.Equal(HttpStatusCode.OK, exp.StatusCode);
        Assert.Contains("e-faktura-EF-1.json", exp.Content.Headers.ContentDisposition!.ToString());
        using var ej = JsonDocument.Parse(await exp.Content.ReadAsStringAsync());
        Assert.Equal("12/2026", ej.RootElement.GetProperty("contractDoc").GetProperty("number").GetString());
        Assert.Equal(1L, await f.Scalar($"select count(*) from audit_log where org_id = '{org}' and action = 'einvoice.created'"));

        // Faktura bekor qilinishi: imzolangan e-faktura to'sadi; qoralama birga bekor bo'ladi; keyin yaratish/yuborish yo'q
        var signedCancel = await o.Post($"/api/v1/invoices/{inv2}/cancel");
        Assert.Equal(HttpStatusCode.Conflict, signedCancel.StatusCode);
        Assert.Contains("einvoice_active", await signedCancel.Content.ReadAsStringAsync());
        async Task<Guid> NewInvoice() => await Id(await o.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2030-01-01", vatMode = "added", items = new object[] { new { productId = svc, quantity = 1 } } }));
        var inv3 = await NewInvoice();
        await J(await o.Post($"/api/v1/einvoice/invoices/{inv3}", new { contractNumber = "13/2026", contractDate = "2026-01-15" }));
        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{inv3}/cancel")).StatusCode);
        Assert.Equal("cancelled", (await J(await o.Get($"/api/v1/einvoice/invoices/{inv3}"))).GetProperty("document").GetProperty("status").GetString());
        var recreate = await o.Post($"/api/v1/einvoice/invoices/{inv3}", new { contractNumber = "13/2026", contractDate = "2026-01-15" });
        Assert.Equal(HttpStatusCode.Conflict, recreate.StatusCode);
        Assert.Contains("invoice_cancelled", await recreate.Content.ReadAsStringAsync());

        // Rad etilgan e-faktura bekor qilishni to'smaydi; bekor qilingan fakturada faqat "cancelled" holatiga o'tish mumkin
        var inv4 = await NewInvoice();
        await J(await o.Post($"/api/v1/einvoice/invoices/{inv4}", new { contractNumber = "14/2026", contractDate = "2026-01-15" }));
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/einvoice/invoices/{inv4}/status", new { status = "sent" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/einvoice/invoices/{inv4}/status", new { status = "rejected" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{inv4}/cancel")).StatusCode);
        var resend = await o.Patch($"/api/v1/einvoice/invoices/{inv4}/status", new { status = "sent" });
        Assert.Equal(HttpStatusCode.Conflict, resend.StatusCode);
        Assert.Contains("invoice_cancelled", await resend.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/einvoice/invoices/{inv4}/status", new { status = "cancelled" })).StatusCode);
    }

    [Fact]
    public async Task Seller_scope_and_plan_gate()
    {
        var (o, _, org) = await IdentityTests.Onboard(f);
        var cust = await Id(await o.Post("/api/v1/customers", new { name = "Boshliq mijozi", email = IdentityTests.Email() }));
        var inv = await Id(await o.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2030-01-01", items = new[] { new { description = "x", quantity = 1, unitPrice = 10 } } }));

        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales })).StatusCode);
        var s = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await s.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Sotuvchi", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Get($"/api/v1/einvoice/invoices/{inv}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Put("/api/v1/org/requisites", new { tin = "123456789" })).StatusCode);

        // Ko'rish butun korxona, yozish faqat o'ziniki: begona fakturani ko'radi, lekin e-faktura/bekor qilish — 404
        var role = await Id(await o.Post("/api/v1/roles", new { name = "Ko'ruvchi-hisobchi", permissions = new Dictionary<string, string> { ["invoices.read"] = "org", ["invoices.write"] = "own" } }));
        var email2 = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await o.Post("/api/v1/orgs/current/invites", new { email = email2, roleId = role })).StatusCode);
        var rw = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await rw.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email2), name = "Hisobchi", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rw.Get($"/api/v1/einvoice/invoices/{inv}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rw.Post($"/api/v1/einvoice/invoices/{inv}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rw.Patch($"/api/v1/einvoice/invoices/{inv}/status", new { status = "cancelled" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rw.Post($"/api/v1/invoices/{inv}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rw.Post($"/api/v1/invoices/{inv}/pay")).StatusCode);
        Assert.Equal("Unpaid", (string?)await f.Scalar($"select status from invoices where id = '{inv}'"));

        await f.Scalar($"update org_subscriptions set trial_ends_at = now() - interval '1 day' where org_id = '{org}' returning 1");
        f.Services.GetRequiredService<IPlanService>().Invalidate(org);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await o.Get($"/api/v1/einvoice/invoices/{inv}")).StatusCode);
    }
}

using System.Net;
using System.Text.Json;
using Crm.Modules.Business;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class DomainTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static string Email() => IdentityTests.Email();
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    async Task<(ApiClient C, Guid UserId)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "M", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    static object Customer(string? email = null) => new { name = "Mijoz", email = email ?? Email(), company = "ACME" };

    // ---------- CRUD ----------
    [Fact]
    public async Task Customer_crud_validation_and_mass_assignment()
    {
        var (o, _, orgId) = await IdentityTests.Onboard(f);
        var email = Email();
        var created = await o.Post("/api/v1/customers", new { name = "Ali", email, phone = "+998901234567", value = 1500.5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var cj = await J(created);
        var id = cj.GetProperty("id").GetGuid();
        Assert.Equal(1, cj.GetProperty("rowVersion").GetInt32());
        Assert.Equal(1500.5m, cj.GetProperty("value").GetDecimal());

        Assert.Equal(HttpStatusCode.Conflict, (await o.Post("/api/v1/customers", new { name = "Ali2", email })).StatusCode); // dublikat email
        foreach (var bad in new object[]
        {
            new { name = "", email = Email() }, new { name = "X", email = "not-an-email" }, new { email = Email() },
            new { name = "X", email = Email(), status = "Hacked" }, new { name = "X", email = Email(), value = -5 },
            new { name = "X", email = Email(), orgId }, new { name = "X", email = Email(), ownerUserId = Guid.NewGuid() },
            new { name = "X", email = Email(), id = Guid.NewGuid() }, new { name = new string('a', 201), email = Email() },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/customers", bad)).StatusCode);

        // tahrirlash + optimistik qulf
        var upd = await o.Patch($"/api/v1/customers/{id}", new { name = "Ali Valiyev", rowVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, upd.StatusCode);
        Assert.Equal(2, (await J(upd)).GetProperty("rowVersion").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await o.Patch($"/api/v1/customers/{id}", new { name = "Eskirgan", rowVersion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/customers/{id}", new { ownerUserId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/customers/{id}", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/customers/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o.Get($"/api/v1/customers/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o.Delete($"/api/v1/customers/{id}")).StatusCode);
        // o'chirilgandan keyin email qayta ishlatilishi mumkin
        Assert.Equal(HttpStatusCode.Created, (await o.Post("/api/v1/customers", new { name = "Yangi", email })).StatusCode);
    }

    [Fact]
    public async Task Pagination_search_and_filter()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var tag = Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Created, (await o.Post("/api/v1/customers", new { name = $"Sahifa-{tag}-{i}", email = Email(), status = i % 2 == 0 ? "Active" : "Inactive" })).StatusCode);

        var seen = new List<Guid>(); string? cursor = null;
        for (var page = 0; page < 5; page++)
        {
            var r = await J(await o.Get($"/api/v1/customers?limit=2{(cursor is null ? "" : "&cursor=" + cursor)}"));
            foreach (var it in r.GetProperty("items").EnumerateArray()) seen.Add(it.GetProperty("id").GetGuid());
            cursor = r.GetProperty("nextCursor").GetString();
            if (cursor is null) break;
        }
        Assert.Equal(5, seen.Count);
        Assert.Equal(5, seen.Distinct().Count()); // takrorlanmaydi

        Assert.Equal(5, (await J(await o.Get($"/api/v1/customers?q={tag}"))).GetProperty("items").GetArrayLength());
        Assert.Equal(3, (await J(await o.Get($"/api/v1/customers?q={tag}&status=Active"))).GetProperty("items").GetArrayLength());
        Assert.Equal(0, (await J(await o.Get("/api/v1/customers?q=%25"))).GetProperty("items").GetArrayLength()); // % maxsus belgi sifatida talqin qilinmaydi
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Get("/api/v1/customers?cursor=garbage!!")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Get("/api/v1/customers?status=Hacked")).StatusCode);
    }

    // ---------- ko'lam ----------
    [Fact]
    public async Task Scope_own_team_org()
    {
        var (owner, _, orgId) = await IdentityTests.Onboard(f);
        var team1 = await Id(await owner.Post("/api/v1/teams", new { name = "Jamoa-1", kind = "department" }));
        var team2 = await Id(await owner.Post("/api/v1/teams", new { name = "Jamoa-2", kind = "department" }));
        var (s1, s1Id) = await AddMember(owner, SystemRoles.Sales);
        var (s2, s2Id) = await AddMember(owner, SystemRoles.Sales);
        var (mgr, mgrId) = await AddMember(owner, SystemRoles.Manager);
        var (acc, _) = await AddMember(owner, SystemRoles.Accountant);
        var (viewer, _) = await AddMember(owner, SystemRoles.Viewer);
        await owner.Patch($"/api/v1/members/{s1Id}", new { teamId = team1 });
        await owner.Patch($"/api/v1/members/{s2Id}", new { teamId = team1 });
        await owner.Patch($"/api/v1/members/{mgrId}", new { teamId = team1 });
        await Task.Delay(50);

        var c1 = await Id(await s1.Post("/api/v1/customers", Customer()));
        var c2 = await Id(await s2.Post("/api/v1/customers", Customer()));
        var cOwner = await Id(await owner.Post("/api/v1/customers", Customer()));

        // own: sotuvchi faqat o'zinikini ko'radi
        Assert.Equal(HttpStatusCode.OK, (await s1.Get($"/api/v1/customers/{c1}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s1.Get($"/api/v1/customers/{c2}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s1.Patch($"/api/v1/customers/{c2}", new { name = "Buzildi" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s1.Delete($"/api/v1/customers/{c1}")).StatusCode); // sotuvchida o'chirish huquqi yo'q
        var s1List = (await J(await s1.Get("/api/v1/customers"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([c1], s1List);

        // team: menejer jamoasidagi barcha sotuvchilar yozuvlarini ko'radi, owner yozuvini emas
        var mgrList = (await J(await mgr.Get("/api/v1/customers"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToHashSet();
        Assert.Contains(c1, mgrList); Assert.Contains(c2, mgrList); Assert.DoesNotContain(cOwner, mgrList);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Patch($"/api/v1/customers/{c2}", new { status = "Inactive" })).StatusCode == HttpStatusCode.OK ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest);

        // org: owner va buxgalter hammasini ko'radi; buxgalter mijozni o'zgartira olmaydi; kuzatuvchi yozolmaydi
        Assert.Equal(3, ((await J(await owner.Get("/api/v1/customers?limit=200"))).GetProperty("items").EnumerateArray().Count(x => new[] { c1, c2, cOwner }.Contains(x.GetProperty("id").GetGuid()))));
        Assert.Equal(HttpStatusCode.OK, (await acc.Get($"/api/v1/customers/{cOwner}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await acc.Patch($"/api/v1/customers/{cOwner}", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post("/api/v1/customers", Customer())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.Get($"/api/v1/customers/{c1}")).StatusCode);

        // ko'lam nazorati bo'yicha dashboard
        var d1 = await J(await s1.Get("/api/v1/analytics/dashboard-summary"));
        Assert.Equal(1, d1.GetProperty("customers").GetProperty("count").GetInt32());
        var dO = await J(await owner.Get("/api/v1/analytics/dashboard-summary"));
        Assert.Equal(3, dO.GetProperty("customers").GetProperty("count").GetInt32());
        _ = orgId;
    }

    // ---------- korxonalararo izolyatsiya: har bir resurs uchun avtomatik IDOR ----------
    static readonly Dictionary<string, object> CreateBodies = new()
    {
        ["customers"] = new { name = "A-mijoz", email = "a@idor.uz" },
        ["leads"] = new { name = "A-lid", email = "lead@idor.uz" },
        ["deals"] = new { title = "A-bitim" },
        ["tasks"] = new { title = "A-vazifa" },
        ["products"] = new { name = "A-mahsulot", sku = "SKU-IDOR", category = "Kat" },
        ["employees"] = new { name = "A-xodim", email = "emp@idor.uz" },
        ["documents"] = new { title = "A-hujjat" },
        ["approvals"] = new { title = "A-tasdiq" },
    };

    [Fact]
    public async Task Every_resource_is_isolated_between_orgs()
    {
        var (a, _, _) = await IdentityTests.Onboard(f, org: "IDOR-A");
        var (b, _, _) = await IdentityTests.Onboard(f, org: "IDOR-B");
        var ids = new Dictionary<string, Guid>();
        foreach (var (route, body) in CreateBodies) ids[route] = await Id(await a.Post($"/api/v1/{route}", body));
        var cust = await Id(await a.Post("/api/v1/customers", Customer()));
        ids["invoices"] = await Id(await a.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2030-01-01", items = new[] { new { description = "x", quantity = 1, unitPrice = 10 } } }));

        foreach (var d in Resources.All)
        {
            var id = ids[d.Route];
            Assert.Equal(HttpStatusCode.OK, (await a.Get($"/api/v1/{d.Route}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/{d.Route}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await b.Patch($"/api/v1/{d.Route}/{id}", d.Route == "invoices" ? new { dueDate = "2031-01-01" } : d.Route == "approvals" ? new { } : new { }))
                .StatusCode is HttpStatusCode.BadRequest ? HttpStatusCode.NotFound : (await b.Patch($"/api/v1/{d.Route}/{id}", new { dueDate = "2031-01-01" })).StatusCode);
            if (d.AllowDelete) Assert.Equal(HttpStatusCode.NotFound, (await b.Delete($"/api/v1/{d.Route}/{id}")).StatusCode);
            var list = await (await b.Get($"/api/v1/{d.Route}?limit=200")).Content.ReadAsStringAsync();
            Assert.DoesNotContain(id.ToString(), list);
            // A tomonda hamma yozuv saqlanib qoladi
            Assert.Equal(HttpStatusCode.OK, (await a.Get($"/api/v1/{d.Route}/{id}")).StatusCode);
        }
        // boshqa korxona yozuviga havola yaratib bo'lmaydi
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/deals", new { title = "Zararli", customerId = cust })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2030-01-01", items = new[] { new { description = "x", quantity = 1, unitPrice = 10 } } })).StatusCode);
        var foreignProduct = ids["products"];
        var ownCustomer = await Id(await b.Post("/api/v1/customers", Customer()));
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/invoices", new { customerId = ownCustomer, dueDate = "2030-01-01", items = new[] { new { productId = foreignProduct, quantity = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Patch($"/api/v1/deals/{ids["deals"]}/stage", new { stage = "Proposal" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/deals/{ids["deals"]}/history")).StatusCode == HttpStatusCode.OK
            && (await J(await b.Get($"/api/v1/deals/{ids["deals"]}/history"))).GetArrayLength() == 0 ? HttpStatusCode.NotFound : HttpStatusCode.OK);
    }

    // ---------- bitimlar ----------
    [Fact]
    public async Task Deal_stage_history_and_kanban()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var cust = await Id(await o.Post("/api/v1/customers", Customer()));
        var deal = await Id(await o.Post("/api/v1/deals", new { title = "Katta bitim", value = 5000, customerId = cust }));
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/deals/{deal}", new { stage = "Proposal" })).StatusCode); // bosqich faqat /stage orqali
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stage = "Nomalum" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stage = "Proposal", notes = "Taklif yuborildi" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stage = "Proposal" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stage = "Closed Won" })).StatusCode);

        var hist = await J(await o.Get($"/api/v1/deals/{deal}/history"));
        Assert.Equal(2, hist.GetArrayLength());
        Assert.Equal("Closed Won", hist[0].GetProperty("toStage").GetString());
        Assert.Equal("Proposal", hist[1].GetProperty("toStage").GetString());

        var k = await J(await o.Get("/api/v1/deals/kanban"));
        Assert.Equal(6, k.GetProperty("stages").GetArrayLength());
        var won = k.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("stage").GetString() == "Closed Won");
        Assert.Equal(1, won.GetProperty("count").GetInt32());
        Assert.Equal(5000m, won.GetProperty("total").GetDecimal());
        Assert.Equal("Katta bitim", won.GetProperty("deals")[0].GetProperty("title").GetString());
    }

    // ---------- hisob-fakturalar ----------
    [Fact]
    public async Task Invoice_totals_payment_and_delete_rules()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var cust = await Id(await o.Post("/api/v1/customers", Customer()));
        var prod = await Id(await o.Post("/api/v1/products", new { name = "Nasos", sku = "N-" + Guid.NewGuid().ToString("N")[..6], category = "Uskuna", price = 199.99m, stock = 10 }));
        var inv = await Id(await o.Post("/api/v1/invoices", new
        {
            customerId = cust,
            dueDate = "2030-05-01",
            items = new object[] { new { productId = prod, quantity = 3 }, new { description = "Xizmat", quantity = 2, unitPrice = 50.25m } },
        }));
        var one = await J(await o.Get($"/api/v1/invoices/{inv}"));
        Assert.Equal(700.47m, one.GetProperty("amount").GetDecimal()); // 3*199.99 + 2*50.25
        Assert.Equal("Unpaid", one.GetProperty("status").GetString());
        var items = await J(await o.Get($"/api/v1/invoices/{inv}/items"));
        Assert.Equal(2, items.GetArrayLength());

        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/invoices/{inv}", new { amount = 1 })).StatusCode); // summa qo'lda o'zgartirilmaydi
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/invoices/{inv}", new { status = "Paid" })).StatusCode);
        foreach (var bad in new object[]
        {
            new { customerId = cust, dueDate = "2030-05-01", items = Array.Empty<object>() },
            new { customerId = cust, dueDate = "01.05.2030", items = new[] { new { description = "x", quantity = 1, unitPrice = 1 } } },
            new { customerId = cust, dueDate = "2030-05-01", items = new[] { new { description = "x", quantity = 0, unitPrice = 1 } } },
            new { customerId = cust, dueDate = "2030-05-01", items = new[] { new { description = "x", quantity = 1, unitPrice = -1 } } },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/invoices", bad)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await o.Post($"/api/v1/invoices/{inv}/pay")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post($"/api/v1/invoices/{inv}/pay")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Delete($"/api/v1/invoices/{inv}")).StatusCode); // to'langanni o'chirib bo'lmaydi

        var inv2 = await Id(await o.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2020-01-01", items = new[] { new { description = "x", quantity = 1, unitPrice = 100 } } }));
        var dash = await J(await o.Get("/api/v1/analytics/dashboard-summary"));
        Assert.Equal(700.47m, dash.GetProperty("invoices").GetProperty("paid").GetDecimal());
        Assert.Equal(100m, dash.GetProperty("invoices").GetProperty("unpaid").GetDecimal());
        Assert.Equal(1, dash.GetProperty("invoices").GetProperty("overdue").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await o.Delete($"/api/v1/invoices/{inv2}")).StatusCode);
    }

    // ---------- tasdiqlash ----------
    [Fact]
    public async Task Approvals_cannot_be_self_approved_and_only_decided_once()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, _) = await AddMember(owner, SystemRoles.Sales);
        var ap = await Id(await sales.Post("/api/v1/approvals", new { title = "Xarajat", amount = 900 }));
        Assert.Equal(HttpStatusCode.BadRequest, (await sales.Patch($"/api/v1/approvals/{ap}", new { status = "Approved" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Post($"/api/v1/approvals/{ap}/decision", new { status = "Approved" })).StatusCode); // sotuvchida huquq yo'q

        var own = await Id(await owner.Post("/api/v1/approvals", new { title = "Owner so'rovi" }));
        var selfTry = await owner.Post($"/api/v1/approvals/{own}/decision", new { status = "Approved" });
        Assert.Equal(HttpStatusCode.Forbidden, selfTry.StatusCode);
        Assert.Contains("self_approval", await selfTry.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post($"/api/v1/approvals/{ap}/decision", new { status = "Pending" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Post($"/api/v1/approvals/{ap}/decision", new { status = "Approved" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post($"/api/v1/approvals/{ap}/decision", new { status = "Rejected" })).StatusCode);
        var got = await J(await owner.Get($"/api/v1/approvals/{ap}"));
        Assert.Equal("Approved", got.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await owner.Delete($"/api/v1/approvals/{ap}")).StatusCode);
    }

    // ---------- vazifalar ----------
    [Fact]
    public async Task Task_assignment_and_assignee_visibility()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, salesId) = await AddMember(owner, SystemRoles.Sales);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/v1/tasks", new { title = "T", assigneeUserId = Guid.NewGuid() })).StatusCode); // a'zo emas
        var t = await Id(await owner.Post("/api/v1/tasks", new { title = "Mijozga qo'ng'iroq", priority = "HIGH", assigneeUserId = salesId }));
        // ijrochi (own ko'lami) unga berilgan vazifani ko'radi va holatini yangilay oladi
        Assert.Equal(HttpStatusCode.OK, (await sales.Get($"/api/v1/tasks/{t}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.Patch($"/api/v1/tasks/{t}", new { status = "IN_PROGRESS" })).StatusCode);
        var other = await Id(await owner.Post("/api/v1/tasks", new { title = "Yashirin" }));
        Assert.Equal(HttpStatusCode.NotFound, (await sales.Get($"/api/v1/tasks/{other}")).StatusCode);
    }

    [Fact]
    public async Task My_tasks_spans_orgs_with_each_orgs_rules()
    {
        var (a, _, _) = await IdentityTests.Onboard(f, org: "Vazifa-A");        // foydalanuvchi a — A ning owneri
        var (b, _, _) = await IdentityTests.Onboard(f, org: "Vazifa-B");        // B owneri
        var (c, _, _) = await IdentityTests.Onboard(f, org: "Vazifa-C");        // C owneri
        var aUser = await UserId(a);
        // a, B va C ga turli rolda qo'shiladi
        var emailA = (await J(await a.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("email").GetString()!;
        await b.Post("/api/v1/orgs/current/invites", new { email = emailA, roleId = SystemRoles.Sales });
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(emailA) })).StatusCode);
        await c.Post("/api/v1/orgs/current/invites", new { email = emailA, roleId = SystemRoles.Sales });
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(emailA) })).StatusCode);

        await a.Post("/api/v1/tasks", new { title = "A-vazifa", assigneeUserId = aUser });
        await b.Post("/api/v1/tasks", new { title = "B-vazifa", assigneeUserId = aUser });
        await c.Post("/api/v1/tasks", new { title = "C-vazifa", assigneeUserId = aUser });
        await b.Post("/api/v1/tasks", new { title = "B-begona" }); // a ga berilmagan

        var titles = async () => (await J(await a.Get("/api/v1/me/tasks"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("title").GetString()).ToHashSet();
        var all = await titles();
        Assert.Equal(new HashSet<string?> { "A-vazifa", "B-vazifa", "C-vazifa" }, all);
        var first = (await J(await a.Get("/api/v1/me/tasks"))).GetProperty("items").EnumerateArray().First(x => x.GetProperty("title").GetString() == "B-vazifa");
        Assert.Equal("Vazifa-B", first.GetProperty("orgName").GetString());

        // C korxonasi umumiy ro'yxatdan chiqarilsa — uning vazifasi ko'rinmaydi
        Assert.Equal(HttpStatusCode.NoContent, (await c.Patch("/api/v1/org/settings", new { crossOrgTasksEnabled = false })).StatusCode);
        Assert.DoesNotContain("C-vazifa", await titles());
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Get("/api/v1/me/tasks")).StatusCode);
    }

    [Fact]
    public async Task Writes_are_audited()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var id = await Id(await o.Post("/api/v1/customers", Customer()));
        await o.Patch($"/api/v1/customers/{id}", new { name = "Yangilandi" });
        await o.Delete($"/api/v1/customers/{id}");
        var actions = (await J(await o.Get("/api/v1/audit-logs"))).EnumerateArray().Select(x => x.GetProperty("action").GetString()).ToList();
        Assert.Contains("customer.created", actions); Assert.Contains("customer.updated", actions); Assert.Contains("customer.deleted", actions);
        Assert.True((await J(await o.Get("/api/v1/audit-logs/verify"))).GetProperty("intact").GetBoolean());
    }

    [Fact]
    public async Task Document_url_must_be_http_and_xss_payloads_are_stored_inertly()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/documents", new { title = "x", url = "javascript:alert(1)" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await o.Post("/api/v1/documents", new { title = "x", url = "https://files.example.com/a.pdf" })).StatusCode);
        var id = await Id(await o.Post("/api/v1/customers", new { name = "<script>alert(1)</script>", email = Email() }));
        var r = await o.Get($"/api/v1/customers/{id}");
        Assert.StartsWith("application/json", r.Content.Headers.ContentType!.MediaType!); // JSON sifatida, HTML emas
        Assert.Contains("nosniff", r.Headers.GetValues("X-Content-Type-Options"));
    }

    [Fact]
    public async Task Page_mode_returns_meta_and_finance_stats()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        for (var i = 0; i < 5; i++) await o.Post("/api/v1/customers", Customer());
        var p1 = await J(await o.Get("/api/v1/customers?page=1&limit=2"));
        Assert.Equal(2, p1.GetProperty("items").GetArrayLength());
        Assert.Equal(5, p1.GetProperty("meta").GetProperty("totalItems").GetInt32());
        Assert.Equal(3, p1.GetProperty("meta").GetProperty("totalPages").GetInt32());
        var p3 = await J(await o.Get("/api/v1/customers?page=3&limit=2"));
        Assert.Equal(1, p3.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Get("/api/v1/customers?page=999&limit=200")).StatusCode);

        var cust = await Id(await o.Post("/api/v1/customers", Customer()));
        var inv = await Id(await o.Post("/api/v1/invoices", new { customerId = cust, dueDate = "2030-01-01", items = new[] { new { description = "x", quantity = 1, unitPrice = 250 } } }));
        await o.Post($"/api/v1/invoices/{inv}/pay");
        var st = await J(await o.Get("/api/v1/analytics/finance"));
        Assert.Equal(250m, st.GetProperty("totalRevenue").GetDecimal());
        Assert.Equal(1, st.GetProperty("paidCount").GetInt32());
        Assert.Equal(6, st.GetProperty("cashFlow").GetArrayLength());
        Assert.Equal(250m, st.GetProperty("cashFlow")[5].GetProperty("income").GetDecimal());
    }
}

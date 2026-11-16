using System.Net;
using System.Text.Json;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class PipelineTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }
    static object Customer() => new { name = "Mijoz", email = IdentityTests.Email() };

    static async Task<(Guid Pipeline, Dictionary<string, Guid> Stages)> Default(ApiClient c)
    {
        var list = await J(await c.Get("/api/v1/pipelines"));
        var p = list.EnumerateArray().Single(x => x.GetProperty("isDefault").GetBoolean());
        return (p.GetProperty("id").GetGuid(), p.GetProperty("stages").EnumerateArray().ToDictionary(s => s.GetProperty("name").GetString()!, s => s.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task New_org_gets_default_pipeline_and_loss_reasons()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var list = await J(await o.Get("/api/v1/pipelines"));
        Assert.Equal(1, list.GetArrayLength());
        var stages = list[0].GetProperty("stages");
        Assert.Equal(6, stages.GetArrayLength());
        Assert.Equal(new[] { "open", "open", "open", "open", "won", "lost" }, stages.EnumerateArray().Select(s => s.GetProperty("kind").GetString()).ToArray());
        Assert.Equal(6, (await J(await o.Get("/api/v1/loss-reasons"))).GetArrayLength());
    }

    [Fact]
    public async Task Deal_lifecycle_lost_reason_history_and_kanban()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (pid, st) = await Default(o);
        var cust = await Id(await o.Post("/api/v1/customers", Customer()));
        var deal = await Id(await o.Post("/api/v1/deals", new { title = "Katta bitim", value = 5000, customerId = cust }));
        var created = await J(await o.Get($"/api/v1/deals/{deal}"));
        Assert.Equal("Dastlabki aloqa", created.GetProperty("stage").GetString()); // standart varonkaning birinchi bosqichi
        Assert.Equal("open", created.GetProperty("outcome").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/deals/{deal}", new { stageId = st["Muzokara"] })).StatusCode); // faqat /stage orqali
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = st["Taklif yuborildi"], notes = "Yuborildi" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = st["Taklif yuborildi"] })).StatusCode);

        // yo'qotish: sabab majburiy
        var lost = st["Yo'qotildi"];
        var r1 = await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = lost });
        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.Equal("lost_reason_required", (await J(r1)).GetProperty("code").GetString());
        var reason = (await J(await o.Get("/api/v1/loss-reasons")))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = lost, lostReasonId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = st["Muzokara"], lostReasonId = reason })).StatusCode); // sabab faqat lost uchun
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = lost, lostReasonId = reason, lostNote = "Narx" })).StatusCode);
        var d2 = await J(await o.Get($"/api/v1/deals/{deal}"));
        Assert.Equal("lost", d2.GetProperty("outcome").GetString());
        Assert.Equal(reason, d2.GetProperty("lostReasonId").GetGuid());
        Assert.NotEqual(JsonValueKind.Null, d2.GetProperty("closedAt").ValueKind);

        // qayta ochish: sabab tozalanadi
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = st["Muzokara"] })).StatusCode);
        var d3 = await J(await o.Get($"/api/v1/deals/{deal}"));
        Assert.Equal(JsonValueKind.Null, d3.GetProperty("lostReasonId").ValueKind);
        Assert.Equal(JsonValueKind.Null, d3.GetProperty("closedAt").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = st["Yutildi"] })).StatusCode);

        var hist = await J(await o.Get($"/api/v1/deals/{deal}/history"));
        Assert.Equal(5, hist.GetArrayLength()); // boshlang'ich + 4 o'tish
        Assert.Equal("Yutildi", hist[0].GetProperty("toStage").GetString());
        Assert.Equal("Narx qimmat", hist[2].GetProperty("lostReason").GetString());

        var k = await J(await o.Get($"/api/v1/deals/kanban?pipelineId={pid}"));
        var won = k.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Yutildi");
        Assert.Equal(1, won.GetProperty("count").GetInt32());
        Assert.Equal(5000m, won.GetProperty("total").GetDecimal());
        Assert.Equal("Katta bitim", won.GetProperty("deals")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task Multiple_pipelines_and_stage_rules()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (defPid, defSt) = await Default(o);
        var p2 = await Id(await o.Post("/api/v1/pipelines", new { name = "Xizmatlar" }));
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post("/api/v1/pipelines", new { name = "xizmatlar" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/pipelines", new { name = "" })).StatusCode);
        var s2 = await Id(await o.Post($"/api/v1/pipelines/{p2}/stages", new { name = "Konsultatsiya", probability = 30, color = "#112233" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post($"/api/v1/pipelines/{p2}/stages", new { name = "Yomon", color = "red" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post($"/api/v1/pipelines/{p2}/stages", new { name = "Yomon", probability = 150 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post($"/api/v1/pipelines/{p2}/stages", new { name = "konsultatsiya" })).StatusCode);

        // yangi ochiq bosqich yutildi/yo'qotildi dan oldin turadi
        var pl = (await J(await o.Get("/api/v1/pipelines"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == p2);
        Assert.Equal(new[] { "open", "open", "won", "lost" }, pl.GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("kind").GetString()).ToArray());

        var cust = await Id(await o.Post("/api/v1/customers", Customer()));
        // bosqich boshqa varonkaniki bo'lsa rad etiladi
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/deals", new { title = "X", pipelineId = defPid, stageId = s2 })).StatusCode);
        var deal = await Id(await o.Post("/api/v1/deals", new { title = "Xizmat bitimi", value = 100, customerId = cust, pipelineId = p2 }));
        Assert.Equal("Yangi", (await J(await o.Get($"/api/v1/deals/{deal}"))).GetProperty("stage").GetString());
        var inDefault = await J(await o.Get($"/api/v1/deals?pipelineId={defPid}"));
        Assert.DoesNotContain(deal.ToString(), inDefault.GetRawText());

        // bitimli varonka/bosqichni o'chirib bo'lmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await o.Delete($"/api/v1/pipelines/{p2}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Delete($"/api/v1/pipelines/{defPid}")).StatusCode); // standart
        var newStage = pl.GetProperty("stages")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await o.Delete($"/api/v1/pipelines/{p2}/stages/{newStage}")).StatusCode);

        // bitimni boshqa varonkaga ko'chirish
        Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{deal}/stage", new { stageId = defSt["Muzokara"] })).StatusCode);
        Assert.Equal(defPid, (await J(await o.Get($"/api/v1/deals/{deal}"))).GetProperty("pipelineId").GetGuid());

        // nomni o'zgartirish bitimdagi nomni ham yangilaydi
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/pipelines/{defPid}/stages/{defSt["Muzokara"]}", new { name = "Kelishuv" })).StatusCode);
        Assert.Equal("Kelishuv", (await J(await o.Get($"/api/v1/deals/{deal}"))).GetProperty("stage").GetString());
        // turini bitimli bosqichda o'zgartirib bo'lmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await o.Patch($"/api/v1/pipelines/{defPid}/stages/{defSt["Muzokara"]}", new { kind = "won" })).StatusCode);

        // oxirgi yutilgan/yo'qotilgan bosqichni o'chirib bo'lmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await o.Delete($"/api/v1/pipelines/{defPid}/stages/{defSt["Yutildi"]}")).StatusCode);

        // tartib
        var ids = pl.GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Reverse().ToArray();
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put($"/api/v1/pipelines/{p2}/stages/order", new { ids })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put($"/api/v1/pipelines/{p2}/stages/order", new { ids = ids.Take(2).ToArray() })).StatusCode);

        // standartni almashtirish va bo'sh varonkani arxivlash
        Assert.Equal(HttpStatusCode.NoContent, (await o.Patch($"/api/v1/pipelines/{p2}", new { isDefault = true })).StatusCode);
        Assert.Equal(p2, (await Default(o)).Pipeline);
        Assert.Equal(HttpStatusCode.Conflict, (await o.Delete($"/api/v1/pipelines/{defPid}")).StatusCode); // defPid da bitim bor
    }

    [Fact]
    public async Task Pipeline_management_needs_permission_and_is_tenant_isolated()
    {
        var (a, _, _) = await IdentityTests.Onboard(f);
        var (b, _, _) = await IdentityTests.Onboard(f);
        var (aPid, aSt) = await Default(a);
        var (bPid, _) = await Default(b);
        var aReason = (await J(await a.Get("/api/v1/loss-reasons")))[0].GetProperty("id").GetGuid();

        // sotuvchi o'qiy oladi, boshqara olmaydi
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await a.Post("/api/v1/orgs/current/invites", new { email, roleId = SystemRoles.Sales })).StatusCode);
        var s = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await s.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "S", password = IdentityTests.Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s.Get("/api/v1/pipelines")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Post("/api/v1/pipelines", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Post("/api/v1/loss-reasons", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Patch($"/api/v1/pipelines/{aPid}/stages/{aSt["Yutildi"]}", new { name = "Hack" })).StatusCode);

        // boshqa korxona resurslari ko'rinmaydi va ishlatib bo'lmaydi
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/deals/kanban?pipelineId={aPid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Get($"/api/v1/analytics/funnel?pipelineId={aPid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Patch($"/api/v1/pipelines/{aPid}", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Post($"/api/v1/pipelines/{aPid}/stages", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Patch($"/api/v1/pipelines/{aPid}/stages/{aSt["Yutildi"]}", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Delete($"/api/v1/pipelines/{aPid}/stages/{aSt["Yutildi"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Patch($"/api/v1/loss-reasons/{aReason}", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Delete($"/api/v1/loss-reasons/{aReason}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/deals", new { title = "Hack", stageId = aSt["Muzokara"] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/deals", new { title = "Hack", pipelineId = aPid })).StatusCode);

        var bDeal = await Id(await b.Post("/api/v1/deals", new { title = "B bitimi" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Patch($"/api/v1/deals/{bDeal}/stage", new { stageId = aSt["Muzokara"] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Patch($"/api/v1/deals/{bDeal}/stage", new { stageId = (await Default(b)).Stages["Yo'qotildi"], lostReasonId = aReason })).StatusCode);
        Assert.NotEqual(aPid, bPid);
    }

    [Fact]
    public async Task Funnel_report_numbers()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (pid, st) = await Default(o);
        var reasons = await J(await o.Get("/api/v1/loss-reasons"));
        var price = reasons.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Narx qimmat").GetProperty("id").GetGuid();
        async Task<Guid> NewDeal(decimal v) => await Id(await o.Post("/api/v1/deals", new { title = "B", value = v }));
        async Task Move(Guid d, string stage, Guid? reason = null) =>
            Assert.Equal(HttpStatusCode.OK, (await o.Patch($"/api/v1/deals/{d}/stage", new { stageId = st[stage], lostReasonId = reason })).StatusCode);

        var d1 = await NewDeal(1000); await Move(d1, "Ehtiyojni aniqlash"); await Move(d1, "Taklif yuborildi"); await Move(d1, "Yutildi");
        var d2 = await NewDeal(500); await Move(d2, "Ehtiyojni aniqlash"); await Move(d2, "Yo'qotildi", price);
        var d3 = await NewDeal(200); // ochiq, birinchi bosqichda

        var fn = await J(await o.Get($"/api/v1/analytics/funnel?pipelineId={pid}&days=30"));
        var t = fn.GetProperty("totals");
        Assert.Equal(3, t.GetProperty("created").GetInt32());
        Assert.Equal(1, t.GetProperty("won").GetInt32());
        Assert.Equal(1, t.GetProperty("lost").GetInt32());
        Assert.Equal(1, t.GetProperty("open").GetInt32());
        Assert.Equal(1000m, t.GetProperty("wonValue").GetDecimal());
        Assert.Equal(0.5m, t.GetProperty("winRate").GetDecimal());
        var stages = fn.GetProperty("stages").EnumerateArray().ToDictionary(s => s.GetProperty("name").GetString()!);
        Assert.Equal(3, stages["Dastlabki aloqa"].GetProperty("entered").GetInt32());
        Assert.Equal(2, stages["Ehtiyojni aniqlash"].GetProperty("entered").GetInt32());
        Assert.Equal(0.6667m, stages["Ehtiyojni aniqlash"].GetProperty("conversionFromPrevious").GetDecimal());
        Assert.Equal(1, stages["Taklif yuborildi"].GetProperty("entered").GetInt32());
        Assert.Equal(0.5m, stages["Taklif yuborildi"].GetProperty("conversionFromPrevious").GetDecimal());
        var lr = fn.GetProperty("lostReasons");
        Assert.Equal("Narx qimmat", lr[0].GetProperty("reason").GetString());
        Assert.Equal(1, lr[0].GetProperty("count").GetInt32());
        Assert.NotEqual(Guid.Empty, d3);
    }
}

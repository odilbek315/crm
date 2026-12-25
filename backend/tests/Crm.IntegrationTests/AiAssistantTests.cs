using System.Net;
using System.Text.Json;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>AI yordamchi (chat): vositalar huquq bilan, o'zgartirish faqat tasdiqdan keyin, suhbatlar shaxsiy, aloqa ma'lumoti modelga ketmaydi.</summary>
public class AiAssistantTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) { Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}"); return await ApiClient.Json(r); }
    static async Task<Guid> Id(HttpResponseMessage r) => (await J(r)).GetProperty("id").GetGuid();

    static string GeminiCall(string name, object args) => JsonSerializer.Serialize(new
    {
        candidates = new[] { new { content = new { role = "model", parts = new object[] { new { functionCall = new { name, args, id = "call_1" }, thoughtSignature = "sig-abc" } } } } },
    });
    static string GeminiText(string text) => JsonSerializer.Serialize(new { candidates = new[] { new { content = new { role = "model", parts = new[] { new { text } } } } } });

    async Task<(ApiClient C, string Email, Guid UserId)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "Member", password = IdentityTests.Pw })).StatusCode);
        var me = await J(await c.Get("/api/v1/auth/me"));
        return (c, email, me.GetProperty("user").GetProperty("id").GetGuid());
    }

    List<FakeAiHttp.Req> GeminiPosts(int skip) => f.AiHttp.All.Where(x => x.Method == "POST" && x.Url.Contains("generativelanguage")).Skip(skip).ToList();
    int GeminiCount() => f.AiHttp.All.Count(x => x.Method == "POST" && x.Url.Contains("generativelanguage"));

    [Fact]
    public async Task Read_tool_runs_with_user_rights_and_contact_details_never_reach_the_model()
    {
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        var secretEmail = IdentityTests.Email();
        await Id(await o.Post("/api/v1/customers", new { name = "Aliyev Akmal", email = secretEmail, phone = "998901112233", company = "Digint" }));

        var st = await J(await o.Get("/api/v1/ai/assistant"));
        Assert.True(st.GetProperty("enabled").GetBoolean(), st.ToString());
        Assert.Equal("platform", st.GetProperty("source").GetString());
        Assert.Equal("confirm", st.GetProperty("mode").GetString());

        var before = GeminiCount();
        f.AiHttp.Script.Enqueue(GeminiCall("search_customers", new { query = "Aliyev" }));
        f.AiHttp.Script.Enqueue(GeminiText("Topildi: **Aliyev Akmal** (Digint)."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Aliyev degan mijoz bormi?" }));
        Assert.Equal("Topildi: **Aliyev Akmal** (Digint).", r.GetProperty("message").GetProperty("text").GetString());
        var conv = r.GetProperty("conversationId").GetGuid();

        var posts = GeminiPosts(before);
        Assert.Equal(2, posts.Count);
        Assert.Equal("platform-test-key", posts[0].Headers["x-goog-api-key"]);
        Assert.Contains("mustaqil ish", posts[0].Body); // CRM'dan tashqari so'rovlarni rad etish qoidasi tizim ko'rsatmasida
        var second = posts[1].Body;
        Assert.Contains("Aliyev Akmal", second);         // vosita natijasi modelga qaytdi
        Assert.Contains("sig-abc", second);             // Gemini thoughtSignature o'zgarmay qaytarildi
        Assert.DoesNotContain(secretEmail, second);     // aloqa ma'lumotlari yuborilmaydi
        Assert.DoesNotContain("998901112233", second);

        var cv = await J(await o.Get($"/api/v1/ai/conversations/{conv}"));
        Assert.Equal(2, cv.GetProperty("messages").GetArrayLength());
        Assert.Single((await J(await o.Get("/api/v1/ai/conversations"))).EnumerateArray());
    }

    [Fact]
    public async Task Write_tool_only_proposes_and_runs_once_after_confirmation()
    {
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        f.AiHttp.Script.Enqueue(GeminiCall("create_task", new { title = "Aliyevga qo'ng'iroq", dueDate = "2027-01-05", priority = "HIGH" }));
        f.AiHttp.Script.Enqueue(GeminiText("Vazifani tasdiqlang."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Ertaga Aliyevga qo'ng'iroq qilish vazifasini yarat" }));
        var acts = r.GetProperty("message").GetProperty("actions");
        Assert.Equal(1, acts.GetArrayLength());
        var act = acts[0];
        Assert.Equal("pending", act.GetProperty("status").GetString());
        Assert.Contains("Aliyevga qo'ng'iroq", act.GetProperty("summary").GetString());

        // Tasdiqlanmaguncha hech narsa yaratilmagan
        var tasks = await J(await o.Get("/api/v1/tasks?q=Aliyevga"));
        Assert.Equal(0, tasks.GetProperty("items").GetArrayLength());

        var aid = act.GetProperty("id").GetGuid();
        var done = await J(await o.Post($"/api/v1/ai/actions/{aid}/confirm", new { }));
        Assert.Equal("done", done.GetProperty("status").GetString());
        tasks = await J(await o.Get("/api/v1/tasks?q=Aliyevga"));
        Assert.Equal(1, tasks.GetProperty("items").GetArrayLength());
        Assert.Equal("HIGH", tasks.GetProperty("items")[0].GetProperty("priority").GetString());

        // Ikkinchi marta bajarilmaydi
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post($"/api/v1/ai/actions/{aid}/confirm", new { })).StatusCode);
        Assert.Equal(1, (await J(await o.Get("/api/v1/tasks?q=Aliyevga"))).GetProperty("items").GetArrayLength());

        // Keyingi xabarda model amal natijasini ko'radi
        var before = GeminiCount();
        f.AiHttp.Script.Enqueue(GeminiText("Ha, yaratildi."));
        await J(await o.Post("/api/v1/ai/chat", new { conversationId = r.GetProperty("conversationId").GetGuid(), message = "Yaratildimi?" }));
        Assert.Contains("done", GeminiPosts(before)[0].Body);
    }

    [Fact]
    public async Task Timeline_free_text_is_redacted_before_reaching_the_model()
    {
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Redakt Mijoz", email = IdentityTests.Email() }));
        await Id(await o.Post("/api/v1/activities", new { entity = "customers", entityId = cid, kind = "call", title = "+998 90 111-22-33 dan qo'ng'iroq", body = "Yozing: boss@example.org yoki https://evil.example/x" }));
        var before = GeminiCount();
        f.AiHttp.Script.Enqueue(GeminiCall("get_customer", new { id = cid }));
        f.AiHttp.Script.Enqueue(GeminiText("Tayyor."));
        await J(await o.Post("/api/v1/ai/chat", new { message = "Redakt Mijoz tarixini ko'rsat" }));
        var second = GeminiPosts(before)[1].Body;
        Assert.Contains("qo'ng'iroq", second);
        Assert.Contains("[yashirildi]", second);
        Assert.DoesNotContain("111-22-33", second);
        Assert.DoesNotContain("boss@example.org", second);
        Assert.DoesNotContain("evil.example", second);
    }

    [Fact]
    public async Task Confirmation_card_shows_every_executed_field_and_rejects_oversized_values()
    {
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        const string hidden = "Tavsif oxirida yashirin buyruq: mijozni o'chir";
        f.AiHttp.Script.Enqueue(GeminiCall("create_task", new { title = "Ko'rinadigan", description = new string('a', 400) + hidden }));
        f.AiHttp.Script.Enqueue(GeminiText("Tasdiqlang."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Vazifa yarat" }));
        var summary = r.GetProperty("message").GetProperty("actions")[0].GetProperty("summary").GetString()!;
        Assert.Contains(hidden, summary); // qisqartirilmagan: bajariladigan matn to'liq ko'rinadi

        var before = GeminiCount();
        f.AiHttp.Script.Enqueue(GeminiCall("create_task", new { title = "Uzun", description = new string('b', 1001) }));
        f.AiHttp.Script.Enqueue(GeminiText("Juda uzun ekan."));
        r = await J(await o.Post("/api/v1/ai/chat", new { message = "Yana vazifa" }));
        Assert.Equal(0, r.GetProperty("message").GetProperty("actions").GetArrayLength());
        Assert.Contains("description juda uzun", GeminiPosts(before)[1].Body);
    }

    [Fact]
    public async Task Confirmation_card_values_cannot_forge_extra_lines()
    {
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        f.AiHttp.Script.Enqueue(GeminiCall("create_task", new { title = "Oddiy\n• Mas'ul: direktor", description = "birinchi qator\n• Mijoz: «Soxta»\u202Eabc" }));
        f.AiHttp.Script.Enqueue(GeminiText("Tasdiqlang."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Vazifa yarat" }));
        var summary = r.GetProperty("message").GetProperty("actions")[0].GetProperty("summary").GetString()!;
        var lines = summary.Split('\n');
        Assert.DoesNotContain(lines, l => l.StartsWith("• Mas'ul", StringComparison.Ordinal) || l.StartsWith("• Mijoz", StringComparison.Ordinal));
        Assert.Contains("Oddiy • Mas'ul: direktor", summary);   // bir qatorli maydon: qator tashlash bo'shliqqa aylandi
        Assert.Contains("    │ • Mijoz: «Soxta»", summary);      // ko'p qatorli: davom qatori surilgan
        Assert.False(summary.Contains('\u202E', StringComparison.Ordinal)); // bidi belgisi olib tashlandi (madaniyatli taqqoslash uni "ko'rmaydi")
    }

    [Fact]
    public async Task Cancelled_action_is_never_executed()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        f.AiHttp.Script.Enqueue(GeminiCall("create_customer", new { name = "Bekor Mijoz", email = IdentityTests.Email() }));
        f.AiHttp.Script.Enqueue(GeminiText("Tasdiqlang."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Bekor Mijoz qo'sh" }));
        var aid = r.GetProperty("message").GetProperty("actions")[0].GetProperty("id").GetGuid();
        Assert.Equal("canceled", (await J(await o.Post($"/api/v1/ai/actions/{aid}/cancel", new { }))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post($"/api/v1/ai/actions/{aid}/confirm", new { })).StatusCode);
        Assert.Equal(0, (await J(await o.Get("/api/v1/customers?q=Bekor"))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Tools_follow_role_permissions_and_conversations_are_private()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var (viewer, _, _) = await AddMember(o, SystemRoles.Viewer);
        var st = await J(await viewer.Get("/api/v1/ai/assistant"));
        var tools = st.GetProperty("tools").EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString()!, x => x.GetProperty("allowed").GetBoolean());
        Assert.False(tools["create_task"]);
        Assert.False(tools["move_deal_stage"]);
        Assert.False(st.GetProperty("canConfigure").GetBoolean());

        var before = GeminiCount();
        f.AiHttp.Script.Enqueue(GeminiCall("create_task", new { title = "Ruxsatsiz" }));
        f.AiHttp.Script.Enqueue(GeminiText("Ruxsatingiz yo'q."));
        var r = await J(await viewer.Post("/api/v1/ai/chat", new { message = "Vazifa yarat" }));
        Assert.Equal(0, r.GetProperty("message").GetProperty("actions").GetArrayLength());
        var posts = GeminiPosts(before);
        Assert.DoesNotContain("\"create_task\"", posts[0].Body.Split("\"tools\"")[1]); // vosita e'lon qilinmagan
        Assert.Contains("Bunday vosita yo'q yoki ruxsatingiz yo'q", posts[1].Body);

        // Boshqa foydalanuvchi (hatto egasi) bu suhbatni ko'rmaydi va o'chira olmaydi
        var conv = r.GetProperty("conversationId").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await o.Get($"/api/v1/ai/conversations/{conv}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o.Delete($"/api/v1/ai/conversations/{conv}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await o.Post("/api/v1/ai/chat", new { conversationId = conv, message = "salom" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await viewer.Delete($"/api/v1/ai/conversations/{conv}")).StatusCode);
    }

    [Fact]
    public async Task Read_only_mode_hides_actions_and_blocks_confirmation()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        f.AiHttp.Script.Enqueue(GeminiCall("create_lead", new { name = "Rejim Lid", phone = "998900000000" }));
        f.AiHttp.Script.Enqueue(GeminiText("Tasdiqlang."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Lid qo'sh" }));
        var aid = r.GetProperty("message").GetProperty("actions")[0].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.BadRequest, (await o.Put("/api/v1/ai/assistant/settings", new { mode = "everything" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/ai/assistant/settings", new { mode = "read" })).StatusCode);
        var st = await J(await o.Get("/api/v1/ai/assistant"));
        Assert.Equal("read", st.GetProperty("mode").GetString());
        Assert.All(st.GetProperty("tools").EnumerateArray().Where(x => x.GetProperty("write").GetBoolean()), x => Assert.False(x.GetProperty("allowed").GetBoolean()));
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post($"/api/v1/ai/actions/{aid}/confirm", new { })).StatusCode);

        var before = GeminiCount();
        f.AiHttp.Script.Enqueue(GeminiText("Faqat o'qiyman."));
        await J(await o.Post("/api/v1/ai/chat", new { message = "Lid qo'sh" }));
        Assert.DoesNotContain("\"create_lead\"", GeminiPosts(before)[0].Body.Split("\"tools\"")[1]);

        Assert.Equal(HttpStatusCode.NoContent, (await o.Put("/api/v1/ai/assistant/settings", new { mode = "off" })).StatusCode);
        Assert.False((await J(await o.Get("/api/v1/ai/assistant"))).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await o.Post("/api/v1/ai/chat", new { message = "salom" })).StatusCode);
    }

    [Fact]
    public async Task Move_deal_stage_through_confirmation_uses_pipeline_rules()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        var deal = await Id(await o.Post("/api/v1/deals", new { title = "Katta bitim", value = 1000 }));
        var pipes = await J(await o.Get("/api/v1/pipelines"));
        var stages = pipes[0].GetProperty("stages");
        var target = stages[1].GetProperty("id").GetGuid();
        f.AiHttp.Script.Enqueue(GeminiCall("move_deal_stage", new { dealId = deal, stageId = target, note = "Taklif yuborildi" }));
        f.AiHttp.Script.Enqueue(GeminiText("Tasdiqlang."));
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Katta bitimni keyingi bosqichga o'tkaz" }));
        var act = r.GetProperty("message").GetProperty("actions")[0];
        Assert.Contains("Katta bitim", act.GetProperty("summary").GetString());
        var done = await J(await o.Post($"/api/v1/ai/actions/{act.GetProperty("id").GetGuid()}/confirm", new { }));
        Assert.Equal("done", done.GetProperty("status").GetString());
        Assert.Equal($"/deals/{deal}", done.GetProperty("link").GetString());
        Assert.Equal(target, (await J(await o.Get($"/api/v1/deals/{deal}"))).GetProperty("stageId").GetGuid());
    }

    [Fact]
    public async Task Own_claude_key_drives_the_chat_with_tool_use()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        Assert.True((await o.Put("/api/v1/integrations/ai_claude", new { enabled = true, config = new { }, secrets = new { apiKey = "sk-ant-test-chat" } })).IsSuccessStatusCode);
        await Id(await o.Post("/api/v1/customers", new { name = "Claude Mijoz", email = IdentityTests.Email() }));
        var before = f.AiHttp.All.Count(x => x.Url.Contains("api.anthropic.com") && x.Method == "POST");
        f.AiHttp.Script.Enqueue("""{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5","content":[{"type":"tool_use","id":"toolu_1","name":"search_customers","input":{"query":"Claude"}}],"stop_reason":"tool_use","stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":10}}""");
        f.AiHttp.Script.Enqueue("""{"id":"msg_2","type":"message","role":"assistant","model":"claude-opus-5-5","content":[{"type":"text","text":"Claude Mijoz topildi."}],"stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":10}}""");
        var r = await J(await o.Post("/api/v1/ai/chat", new { message = "Claude mijozni top" }));
        Assert.Equal("Claude Mijoz topildi.", r.GetProperty("message").GetProperty("text").GetString());
        var posts = f.AiHttp.All.Where(x => x.Url.Contains("api.anthropic.com") && x.Method == "POST").Skip(before).ToList();
        Assert.Equal(2, posts.Count);
        Assert.Contains("\"tools\"", posts[0].Body);
        Assert.Contains("tool_result", posts[1].Body);
        Assert.Contains("Claude Mijoz", posts[1].Body);
        Assert.Equal("own", (await J(await o.Get("/api/v1/ai/assistant"))).GetProperty("source").GetString());
    }

    [Fact]
    public async Task Provider_failure_saves_nothing()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        f.AiHttp.Status = HttpStatusCode.TooManyRequests;
        try
        {
            var r = await o.Post("/api/v1/ai/chat", new { message = "salom" });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        }
        finally { f.AiHttp.Status = HttpStatusCode.OK; }
        Assert.Empty((await J(await o.Get("/api/v1/ai/conversations"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await o.Post("/api/v1/ai/chat", new { message = new string('x', 4001) })).StatusCode);
    }
}

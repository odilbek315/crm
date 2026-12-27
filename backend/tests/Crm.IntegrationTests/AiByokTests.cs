using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Crm.IntegrationTests;

/// <summary>Korxonaning o'z AI kaliti (BYOK): to'g'ri provayderga, kalit bilan, platforma kvotasisiz; ishlamasa — aniq xato.</summary>
public class AiByokTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<Guid> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await ApiClient.Json(r)).GetProperty("id").GetGuid();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Blank_platform_model_setting_falls_back_to_default_model(string model)
    {
        // UAT'dagi holat: Ai__Model= bo'sh qator — avval so'rov ".../models/:generateContent" ga ketib 404 ("Model topilmadi") qaytardi
        f.AiHttp.Status = HttpStatusCode.OK;
        using var app = f.WithWebHostBuilder(b =>
        {
            b.UseSetting("Ai:Model", model);
            b.ConfigureTestServices(sv =>
            {
                sv.RemoveAll<Crm.Modules.Business.IAiProvider>();
                sv.AddSingleton<Crm.Modules.Business.IAiProvider, Crm.Modules.Business.PlatformAiProvider>(); // haqiqiy platforma provayderi
            });
        });
        var (_, email, _) = await IdentityTests.Onboard(f);
        var c = await ApiClient.Create(app);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/login", new { email, password = IdentityTests.Pw })).StatusCode);
        var cid = await Id(await c.Post("/api/v1/customers", new { name = "Model Mijoz", email = IdentityTests.Email() }));
        var r = await c.Post($"/api/v1/ai/customers/{cid}/insight", new { });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var req = f.AiHttp.All.Last(x => x.Method == "POST" && x.Url.Contains("generativelanguage.googleapis.com") && x.Body.Contains("Model Mijoz"));
        Assert.Contains("/models/gemini-3.5-flash-lite:generateContent", req.Url);
    }

    [Fact]
    public async Task Deal_insight_prompt_uses_uzbek_money_and_date_format()
    {
        // AI xulosasida "2,000,000.00 UZS" chiqqan edi: modelga xom 2000000.00 berilardi
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        Assert.True((await o.Put("/api/v1/integrations/ai_gemini", new { enabled = true, config = new { }, secrets = new { apiKey = "fmt-" + Guid.NewGuid().ToString("N") } })).IsSuccessStatusCode);
        var did = await Id(await o.Post("/api/v1/deals", new { title = "Format bitimi", value = 2000000, currency = "UZS", expectedClose = "2027-01-15" }));
        Assert.Equal(HttpStatusCode.OK, (await o.Post($"/api/v1/ai/deals/{did}/insight", new { })).StatusCode);
        var body = f.AiHttp.All.Last(x => x.Method == "POST" && x.Body.Contains("Format bitimi")).Body;
        Assert.Contains("qiymat: 2 000 000 so", body);
        Assert.Contains("15.01.2027", body);
        Assert.DoesNotContain("2000000.00", body);
        Assert.DoesNotContain("2027-01-15", body);
    }

    [Theory]
    [InlineData("ai_gemini", "generativelanguage.googleapis.com", "x-goog-api-key", "")]
    [InlineData("ai_openai", "api.openai.com", "authorization", "Bearer ")]
    [InlineData("ai_claude", "api.anthropic.com", "authorization", "Bearer ")] // SDK kalitni Bearer sarlavhasida yuboradi
    public async Task Own_key_is_used_instead_of_platform(string provider, string host, string header, string prefix)
    {
        f.AiHttp.Status = HttpStatusCode.OK;
        var (o, _, _) = await IdentityTests.Onboard(f);
        var key = $"own-{provider}-{Guid.NewGuid():N}";
        Assert.True((await o.Put($"/api/v1/integrations/{provider}", new { enabled = true, config = new { }, secrets = new { apiKey = key } })).IsSuccessStatusCode);
        var status = await ApiClient.Json(await o.Get("/api/v1/ai/status"));
        Assert.Equal("own", status.GetProperty("source").GetString());
        Assert.Equal(provider, status.GetProperty("provider").GetString());

        var cid = await Id(await o.Post("/api/v1/customers", new { name = "BYOK Mijoz", email = IdentityTests.Email() }));
        var platformBefore = f.Ai.Calls;
        var r = await o.Post($"/api/v1/ai/customers/{cid}/insight", new { });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Mijoz kaliti xulosasi", (await ApiClient.Json(r)).GetProperty("summary").GetString());
        Assert.Equal(platformBefore, f.Ai.Calls); // platforma AI'si chaqirilmadi

        var req = f.AiHttp.All.Last(x => x.Method == "POST" && x.Url.Contains(host));
        Assert.Equal(prefix + key, req.Headers[header]);
        Assert.DoesNotContain(key, req.Url); // kalit URL'da emas
        Assert.Contains("BYOK Mijoz", req.Body);
        if (provider == "ai_claude")
        {
            using var b = JsonDocument.Parse(req.Body);
            Assert.Equal("claude-opus-5-5", b.RootElement.GetProperty("model").GetString());
            Assert.Equal("json_schema", b.RootElement.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
            Assert.Equal("default", b.RootElement.GetProperty("fallbacks").GetString());
            Assert.Contains("server-side-fallback-2026-07-01", req.Headers["anthropic-beta"]);
        }

        // Sinov tugmasi: kalitni pul sarflamasdan tekshiradi
        var t = await ApiClient.Json(await o.Post($"/api/v1/integrations/{provider}/test", new { }));
        Assert.True(t.GetProperty("ok").GetBoolean(), t.ToString());
    }

    [Fact]
    public async Task Broken_own_key_reports_clear_error_and_never_falls_back_silently()
    {
        var (o, _, _) = await IdentityTests.Onboard(f);
        Assert.True((await o.Put("/api/v1/integrations/ai_openai", new { enabled = true, config = new { model = "gpt-test" }, secrets = new { apiKey = "sk-bad-key-0000" } })).IsSuccessStatusCode);
        var cid = await Id(await o.Post("/api/v1/customers", new { name = "Xato Mijoz", email = IdentityTests.Email() }));
        var platformBefore = f.Ai.Calls;
        f.AiHttp.Status = HttpStatusCode.Unauthorized;
        try
        {
            var r = await o.Post($"/api/v1/ai/customers/{cid}/insight", new { });
            Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
            var body = await r.Content.ReadAsStringAsync();
            Assert.Contains("ai_own_key_failed", body);
            Assert.Contains("AI kalitingiz ishlamayapti", body);
            Assert.DoesNotContain("sk-bad-key", body);
            Assert.Equal(platformBefore, f.Ai.Calls);
            Assert.Contains("gpt-test", f.AiHttp.All.Last().Body);

            var list = await ApiClient.Json(await o.Get("/api/v1/integrations"));
            var conn = list.EnumerateArray().Single(x => x.GetProperty("provider").GetString() == "ai_openai");
            Assert.Equal("error", conn.GetProperty("status").GetString());

            var t = await ApiClient.Json(await o.Post("/api/v1/integrations/ai_openai/test", new { }));
            Assert.False(t.GetProperty("ok").GetBoolean());
            Assert.Contains("Kalit noto'g'ri", t.GetProperty("error").GetString());
        }
        finally { f.AiHttp.Status = HttpStatusCode.OK; }

        // Ulanish o'chirilsa — yana platforma AI'si
        Assert.True((await o.Put("/api/v1/integrations/ai_openai", new { enabled = false, config = new { model = "gpt-test" }, secrets = new { } })).IsSuccessStatusCode);
        Assert.Equal("platform", (await ApiClient.Json(await o.Get("/api/v1/ai/status"))).GetProperty("source").GetString());
        Assert.Equal(HttpStatusCode.OK, (await o.Post($"/api/v1/ai/customers/{cid}/insight", new { })).StatusCode);
        Assert.Equal(platformBefore + 1, f.Ai.Calls);
    }
}

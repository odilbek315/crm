using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Beta = Anthropic.Models.Beta.Messages;

namespace Crm.Modules.Business;

/// <summary>
/// Korxonaning o'z AI kaliti (BYOK) bilan ishlaydigan adapter. Har bir provayder bitta sinf;
/// bir vaqtning o'zida integratsiya sinovchisi ham (kalitni pul sarflamasdan tekshiradi).
/// </summary>
public interface IAiAdapter : IIntegrationTester
{
    string DefaultModel { get; }
    Task<string> GenerateJson(string apiKey, string? model, string system, string prompt, CancellationToken ct);
}

internal static class AiHttp
{
    public const string Client = "ai";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public static string Key(IReadOnlyDictionary<string, string> secrets) =>
        secrets.TryGetValue("apiKey", out var k) && !string.IsNullOrWhiteSpace(k) ? k : throw new AiUnavailableException("AI kaliti kiritilmagan");

    /// <summary>Bo'sh yoki faqat bo'shliqdan iborat model nomi "berilmagan" hisoblanadi (masalan, Ai__Model= bo'sh muhit o'zgaruvchisi).</summary>
    public static string Pick(string? model, string fallback) => string.IsNullOrWhiteSpace(model) ? fallback : model.Trim();

    public static string? Model(IReadOnlyDictionary<string, string> config) =>
        config.TryGetValue("model", out var m) && !string.IsNullOrWhiteSpace(m) ? m.Trim() : null;

    /// <summary>Provayder javob kodini foydalanuvchiga tushunarli xabarga aylantiradi (kalit va javob matni chiqmaydi).</summary>
    public static string Describe(HttpStatusCode code) => code switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Kalit noto'g'ri yoki ruxsati yo'q",
        HttpStatusCode.NotFound => "Model topilmadi (model nomini tekshiring)",
        HttpStatusCode.TooManyRequests => "Provayder limiti tugagan yoki juda ko'p so'rov",
        HttpStatusCode.PaymentRequired => "Provayder hisobida mablag' yetarli emas",
        HttpStatusCode.BadRequest => "Provayder so'rovni rad etdi (model yoki sozlamani tekshiring)",
        _ => $"Provayder xato qaytardi ({(int)code})",
    };

    public static async Task<JsonDocument> Send(HttpClient http, HttpRequestMessage req, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(Timeout);
        HttpResponseMessage res;
        try { res = await http.SendAsync(req, cts.Token); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new AiUnavailableException("AI xizmatiga ulanib bo'lmadi", e); }
        using (res)
        {
            if (!res.IsSuccessStatusCode) throw new AiUnavailableException(Describe(res.StatusCode));
            try { return await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token); }
            catch (JsonException) { throw new AiUnavailableException("Provayder javobini o'qib bo'lmadi"); }
        }
    }

    public static async Task<string?> Probe(HttpClient http, HttpRequestMessage req, CancellationToken ct)
    {
        try { (await Send(http, req, ct)).Dispose(); return null; }
        catch (AiUnavailableException e) { return e.Message; }
    }
}

/// <summary>Google Gemini (generateContent). Kalit sarlavhada yuboriladi — URL'ga qo'yilmaydi.</summary>
public sealed class GeminiAdapter(IHttpClientFactory f) : IAiAdapter
{
    public string Provider => "ai_gemini";
    public string DefaultModel => "gemini-3.5-flash-lite"; // bepul tarifda flash ≈20 so'rov/kun; lite ancha ko'p va tezroq
    private const string Base = "https://generativelanguage.googleapis.com/v1beta/models";

    public async Task<string> GenerateJson(string apiKey, string? model, string system, string prompt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{Uri.EscapeDataString(AiHttp.Pick(model, DefaultModel))}:generateContent");
        req.Headers.Add("x-goog-api-key", apiKey);
        req.Content = JsonContent.Create(new
        {
            systemInstruction = new { parts = new[] { new { text = system } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = prompt } } } },
            generationConfig = new { responseMimeType = "application/json", temperature = 0.3, maxOutputTokens = 2048 },
        });
        using var doc = await AiHttp.Send(f.CreateClient(AiHttp.Client), req, ct);
        try { return doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? ""; }
        catch (Exception e) when (e is KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException) { throw new AiUnavailableException("AI javob qaytarmadi (xavfsizlik filtri yoki bo'sh javob)"); }
    }

    public Task<string?> Test(IReadOnlyDictionary<string, string> config, IReadOnlyDictionary<string, string> secrets, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/{Uri.EscapeDataString(AiHttp.Model(config) ?? DefaultModel)}");
        req.Headers.Add("x-goog-api-key", AiHttp.Key(secrets));
        return AiHttp.Probe(f.CreateClient(AiHttp.Client), req, ct);
    }
}

/// <summary>OpenAI Chat Completions (JSON rejimi).</summary>
public sealed class OpenAiAdapter(IHttpClientFactory f) : IAiAdapter
{
    public string Provider => "ai_openai";
    public string DefaultModel => "gpt-5-mini";
    private const string Base = "https://api.openai.com/v1";

    public async Task<string> GenerateJson(string apiKey, string? model, string system, string prompt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/chat/completions");
        req.Headers.Authorization = new("Bearer", apiKey);
        req.Content = JsonContent.Create(new
        {
            model = AiHttp.Pick(model, DefaultModel),
            messages = new object[] { new { role = "system", content = system }, new { role = "user", content = prompt } },
            response_format = new { type = "json_object" },
            max_completion_tokens = 4096,
        });
        using var doc = await AiHttp.Send(f.CreateClient(AiHttp.Client), req, ct);
        try { return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? ""; }
        catch (Exception e) when (e is KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException) { throw new AiUnavailableException("AI javob qaytarmadi"); }
    }

    public Task<string?> Test(IReadOnlyDictionary<string, string> config, IReadOnlyDictionary<string, string> secrets, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/models/{Uri.EscapeDataString(AiHttp.Model(config) ?? DefaultModel)}");
        req.Headers.Authorization = new("Bearer", AiHttp.Key(secrets));
        return AiHttp.Probe(f.CreateClient(AiHttp.Client), req, ct);
    }
}

/// <summary>Anthropic Claude — rasmiy C# SDK orqali. Javob JSON sxema bilan cheklanadi (structured outputs).</summary>
public sealed class ClaudeAdapter(IHttpClientFactory f) : IAiAdapter
{
    public string Provider => "ai_claude";
    public string DefaultModel => "claude-opus-5-5";

    // Server tomonidagi zaxira model (xavfsizlik filtri rad etsa) faqat shu modellarda mavjud
    private static readonly HashSet<string> FallbackModels = ["claude-fable-5-2", "claude-fable-5-1", "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5"];

    private static readonly Dictionary<string, JsonElement> Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""
        {"type":"object","additionalProperties":false,"required":["summary","nextSteps","risks"],
         "properties":{"summary":{"type":"string"},"nextSteps":{"type":"array","items":{"type":"string"}},"risks":{"type":"array","items":{"type":"string"}}}}
        """)!;

    private AnthropicClient Client(string apiKey) =>
        new() { ApiKey = apiKey, HttpClient = f.CreateClient(AiHttp.Client), Timeout = AiHttp.Timeout, MaxRetries = 1 };

    public async Task<string> GenerateJson(string apiKey, string? model, string system, string prompt, CancellationToken ct)
    {
        var m = AiHttp.Pick(model, DefaultModel);
        var fallback = FallbackModels.Contains(m);
        var p = new Beta::MessageCreateParams
        {
            Model = m,
            MaxTokens = 16000,
            System = system,
            Messages = [new Beta::BetaUserMessageParam { Content = prompt }],
            OutputConfig = new Beta::BetaOutputConfig { Format = new Beta::BetaJsonOutputFormat { Schema = Schema } },
        };
        if (fallback) p = p with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Beta::Default() };
        Beta::BetaMessage res;
        try { res = await Client(apiKey).Beta.Messages.Create(p, ct); }
        catch (AnthropicUnauthorizedException) { throw new AiUnavailableException(AiHttp.Describe(HttpStatusCode.Unauthorized)); }
        catch (AnthropicRateLimitException) { throw new AiUnavailableException(AiHttp.Describe(HttpStatusCode.TooManyRequests)); }
        catch (AnthropicApiException e) { throw new AiUnavailableException(e is Anthropic4xxException ? AiHttp.Describe(HttpStatusCode.BadRequest) : "AI xizmati vaqtincha ishlamayapti"); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { throw new AiUnavailableException("AI xizmatiga ulanib bo'lmadi"); }
        if (res.StopReason == "refusal") throw new AiUnavailableException("AI bu so'rovga javob berishdan bosh tortdi");
        var text = string.Concat(res.Content.Select(b => b.Value).OfType<Beta::BetaTextBlock>().Select(t => t.Text));
        return string.IsNullOrWhiteSpace(text) ? throw new AiUnavailableException("AI javob qaytarmadi") : text;
    }

    public async Task<string?> Test(IReadOnlyDictionary<string, string> config, IReadOnlyDictionary<string, string> secrets, CancellationToken ct)
    {
        try { await Client(AiHttp.Key(secrets)).Models.Retrieve(new Anthropic.Models.Models.ModelRetrieveParams { ModelID = AiHttp.Model(config) ?? DefaultModel }, ct); return null; }
        catch (AnthropicUnauthorizedException) { return AiHttp.Describe(HttpStatusCode.Unauthorized); }
        catch (Anthropic4xxException) { return AiHttp.Describe(HttpStatusCode.NotFound); }
        catch (AnthropicApiException) { return "AI xizmati vaqtincha ishlamayapti"; }
        catch (AiUnavailableException e) { return e.Message; }
    }
}

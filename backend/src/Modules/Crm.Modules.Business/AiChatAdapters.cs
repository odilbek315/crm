using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace Crm.Modules.Business;

/// <summary>Chat vositasi (function calling): nomi, tavsifi va JSON Schema ko'rinishidagi parametrlari.</summary>
/// <summary>Platforma AI kvotasi tugadi (code: ai_rate_limited | ai_org_rate_limited).</summary>
public sealed class AiQuotaException(string message, string code) : Exception(message) { public string Code { get; } = code; }

public sealed record AiChatTool(string Name, string Description, JsonElement Parameters);

/// <summary>Suhbat tarixidagi bitta xabar: role = user | assistant.</summary>
public sealed record AiChatMessage(string Role, string Text);

/// <summary>Model chaqirgan vositani bajaradi va natijani JSON matn ko'rinishida qaytaradi.</summary>
public delegate Task<string> AiToolExecutor(string name, JsonElement args, CancellationToken ct);

/// <summary>
/// Vositali chat: har provayder o'z formatida tsiklni yuritadi (model → vosita → natija → model ...) va oxirgi matnni qaytaradi.
/// Tsikl ichidagi provayderga xos qismlar (Gemini thoughtSignature, Claude tool_use bloklari) o'zgartirilmasdan qaytariladi.
/// </summary>
public interface IAiChat
{
    string Provider { get; }
    string DefaultModel { get; }
    /// <param name="beforeRequest">Har bir provayder so'rovidan oldin chaqiriladi (masalan platforma kvotasi; rad etsa istisno tashlaydi).</param>
    Task<string> Run(string apiKey, string? model, string system, IReadOnlyList<AiChatMessage> history, IReadOnlyList<AiChatTool> tools, AiToolExecutor exec, Action? beforeRequest, CancellationToken ct);
}

internal static class AiChatLimits
{
    /// <summary>So'rov tanasi HTML emas: kirill/apostrof \uXXXX ga aylantirilmaydi (token tejaladi).</summary>
    public static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public const int MaxSteps = 8;
    public const string TooManySteps = "So'rov juda ko'p qadam talab qildi. Savolni aniqroq yoki qismlarga bo'lib bering.";
}

/// <summary>Google Gemini generateContent + functionDeclarations.</summary>
public sealed class GeminiChat(IHttpClientFactory f) : IAiChat
{
    public string Provider => "ai_gemini";
    public string DefaultModel => "gemini-3.5-flash-lite"; // bepul tarifda flash ≈20 so'rov/kun; lite ancha ko'p va tezroq
    private const string Base = "https://generativelanguage.googleapis.com/v1beta/models";

    public async Task<string> Run(string apiKey, string? model, string system, IReadOnlyList<AiChatMessage> history, IReadOnlyList<AiChatTool> tools, AiToolExecutor exec, Action? beforeRequest, CancellationToken ct)
    {
        var contents = new JsonArray();
        foreach (var m in history)
            contents.Add(new JsonObject { ["role"] = m.Role == "assistant" ? "model" : "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = m.Text }) });
        var decl = new JsonArray();
        foreach (var t in tools)
            decl.Add(new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parametersJsonSchema"] = JsonNode.Parse(t.Parameters.GetRawText()) });
        var http = f.CreateClient(AiHttp.Client);
        for (var step = 0; step < AiChatLimits.MaxSteps; step++)
        {
            beforeRequest?.Invoke();
            var body = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
                ["contents"] = contents.DeepClone(),
                ["generationConfig"] = new JsonObject { ["temperature"] = 0.3, ["maxOutputTokens"] = 8192 },
            };
            if (decl.Count > 0) body["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = decl.DeepClone() });
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{Uri.EscapeDataString(AiHttp.Pick(model, DefaultModel))}:generateContent");
            req.Headers.Add("x-goog-api-key", apiKey);
            req.Content = new StringContent(body.ToJsonString(AiChatLimits.Json), System.Text.Encoding.UTF8, "application/json");
            using var doc = await AiHttp.Send(http, req, ct);
            if (!doc.RootElement.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0
                || !cands[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts))
                throw new AiUnavailableException("AI javob qaytarmadi (xavfsizlik filtri yoki bo'sh javob)");
            var calls = new List<(string Name, string? Id, JsonElement Args)>();
            var text = new System.Text.StringBuilder();
            foreach (var p in parts.EnumerateArray())
            {
                if (p.TryGetProperty("functionCall", out var fc))
                    calls.Add((fc.GetProperty("name").GetString() ?? "", fc.TryGetProperty("id", out var id) ? id.GetString() : null,
                        fc.TryGetProperty("args", out var a) ? a.Clone() : JsonDocument.Parse("{}").RootElement.Clone()));
                else if (p.TryGetProperty("text", out var tx) && !(p.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True))
                    text.Append(tx.GetString());
            }
            if (calls.Count == 0) return text.ToString().Trim();
            contents.Add(JsonNode.Parse(content.GetRawText())); // thoughtSignature shu yerda — o'zgartirilmaydi
            var responses = new JsonArray();
            foreach (var (name, id, args) in calls)
            {
                var result = await exec(name, args, ct);
                var fr = new JsonObject { ["name"] = name, ["response"] = new JsonObject { ["result"] = JsonNode.Parse(result) } };
                if (id is not null) fr["id"] = id;
                responses.Add(new JsonObject { ["functionResponse"] = fr });
            }
            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }
        return AiChatLimits.TooManySteps;
    }
}

/// <summary>OpenAI Chat Completions + tools.</summary>
public sealed class OpenAiChat(IHttpClientFactory f) : IAiChat
{
    public string Provider => "ai_openai";
    public string DefaultModel => "gpt-5-mini";
    private const string Base = "https://api.openai.com/v1";

    public async Task<string> Run(string apiKey, string? model, string system, IReadOnlyList<AiChatMessage> history, IReadOnlyList<AiChatTool> tools, AiToolExecutor exec, Action? beforeRequest, CancellationToken ct)
    {
        var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system });
        foreach (var m in history) messages.Add(new JsonObject { ["role"] = m.Role == "assistant" ? "assistant" : "user", ["content"] = m.Text });
        var fns = new JsonArray();
        foreach (var t in tools)
            fns.Add(new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.Parameters.GetRawText()) } });
        var http = f.CreateClient(AiHttp.Client);
        for (var step = 0; step < AiChatLimits.MaxSteps; step++)
        {
            beforeRequest?.Invoke();
            var body = new JsonObject { ["model"] = AiHttp.Pick(model, DefaultModel), ["messages"] = messages.DeepClone(), ["max_completion_tokens"] = 4096 };
            if (fns.Count > 0) body["tools"] = fns.DeepClone();
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/chat/completions");
            req.Headers.Authorization = new("Bearer", apiKey);
            req.Content = new StringContent(body.ToJsonString(AiChatLimits.Json), System.Text.Encoding.UTF8, "application/json");
            using var doc = await AiHttp.Send(http, req, ct);
            JsonElement msg;
            try { msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message"); }
            catch (Exception e) when (e is KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException) { throw new AiUnavailableException("AI javob qaytarmadi"); }
            if (!msg.TryGetProperty("tool_calls", out var tcs) || tcs.ValueKind != JsonValueKind.Array || tcs.GetArrayLength() == 0)
                return (msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "")?.Trim() ?? "";
            messages.Add(JsonNode.Parse(msg.GetRawText()));
            foreach (var tc in tcs.EnumerateArray())
            {
                var fn = tc.GetProperty("function");
                JsonElement args;
                try { args = JsonDocument.Parse(fn.GetProperty("arguments").GetString() ?? "{}").RootElement.Clone(); }
                catch (JsonException) { args = JsonDocument.Parse("{}").RootElement.Clone(); }
                var result = await exec(fn.GetProperty("name").GetString() ?? "", args, ct);
                messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = tc.GetProperty("id").GetString(), ["content"] = result });
            }
        }
        return AiChatLimits.TooManySteps;
    }
}

/// <summary>Anthropic Claude — rasmiy C# SDK, Messages API + client tools (qo'lda yuritiladigan tsikl).</summary>
public sealed class ClaudeChat(IHttpClientFactory f) : IAiChat
{
    public string Provider => "ai_claude";
    public string DefaultModel => "claude-opus-5-5";

    public async Task<string> Run(string apiKey, string? model, string system, IReadOnlyList<AiChatMessage> history, IReadOnlyList<AiChatTool> tools, AiToolExecutor exec, Action? beforeRequest, CancellationToken ct)
    {
        var client = new AnthropicClient { ApiKey = apiKey, HttpClient = f.CreateClient(AiHttp.Client), Timeout = AiHttp.Timeout, MaxRetries = 1 };
        List<MessageParam> messages = [];
        foreach (var m in history)
            messages.Add(m.Role == "assistant" ? new AssistantMessageParam { Content = m.Text } : new UserMessageParam { Content = m.Text });
        List<ToolUnion> defs = [];
        foreach (var t in tools)
        {
            var props = t.Parameters.TryGetProperty("properties", out var p)
                ? p.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone()) : new Dictionary<string, JsonElement>();
            List<string> req = t.Parameters.TryGetProperty("required", out var r) ? [.. r.EnumerateArray().Select(x => x.GetString()!)] : [];
            defs.Add(new Tool { Name = t.Name, Description = t.Description, InputSchema = new() { Properties = props, Required = req } });
        }
        for (var step = 0; step < AiChatLimits.MaxSteps; step++)
        {
            beforeRequest?.Invoke();
            Message res;
            try
            {
                res = await client.Messages.Create(new MessageCreateParams
                {
                    Model = AiHttp.Pick(model, DefaultModel),
                    MaxTokens = 16000,
                    System = system,
                    Messages = messages,
                    Tools = defs,
                }, ct);
            }
            catch (AnthropicUnauthorizedException) { throw new AiUnavailableException(AiHttp.Describe(HttpStatusCode.Unauthorized)); }
            catch (AnthropicRateLimitException) { throw new AiUnavailableException(AiHttp.Describe(HttpStatusCode.TooManyRequests)); }
            catch (AnthropicApiException e) { throw new AiUnavailableException(e is Anthropic4xxException ? AiHttp.Describe(HttpStatusCode.BadRequest) : "AI xizmati vaqtincha ishlamayapti"); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { throw new AiUnavailableException("AI xizmatiga ulanib bo'lmadi"); }

            var stop = res.StopReason?.Value();
            if (stop == StopReason.Refusal) throw new AiUnavailableException("AI bu so'rovga javob berishdan bosh tortdi");
            List<ToolUseBlock> uses = [];
            var text = new System.Text.StringBuilder();
            foreach (var b in res.Content)
            {
                if (b.TryPickToolUse(out var u)) uses.Add(u);
                else if (b.TryPickText(out var tb)) text.Append(tb.Text);
            }
            if (stop == StopReason.MaxTokens && uses.Count > 0) throw new AiUnavailableException("AI javobi chala qoldi");
            if (stop != StopReason.ToolUse || uses.Count == 0) return text.ToString().Trim();
            messages.Add(new AssistantMessageParam { Content = res.Content.Select(b => new ContentBlockParam(b.Json)).ToList() });
            List<ContentBlockParam> results = [];
            foreach (var u in uses)
            {
                var args = JsonSerializer.SerializeToElement(u.Input);
                results.Add(new ToolResultBlockParam { ToolUseID = u.ID, Content = await exec(u.Name, args, ct) });
            }
            messages.Add(new UserMessageParam { Content = results });
        }
        return AiChatLimits.TooManySteps;
    }
}

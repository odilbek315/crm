using System.Net;
using System.Text.RegularExpressions;
using Crm.Infrastructure;
using Crm.SharedKernel;
using Crm.Modules.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Crm.IntegrationTests;

public sealed class CapturingMail : IEmailSender
{
    public sealed record Msg(string To, string Subject, string Body);
    private readonly List<Msg> _all = [];
    public List<Msg> All { get { lock (_all) return [.. _all]; } }
    public Task Send(string to, string subject, string textBody, CancellationToken ct = default)
    { lock (_all) _all.Add(new(to, subject, textBody)); return Task.CompletedTask; }
    public string Token(string to)
    {
        var m = All.LastOrDefault(x => string.Equals(x.To, to, StringComparison.OrdinalIgnoreCase) && x.Body.Contains("token="))
            ?? throw new InvalidOperationException("Token bilan xat topilmadi: " + to);
        return Regex.Match(m.Body, "token=([A-Za-z0-9_-]+)").Groups[1].Value;
    }
    public int Count(string to) => All.Count(x => string.Equals(x.To, to, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Serilog hodisalarini yozib oladi (loglarda sir yo'qligini tekshirish uchun).</summary>
public sealed class CapturingLogs : Serilog.Core.ILogEventSink
{
    private readonly List<string> _all = [];
    public List<string> All { get { lock (_all) return [.. _all]; } }
    public void Emit(Serilog.Events.LogEvent e)
    {
        var text = e.RenderMessage() + " " + string.Join(" ", e.Properties.Select(p => p.Value.ToString())) + " " + e.Exception;
        lock (_all) _all.Add(text);
    }
}

public sealed class FakeRates : Crm.Modules.Business.IRateSource
{
    public List<Crm.Modules.Business.CbuRate> List = [];
    public Task<IReadOnlyList<Crm.Modules.Business.CbuRate>> Fetch(CancellationToken ct) => Task.FromResult<IReadOnlyList<Crm.Modules.Business.CbuRate>>(List);
}

public sealed class FakeAi : Crm.Modules.Business.IAiProvider
{
    public int Calls; public string? LastPrompt; public bool Fail;
    public Task<string> GenerateJson(string system, string prompt, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls); LastPrompt = prompt;
        if (Fail) throw new Crm.Modules.Business.AiUnavailableException("AI xizmatiga ulanib bo'lmadi");
        return Task.FromResult("{\"summary\":\"Sinov xulosa\",\"nextSteps\":[\"Qo'ng'iroq qiling\"],\"risks\":[]}");
    }
}

/// <summary>Webhook so'rovlarini tashqariga chiqarmay ushlab oladi.</summary>
public sealed class FakeHooks : HttpMessageHandler
{
    public sealed record Req(string Url, string Body, Dictionary<string, string> Headers);
    private readonly List<Req> _all = [];
    public List<Req> All { get { lock (_all) return [.. _all]; } }
    public HttpStatusCode Status = HttpStatusCode.OK;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
        lock (_all) _all.Add(new(r.RequestUri!.ToString(), body, r.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value))));
        return new HttpResponseMessage(Status);
    }
    protected override void Dispose(bool disposing) { } // fabrika qayta ishlatadi
}

/// <summary>ClamAV o'rniga: EICAR sinov satrini "zararli" deb topadi; Unreachable — antivirus ishlamayotganini taqlid qiladi.</summary>
public sealed class FakeMalwareScanner : Crm.Infrastructure.Uploads.IMalwareScanner
{
    public static readonly byte[] Eicar = "X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*"u8.ToArray();
    public volatile bool Unreachable;
    public int Scans;
    public async Task<Crm.Infrastructure.Uploads.ScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        Interlocked.Increment(ref Scans);
        if (Unreachable) return new(Crm.Infrastructure.Uploads.ScanStatus.Error, "unreachable");
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        return ms.ToArray().AsSpan().IndexOf(Eicar) >= 0
            ? new(Crm.Infrastructure.Uploads.ScanStatus.Infected, "Eicar-Test-Signature")
            : Crm.Infrastructure.Uploads.ScanResult.Clean;
    }
    public Task<bool> PingAsync(CancellationToken ct) => Task.FromResult(!Unreachable);
}

public class TestingFactory : WebApplicationFactory<Program>
{
    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "crm-test-files-" + Guid.NewGuid().ToString("N"));
    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseEnvironment("Testing");
        b.UseSetting("Notifications:PollSeconds", "0"); // testlar navbatni qo'lda ishlatadi
        b.UseSetting("Rates:PollSeconds", "0");
        b.UseSetting("Webhooks:PollSeconds", "0");
        b.UseSetting("Automation:PollSeconds", "0");
        b.UseSetting("DataExport:PollSeconds", "0");
        b.UseSetting("DataRights:PollSeconds", "0");
        b.UseSetting("Chat:SweepSeconds", "0");
        // Har fabrika uchun alohida fayl ildizi (testlar bir-birining fayllarini ko'rmaydi)
        b.UseSetting("Storage:Local:Root", StorageRoot);
        b.UseSetting("Storage:TempDir", Path.Combine(StorageRoot, "_tmp"));
        b.UseSetting("Platform:AdminEmails", PlatformAdminEmail);
        b.UseSetting("Payments:Payme:MerchantId", "test-merchant");
        b.UseSetting("Payments:Payme:Key", "payme-test-key");
        b.UseSetting("Payments:Click:ServiceId", "111");
        b.UseSetting("Payments:Click:MerchantId", "222");
        b.UseSetting("Payments:Click:SecretKey", "click-secret");
        b.UseSetting("Eskiz:ApiBase", "https://eskiz.test/api");
        b.UseSetting("Ai:GeminiApiKey", "platform-test-key"); // AI chat platforma Gemini'si (HTTP soxta ishlovchiga boradi)
        b.UseSetting("Auth:AllowedOrigins:0", ApiClient.Origin);
        b.UseSetting("Public:ApiBaseUrl", "https://crm.example.test");
        b.UseSetting("PublicForms:RateLimitPerMinute", "1000");
        b.UseSetting("Auth:BackgroundMail", "false"); // xatlar so'rov ichida (testlar darhol tekshiradi)
        b.UseSetting("Auth:LoginFailuresPerIp", "100000"); // testlar bitta IP'dan; alohida test past chegarani tekshiradi
        b.UseSetting("Auth:LoginFailuresPerAccount", "1000");
        b.UseSetting("ApiKeys:FailedPerMinutePerIp", "100000");
        b.UseSetting("Antivirus:Mode", "required"); // haqiqiy rejim; skaner — soxta (FakeMalwareScanner)
        b.ConfigureServices(sv =>
        {
            sv.RemoveAll<IEmailSender>();
            sv.AddSingleton(Mail);
            sv.AddSingleton<IEmailSender>(Mail);
            sv.RemoveAll<Crm.Modules.Business.IRateSource>(); // testlar tashqariga chiqmaydi
            sv.AddSingleton<Crm.Modules.Business.IRateSource>(Rates);
            sv.RemoveAll<Crm.Modules.Business.IAiProvider>();
            sv.AddSingleton<Crm.Modules.Business.IAiProvider>(Ai);
            sv.AddHttpClient("webhooks").ConfigurePrimaryHttpMessageHandler(() => Hooks);
            sv.AddHttpClient("ai").ConfigurePrimaryHttpMessageHandler(() => AiHttp);
            sv.AddHttpClient("telegram").ConfigurePrimaryHttpMessageHandler(() => AiHttp);
            sv.AddHttpClient("pbx").ConfigurePrimaryHttpMessageHandler(() => Hooks);
            sv.AddHttpClient("eskiz").ConfigurePrimaryHttpMessageHandler(() => AiHttp);
            sv.AddHttpClient("captcha").ConfigurePrimaryHttpMessageHandler(() => AiHttp);
            sv.AddSingleton<Serilog.Core.ILogEventSink>(Logs);
            sv.RemoveAll<Crm.Infrastructure.Uploads.IMalwareScanner>();
            sv.AddSingleton<Crm.Infrastructure.Uploads.IMalwareScanner>(Scanner);
        });
    }
    public CapturingMail Mail { get; } = new();
    public FakeAi Ai { get; } = new();
    public FakeRates Rates { get; } = new();
    public FakeHooks Hooks { get; } = new();
    public FakeAiHttp AiHttp { get; } = new();
    public CapturingLogs Logs { get; } = new();
    public FakeMalwareScanner Scanner { get; } = new();
    /// <summary>Har bir fabrika nusxasi uchun alohida platforma admini emaili.</summary>
    public string PlatformAdminEmail { get; } = $"platform-{Guid.NewGuid():N}@example.test";
}

/// <summary>Haqiqiy PostgreSQL (Testcontainers) bilan to'liq API. Migratsiyalar migrator roli bilan, ilova crm_app roli bilan ulanadi.</summary>
public class DbApiFactory : TestingFactory, IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16").Build();
    private string _appCs = "";

    /// <summary>Test uchun superuser orqali to'g'ridan-to'g'ri SQL (siyosatni chetlab o'tadi).</summary>
    /// <summary>Superuser ulanishi (poyga testlari uchun — tranzaksiyani ochiq ushlab turish).</summary>
    public NpgsqlConnection AdminConnection() => new(_pg.GetConnectionString());

    public async Task<object?> Scalar(string sql)
    {
        await using var c = new NpgsqlConnection(_pg.GetConnectionString());
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        return await cmd.ExecuteScalarAsync();
    }

    public async Task Sql(string sql)
    {
        await using var c = new NpgsqlConnection(_pg.GetConnectionString());
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }
    public virtual int RateLimit => 10000;

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        var pw = "t-" + Guid.NewGuid().ToString("N");
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/migrations"));
        Migrator.Run(_pg.GetConnectionString(), dir, pw);
        _appCs = new NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { Username = "crm_app", Password = pw }.ConnectionString;
    }

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder b)
    {
        base.ConfigureWebHost(b);
        b.UseSetting("ConnectionStrings:App", _appCs);
        b.UseSetting("Auth:AllowedOrigins:0", ApiClient.Origin);
        b.UseSetting("Auth:RateLimitPerMinute", RateLimit.ToString());
        b.UseSetting("Chat:RevalidateSeconds", "1");
        b.UseSetting("Auth:SigningKey", "test-signing-key-test-signing-key-0123456789");
    }

    async Task IAsyncLifetime.DisposeAsync() => await _pg.DisposeAsync();
}

/// <summary>AI provayderlari (Gemini/OpenAI/Anthropic) o'rniga javob beradi; so'rovlarni yozib oladi.</summary>
public sealed class FakeAiHttp : HttpMessageHandler
{
    public sealed record Req(string Method, string Url, string Body, Dictionary<string, string> Headers);
    private readonly List<Req> _all = [];
    public List<Req> All { get { lock (_all) return [.. _all]; } }
    public HttpStatusCode Status = HttpStatusCode.OK;
    public string Json = "{\"summary\":\"Mijoz kaliti xulosasi\",\"nextSteps\":[\"Taklif yuboring\"],\"risks\":[]}";
    /// <summary>AI provayderlariga keyingi POST javoblari (navbat bo'yicha); bo'sh bo'lsa — odatiy javob.</summary>
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> Script = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
        var headers = r.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
        lock (_all) _all.Add(new(r.Method.Method, r.RequestUri!.ToString(), body, headers));
        if (Status != HttpStatusCode.OK)
            return new HttpResponseMessage(Status) { Content = new StringContent("{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"bad\"}}", System.Text.Encoding.UTF8, "application/json") };
        var text = System.Text.Json.JsonSerializer.Serialize(Json);
        var host = r.RequestUri.Host; var path = r.RequestUri.AbsolutePath;
        if (r.Method == HttpMethod.Post && host is "generativelanguage.googleapis.com" or "api.openai.com" or "api.anthropic.com" && Script.TryDequeue(out var scripted))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(scripted, System.Text.Encoding.UTF8, "application/json") };
        var json = (host, r.Method.Method) switch
        {
            ("generativelanguage.googleapis.com", "POST") => $"{{\"candidates\":[{{\"content\":{{\"parts\":[{{\"text\":{text}}}]}}}}]}}",
            ("api.openai.com", "POST") => $"{{\"choices\":[{{\"message\":{{\"role\":\"assistant\",\"content\":{text}}}}}]}}",
            ("api.anthropic.com", "POST") => $"{{\"id\":\"msg_test\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-opus-5-5\",\"content\":[{{\"type\":\"text\",\"text\":{text}}}],\"stop_reason\":\"end_turn\",\"stop_sequence\":null,\"usage\":{{\"input_tokens\":10,\"output_tokens\":10}}}}",
            ("eskiz.test", "POST") when path.EndsWith("/auth/login") => body.Contains("bad-pass") ? null! : "{\"message\":\"token_generated\",\"data\":{\"token\":\"eskiz-jwt\"}}",
            ("eskiz.test", "POST") => "{\"id\":\"sms-1\",\"status\":\"waiting\"}",
            ("challenges.cloudflare.com", "POST") => body.Contains("response=ok-token") ? "{\"success\":true}" : "{\"success\":false,\"error-codes\":[\"invalid-input-response\"]}",
            ("api.telegram.org", _) => "{\"ok\":true,\"result\":{\"id\":1,\"is_bot\":true,\"username\":\"test_crm_bot\"}}",
            ("api.anthropic.com", "GET") => $"{{\"id\":\"{path.Split('/').Last()}\",\"type\":\"model\",\"display_name\":\"Test\",\"created_at\":\"2026-01-01T00:00:00Z\"}}",
            _ => "{\"id\":\"model\"}",
        };
        if (json is null) return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"message\":\"Invalid\"}") };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
    }
}

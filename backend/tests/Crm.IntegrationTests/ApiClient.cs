using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crm.IntegrationTests;

/// <summary>Brauzerga o'xshash mijoz: cookie saqlaydi, Origin va X-CSRF-Token yuboradi.</summary>
public sealed class ApiClient
{
    public const string Origin = "https://app.test";
    public HttpClient Http { get; }
    public CookieContainer Jar { get; }
    public string? Csrf { get; private set; }

    private ApiClient(HttpClient h, CookieContainer jar) { Http = h; Jar = jar; }

    public static async Task<ApiClient> Create(WebApplicationFactory<Program> f, bool fetchCsrf = true)
    {
        var jar = new CookieContainer();
        var http = f.CreateDefaultClient(new Uri("https://localhost"), new JarHandler(jar));
        var c = new ApiClient(http, jar);
        if (fetchCsrf)
            c.Csrf = (await c.Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf")).GetProperty("token").GetString();
        return c;
    }

    public Task<HttpResponseMessage> Post(string url, object? body = null, bool csrf = true, string? origin = Origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        { Content = body is null ? null : JsonContent.Create(body) };
        if (origin is not null) req.Headers.Add("Origin", origin);
        if (csrf && Csrf is not null) req.Headers.Add("X-CSRF-Token", Csrf);
        return Http.SendAsync(req);
    }

    public Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null)
    {
        var req = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        req.Headers.Add("Origin", Origin);
        if (Csrf is not null) req.Headers.Add("X-CSRF-Token", Csrf);
        return Http.SendAsync(req);
    }

    /// <summary>Xom tana (masalan, rasm) bilan so'rov — CSRF va Origin bilan.</summary>
    public Task<HttpResponseMessage> SendRaw(HttpMethod method, string url, byte[] body, string contentType)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        var req = new HttpRequestMessage(method, url) { Content = content };
        req.Headers.Add("Origin", Origin);
        if (Csrf is not null) req.Headers.Add("X-CSRF-Token", Csrf);
        return Http.SendAsync(req);
    }

    public Task<HttpResponseMessage> Patch(string url, object body) => Send(HttpMethod.Patch, url, body);
    public Task<HttpResponseMessage> Put(string url, object body) => Send(HttpMethod.Put, url, body);
    public Task<HttpResponseMessage> Delete(string url) => Send(HttpMethod.Delete, url);

    public Task<HttpResponseMessage> Get(string url) => Http.GetAsync(url);

    public static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonSerializer.Deserialize<JsonElement>(await r.Content.ReadAsStringAsync());
}

/// <summary>Oddiy cookie qutisi: Secure/Path qoidalariga CookieContainer rioya qiladi.</summary>
public sealed class JarHandler(CookieContainer jar) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var uri = req.RequestUri!.IsAbsoluteUri ? req.RequestUri : new Uri(new Uri("https://localhost"), req.RequestUri);
        var existing = req.Headers.Contains("Cookie") ? string.Join("; ", req.Headers.GetValues("Cookie")) : "";
        var stored = jar.GetCookieHeader(uri);
        req.Headers.Remove("Cookie");
        var all = string.Join("; ", new[] { existing, stored }.Where(x => x.Length > 0));
        if (all.Length > 0) req.Headers.TryAddWithoutValidation("Cookie", all);
        var res = await base.SendAsync(req, ct);
        if (res.Headers.TryGetValues("Set-Cookie", out var sc))
            foreach (var h in sc) jar.SetCookies(uri, h);
        return res;
    }
}

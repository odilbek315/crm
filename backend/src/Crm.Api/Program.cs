using System.Text.Json;
using Crm.Infrastructure.Uploads;
using Crm.Modules.Access;
using Crm.Modules.Business;
using Crm.Modules.Chat;
using Crm.Modules.Identity;
using Serilog;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);

// `dotnet Crm.Api.dll migrate` — migratsiyalarni migrator roli bilan qo'llab chiqib ketadi (ilova roli bilan emas)
if (args.Contains("migrate"))
{
    var migratorCs = builder.Configuration.GetConnectionString("Migrator") ?? throw new InvalidOperationException("ConnectionStrings__Migrator sozlanmagan");
    var appPw = builder.Configuration["Auth:AppRolePassword"] ?? throw new InvalidOperationException("Auth__AppRolePassword sozlanmagan");
    Crm.Infrastructure.Migrator.Run(migratorCs, builder.Configuration["Migrations:Dir"] ?? "db/migrations", appPw);
    return;
}

builder.Host.UseSerilog((ctx, services, cfg) => cfg
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    // HttpClient Information darajasida so'rov URL'ini yozadi (tashqi xizmat tokeni yo'lda/so'rovda bo'lishi mumkin)
    .MinimumLevel.Override("System.Net.Http.HttpClient", Serilog.Events.LogEventLevel.Warning)
    .ReadFrom.Services(services) // DI'dagi qo'shimcha sinklar (masalan, testlarda loglarni tekshirish)
    .Enrich.FromLogContext()
    .WriteTo.Console(new Serilog.Formatting.Compact.CompactJsonFormatter())); // so'rov tanasi, sarlavha va tokenlar loglanmaydi

// Sirlar faqat muhit/sirlar manbasidan. Kodda zaxira qiymat yo'q: topilmasa ilova ishga tushmaydi.
var appDb = builder.Configuration.GetConnectionString("App");
if (string.IsNullOrWhiteSpace(appDb) && !builder.Environment.IsEnvironment("Testing"))
    throw new InvalidOperationException("ConnectionStrings__App sozlanmagan");
if (!string.IsNullOrWhiteSpace(appDb))
    builder.Services.AddSingleton(Npgsql.NpgsqlDataSource.Create(appDb));
var redisCs = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisCs))
    builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(StackExchange.Redis.ConnectionMultiplexer.Connect(redisCs));
builder.Services.AddOpenApi("v1");
builder.Services.AddIdentityModule(builder.Configuration, builder.Environment);
builder.Services.AddAccessModule();
builder.Services.AddBusinessModule();
builder.Services.AddIntegrations(builder.Configuration);
builder.Services.AddChatModule(builder.Configuration, builder.Environment);
Crm.Api.ErrorTracking.AddErrorTracking(builder); // ixtiyoriy: Sentry__Dsn berilsa (ErrorTracking.cs)
// Yuklash himoyasi (ClamAV + ichki tekshiruv + rasmni qayta kodlash) — hujjatlar va chat fayllari uchun umumiy
builder.Services.AddUploadSafety(builder.Configuration, builder.Environment);
builder.Services.AddDocumentStorage(builder.Configuration, builder.Environment);
builder.Services.AddDataRights(builder.Configuration);

builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
    o.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
    o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
    o.Limits.MinRequestBodyDataRate = new MinDataRate(240, TimeSpan.FromSeconds(10));
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<HttpExceptionHandler>();
builder.Services.AddHealthChecks();
builder.Services.AddRequestTimeouts(o => o.DefaultPolicy = new() { Timeout = TimeSpan.FromSeconds(15) });

// Teskari proksi (Caddy/nginx) ortida haqiqiy mijoz IP'si: faqat ko'rsatilgan tarmoqdan kelgan X-Forwarded-* ga ishoniladi.
// Sozlanmasa sarlavhalar e'tiborsiz (aks holda mijoz IP'ni soxtalashtirib so'rov chegarasini aylanib o'tardi).
var proxyNet = builder.Configuration["Proxy:TrustedNetwork"];
if (!string.IsNullOrWhiteSpace(proxyNet))
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxyNet));
        o.ForwardLimit = 1;
    });

var app = builder.Build();
if (!string.IsNullOrWhiteSpace(proxyNet)) app.UseForwardedHeaders();

app.UseExceptionHandler(); // ichki ma'lumot sizmaydi: ProblemDetails
app.Use(async (ctx, next) =>
{
    // Kestrel limitiga qo'shimcha: har muhitda (shu jumladan testda) amal qiladi. Fayl yuklash kabi endpointlar o'z
    // chegarasini metadata (IRequestSizeLimitMetadata) orqali beradi; qolganlari uchun 1 MB.
    var max = ctx.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata>()?.MaxRequestBodySize ?? 1 * 1024 * 1024;
    if (ctx.Request.ContentLength > max) { ctx.Response.StatusCode = 413; return; }
    var f = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (f is { IsReadOnly: false }) f.MaxRequestBodySize = max;
    else ctx.Request.Body = new LimitedReadStream(ctx.Request.Body, max); // Content-Length'siz (chunked) tanani ham cheklaydi
    await next();
});
app.UseStatusCodePages();
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["Referrer-Policy"] = "no-referrer";
    h["X-Frame-Options"] = "DENY";
    h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    h["Cache-Control"] = "no-store";
    await next();
});
app.UseRequestTimeouts();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseIdentityModule();

app.MapHealthChecks("/health/live");
app.MapGet("/health/ready", async (IServiceProvider sp, CancellationToken ct) =>
{
    try
    {
        if (sp.GetService<Npgsql.NpgsqlDataSource>() is { } ds)
        {
            await using var c = await ds.OpenConnectionAsync(ct);
            await using var cmd = new Npgsql.NpgsqlCommand("select 1", c);
            await cmd.ExecuteScalarAsync(ct);
        }
        if (sp.GetService<StackExchange.Redis.IConnectionMultiplexer>() is { } r)
            await r.GetDatabase().PingAsync();
        return Results.Ok(new { status = "ready" });
    }
    catch (Exception)
    {
        return Results.Json(new { status = "unavailable" }, statusCode: 503); // sabab tashqariga aytilmaydi
    }
});
if (!app.Environment.IsProduction()) app.MapOpenApi("/openapi/{documentName}.json");

var api = app.MapGroup("/api/v1");
api.MapGet("/ping", () => Results.Ok(new { pong = true }));
api.MapIdentity();
api.MapAccess();
api.MapBilling();
api.MapBusiness();
api.MapIntegrations();
api.MapLeadSources();
api.MapAutomation();
api.MapEInvoice();
api.MapPayments();
api.MapPlatform();
api.MapDocumentFiles();
api.MapDataRights();
api.MapChat();

app.Run();

public partial class Program;

/// <summary>Noto'g'ri so'rov (masalan, noma'lum JSON maydon) 500 emas, 4xx qaytaradi; boshqa xatolarda tafsilot yashiriladi.</summary>
public sealed class HttpExceptionHandler(IProblemDetailsService problems) : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        if (ex is not Microsoft.AspNetCore.Http.BadHttpRequestException bad) return false;
        ctx.Response.StatusCode = bad.StatusCode;
        return await problems.TryWriteAsync(new()
        {
            HttpContext = ctx,
            Exception = null,
            ProblemDetails = { Status = bad.StatusCode, Title = "Noto'g'ri so'rov" }
        });
    }
}

/// <summary>Belgilangan hajmdan oshgan tanani o'qishda 413 beradi.</summary>
public sealed class LimitedReadStream(Stream inner, long max) : Stream
{
    private long _read;
    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Count(await inner.ReadAsync(buffer, ct));
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Count(await inner.ReadAsync(buffer.AsMemory(offset, count), ct));
    private int Count(int n)
    {
        _read += n;
        if (_read > max) throw new Microsoft.AspNetCore.Http.BadHttpRequestException("So'rov tanasi juda katta", 413);
        return n;
    }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Crm.Infrastructure.Uploads;

public static class UploadSafetyExtensions
{
    /// <summary>
    /// Yuklash himoyasi: <see cref="IUploadGuard"/>, <see cref="IImageSanitizer"/>, ClamAV skaneri va sozlamalar.
    /// Bir necha modul chaqirsa ham bir marta ro'yxatga olinadi. Testlar <see cref="IMalwareScanner"/> ni almashtirishi mumkin.
    /// </summary>
    public static IServiceCollection AddUploadSafety(this IServiceCollection s, IConfiguration cfg, IHostEnvironment env)
    {
        if (s.Any(d => d.ServiceType == typeof(UploadSafetyMarker))) return s;
        s.AddSingleton<UploadSafetyMarker>();

        var av = cfg.GetSection("Antivirus").Get<AntivirusOptions>() ?? new AntivirusOptions();
        _ = av.ParsedMode; // noma'lum rejim — ishga tushishda darhol xato (jimgina "off" bo'lib qolmasin)
        if (av.Port is <= 0 or > 65535) throw new InvalidOperationException("Antivirus__Port noto'g'ri");
        if (string.IsNullOrWhiteSpace(av.Host)) throw new InvalidOperationException("Antivirus__Host bo'sh");
        var opt = cfg.GetSection("UploadSafety").Get<UploadSafetyOptions>() ?? new UploadSafetyOptions();

        s.TryAddSingleton(av);
        s.TryAddSingleton(opt);
        s.TryAddSingleton(sp => new FileInspector(sp.GetRequiredService<UploadSafetyOptions>()));
        s.TryAddSingleton<IMalwareScanner, ClamAvScanner>();
        s.TryAddSingleton<IUploadGuard, UploadGuard>();
        s.TryAddSingleton<IImageSanitizer>(sp => new ImageSanitizer(sp.GetRequiredService<UploadSafetyOptions>(), sp.GetRequiredService<ILogger<ImageSanitizer>>()));
        s.AddHostedService(sp => new UploadSafetyStartupCheck(av, sp.GetRequiredService<IMalwareScanner>(), env, sp.GetRequiredService<ILogger<UploadSafetyStartupCheck>>()));
        return s;
    }

    private sealed class UploadSafetyMarker;
}

/// <summary>
/// Ishga tushishda: antivirus o'chiq bo'lsa ogohlantiradi (Production'da — Error), ClamAV'ni fonda tekshiradi
/// (ishga tushishni to'xtatmaydi: CRM ClamAV'siz ham ishlaydi, faqat yuklashlar rad etiladi) va SkiaSharp native kutubxonasini sinaydi.
/// </summary>
internal sealed class UploadSafetyStartupCheck(AntivirusOptions av, IMalwareScanner scanner, IHostEnvironment env, ILogger<UploadSafetyStartupCheck> log)
    : IHostedService
{
    private readonly CancellationTokenSource _stop = new();

    public Task StartAsync(CancellationToken ct)
    {
        if (av.ParsedMode == AntivirusMode.Off)
        {
            if (env.IsProduction())
                log.LogError("XAVFSIZLIK: Antivirus__Mode=off Production muhitida — yuklangan fayllar antivirusdan O'TMAYDI. Antivirus__Mode=required qiling");
            else
                log.LogWarning("Antivirus o'chiq (Antivirus__Mode=off) — faqat lokal ishlab chiqish uchun");
        }
        else if (!env.IsEnvironment("Testing"))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (await scanner.PingAsync(_stop.Token))
                        log.LogInformation("ClamAV tayyor ({Host}:{Port})", av.Host, av.Port);
                    else
                        log.LogWarning("ClamAV javob bermayapti ({Host}:{Port}) — u ishga tushguncha fayl yuklashlar rad etiladi", av.Host, av.Port);
                }
                catch (OperationCanceledException) { }
            });
        }
        try
        {
            // Native kutubxona (libSkiaSharp) yo'q bo'lsa birinchi rasm yuklanganda emas, hozir bilinsin
            using var bmp = new SKBitmap(2, 2);
            using var img = SKImage.FromBitmap(bmp);
            using var enc = img.Encode(SKEncodedImageFormat.Webp, 80);
            if (enc is null || enc.Size == 0) log.LogError("SkiaSharp WebP kodlay olmadi — rasm yuklashlar ishlamaydi");
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
        {
            log.LogError(e, "SkiaSharp native kutubxonasi yuklanmadi — rasm yuklashlar ishlamaydi");
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        _stop.Cancel();
        return Task.CompletedTask;
    }
}

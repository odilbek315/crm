using Crm.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Crm.Modules.Chat;

/// <summary>Yuklangan, lekin 24 soat ichida yuborilmagan chat fayllarini va a'zosi qolmagan guruhlarni (baza + saqlash) o'chiradi. Chat:SweepSeconds (0 — o'chiq).</summary>
public sealed class ChatSweeper(IServiceProvider sp, IConfiguration cfg, ILogger<ChatSweeper> log) : BackgroundService
{
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Chat:SweepSeconds", 3600);
        if (seconds <= 0) return;
        PurgeTemp(TimeSpan.Zero); // ishga tushganda: oldingi jarayondan qolgan (ochiq) vaqtinchalik fayllar
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Chat: yuborilmagan fayllarni tozalab bo'lmadi"); }
        }
    }

    /// <summary>Vaqtinchalik yuklash papkasidagi eski fayllarni o'chiradi (jarayon to'satdan to'xtasa DeleteOnClose ishlamaydi).</summary>
    public int PurgeTemp(TimeSpan olderThan)
    {
        var dir = sp.GetRequiredService<ChatFileOptions>().WorkDir();
        var n = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
        {
            if (f.LastWriteTimeUtc > DateTime.UtcNow - olderThan) continue;
            try { f.Delete(); n++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return n;
    }

    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        PurgeTemp(ChatUploadLimiter.UploadTimeout + TimeSpan.FromMinutes(5));
        var store = sp.GetRequiredService<ChatStore>();
        var keys = await store.SweepPending(PendingLifetime, ct);
        keys.AddRange(await store.SweepEmptyGroups(ct)); // a'zosi qolmagan guruhlar (masalan, hammasi korxonadan ketgan)
        var storage = sp.GetRequiredService<IFileStorage>();
        foreach (var k in keys)
        {
            try { await storage.DeleteAsync(k, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Chat fayli saqlashdan o'chirilmadi"); }
        }
        return keys.Count;
    }
}

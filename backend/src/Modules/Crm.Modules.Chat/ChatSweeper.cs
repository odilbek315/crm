using Crm.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Crm.Modules.Chat;

/// <summary>Yuklangan, lekin 24 soat ichida yuborilmagan chat fayllarini (baza + saqlash) o'chiradi. Chat:SweepSeconds (0 — o'chiq).</summary>
public sealed class ChatSweeper(IServiceProvider sp, IConfiguration cfg, ILogger<ChatSweeper> log) : BackgroundService
{
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Chat:SweepSeconds", 3600);
        if (seconds <= 0) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Chat: yuborilmagan fayllarni tozalab bo'lmadi"); }
        }
    }

    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var keys = await sp.GetRequiredService<ChatStore>().SweepPending(PendingLifetime, ct);
        var storage = sp.GetRequiredService<IFileStorage>();
        foreach (var k in keys)
        {
            try { await storage.DeleteAsync(k, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Chat fayli saqlashdan o'chirilmadi"); }
        }
        return keys.Count;
    }
}

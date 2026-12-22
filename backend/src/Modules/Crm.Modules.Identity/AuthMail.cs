using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Crm.Modules.Identity;

/// <summary>
/// Autentifikatsiya xatlari (tasdiqlash, parol tiklash, "hisob mavjud") so'rov oqimidan tashqarida yuboriladi:
/// javob vaqti email mavjudligiga va SMTP tezligiga bog'liq bo'lmaydi (email sanash himoyasi).
/// Auth:BackgroundMail=false — xat shu so'rov ichida yuboriladi (testlar uchun).
/// </summary>
public sealed class AuthMailQueue(AuthOptions o, ILogger<AuthMailQueue> log) : BackgroundService
{
    private readonly Channel<Func<CancellationToken, Task>> _ch =
        Channel.CreateBounded<Func<CancellationToken, Task>>(new BoundedChannelOptions(5000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public async Task Enqueue(Func<CancellationToken, Task> job, CancellationToken ct)
    {
        if (!o.BackgroundMail) { await Run(job, ct); return; }
        if (!_ch.Writer.TryWrite(job)) log.LogWarning("Autentifikatsiya xatlari navbati to'lgan: xat yuborilmadi");
    }

    private async Task Run(Func<CancellationToken, Task> job, CancellationToken ct)
    {
        try { await job(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Autentifikatsiya xati yuborilmadi"); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!o.BackgroundMail) return;
        await foreach (var job in _ch.Reader.ReadAllAsync(stoppingToken)) await Run(job, stoppingToken);
    }
}

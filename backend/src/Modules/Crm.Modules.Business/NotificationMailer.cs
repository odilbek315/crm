using Crm.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>
/// Yuborilmagan bildirishnomalarni email qiladi. So'rov oqimidan tashqarida ishlaydi: SMTP sekinligi API'ni to'xtatmaydi.
/// Navbat bazada (claim_notification_emails, SKIP LOCKED) — bir nechta nusxa ishlasa ham xat takrorlanmaydi,
/// xato bo'lsa 5 daqiqadan keyin qayta uriniladi (jami 3 marta). Notifications:PollSeconds=0 — avtomatik yuborish o'chiq.
/// </summary>
public sealed class NotificationMailer(IServiceProvider sp, IConfiguration cfg, ILogger<NotificationMailer> log) : BackgroundService
{
    private sealed record Item(Guid Id, string Email, string UserName, string Kind, string Entity, Guid EntityId, string? Title, string OrgName, string? ActorName);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Notifications:PollSeconds", 15);
        if (seconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Bildirishnoma navbatini o'qib bo'lmadi"); }
        }
    }

    /// <summary>Bitta to'plamni yuboradi; yuborilgan xatlar sonini qaytaradi.</summary>
    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var mail = sp.GetRequiredService<IEmailSender>();
        var items = new List<Item>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select * from claim_notification_emails(20)", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                items.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetGuid(5),
                    r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8)));

        var baseUrl = (cfg["Auth:AppBaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        var sent = 0;
        foreach (var n in items)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var what = n.Kind switch { "task_assigned" => "Sizga vazifa tayinlandi", "automation" => "Avtomatik eslatma", _ => "Siz mas'ul etib tayinlandingiz" };
                var link = n.Entity == "tasks" ? $"{baseUrl}/tasks" : $"{baseUrl}/{n.Entity}/{n.EntityId}";
                await mail.Send(n.Email, $"{what}: {n.Title}",
                    $"Assalomu alaykum, {n.UserName}!\n\n{what}: {n.Title}\nKorxona: {n.OrgName}\n{(n.ActorName is null ? "" : $"Tayinlagan: {n.ActorName}\n")}\n{link}\n",
                    timeout.Token);
                await using var c = await ds.OpenConnectionAsync(ct);
                await using var done = new NpgsqlCommand("select mark_notification_emailed(@id)", c);
                done.Parameters.AddWithValue("id", n.Id);
                await done.ExecuteNonQueryAsync(ct);
                sent++;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Bildirishnoma xati yuborilmadi: {NotificationId}", n.Id); }
        }
        return sent;
    }
}

using System.Globalization;
using System.Text.Json;
using Crm.Infrastructure;
using Crm.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>Bir birlik valyutaning so'mdagi qiymati va kuchga kirgan sanasi.</summary>
public sealed record CbuRate(string Currency, decimal Uzs, DateOnly Date);

public interface IRateSource
{
    Task<IReadOnlyList<CbuRate>> Fetch(CancellationToken ct);
}

/// <summary>O'zbekiston Markaziy bankining ochiq API'si. So'rovda foydalanuvchi yoki korxona ma'lumoti yuborilmaydi.</summary>
public sealed class CbuRateSource(HttpClient http, IConfiguration cfg) : IRateSource
{
    public async Task<IReadOnlyList<CbuRate>> Fetch(CancellationToken ct)
    {
        var url = cfg["Rates:CbuUrl"] ?? "https://cbu.uz/uz/arkhiv-kursov-valyut/json/";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
        return Parse(doc.RootElement);
    }

    public static List<CbuRate> Parse(JsonElement root)
    {
        var list = new List<CbuRate>();
        foreach (var x in root.EnumerateArray())
        {
            var code = x.GetProperty("Ccy").GetString();
            if (code is not { Length: 3 } || !code.All(char.IsAsciiLetterUpper)) continue;
            if (!decimal.TryParse(x.GetProperty("Rate").GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) || rate <= 0) continue;
            if (!decimal.TryParse(x.GetProperty("Nominal").GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var nominal) || nominal <= 0) continue;
            if (!DateOnly.TryParseExact(x.GetProperty("Date").GetString(), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            list.Add(new(code, rate / nominal, date));
        }
        return list;
    }
}

/// <summary>
/// "Markaziy bank kursi" yoqilgan korxonalarga kurslarni yozadi (soatiga bir marta). Mavjud kurs (qo'lda kiritilgan ham)
/// o'zgartirilmaydi. Rates:PollSeconds=0 — avtomatik ishlash o'chiq.
/// </summary>
public sealed class CbuRateWorker(IServiceProvider sp, IConfiguration cfg, ILogger<CbuRateWorker> log) : BackgroundService
{
    private readonly Dictionary<(Guid Org, string Base), DateTime> _done = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = cfg.GetValue("Rates:PollSeconds", 60);
        if (seconds <= 0 || sp.GetService<NpgsqlDataSource>() is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnce(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Markaziy bank kursini olib bo'lmadi"); }
        }
    }

    /// <summary>Navbati kelgan korxonalarni yangilaydi; qo'shilgan kurslar sonini qaytaradi.</summary>
    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var ds = sp.GetRequiredService<NpgsqlDataSource>();
        var due = new List<(Guid Org, string Base)>();
        await using (var c = await ds.OpenConnectionAsync(ct))
        await using (var q = new NpgsqlCommand("select id, coalesce(settings->>'currency', 'USD') from organizations where deleted_at is null and settings->>'cbu_rates' = 'true'", c))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var key = (r.GetGuid(0), r.GetString(1));
                if (!_done.TryGetValue(key, out var at) || DateTime.UtcNow - at > TimeSpan.FromHours(1)) due.Add(key);
            }
        if (due.Count == 0) return 0;

        var rates = await sp.GetRequiredService<IRateSource>().Fetch(ct);
        var uzs = rates.ToDictionary(x => x.Currency, x => x.Uzs);
        uzs["UZS"] = 1;
        var added = 0;
        foreach (var (org, baseCode) in due)
        {
            if (rates.Count == 0 || !uzs.TryGetValue(baseCode, out var baseUzs)) continue; // asosiy valyuta MB ro'yxatida yo'q
            var day = rates.Max(x => x.Date);
            var rows = rates.Where(x => x.Currency != baseCode).Select(x => (x.Currency, x.Date, Rate: x.Uzs / baseUzs)).ToList();
            if (baseCode != "UZS") rows.Add(("UZS", day, 1 / baseUzs));
            var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(org, null), ct);
            await using var _ = c; await using var __ = tx;
            await using var q = new NpgsqlCommand("""
                insert into exchange_rates(org_id, base_currency, currency, rate_date, rate, source)
                select @o, @b, x.currency, x.d, x.rate, 'cbu' from unnest(@c, @d, @r) as x(currency, d, rate)
                on conflict (org_id, base_currency, currency, rate_date) do nothing
                """, c, tx);
            q.Parameters.AddWithValue("o", org); q.Parameters.AddWithValue("b", baseCode);
            q.Parameters.AddWithValue("c", rows.Select(x => x.Currency).ToArray());
            q.Parameters.AddWithValue("d", rows.Select(x => x.Date).ToArray());
            q.Parameters.AddWithValue("r", rows.Select(x => Math.Round(x.Rate, 12)).ToArray());
            added += await q.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            _done[(org, baseCode)] = DateTime.UtcNow;
        }
        return added;
    }
}

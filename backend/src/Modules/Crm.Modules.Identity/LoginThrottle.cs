using System.Threading.RateLimiting;

namespace Crm.Modules.Identity;

/// <summary>
/// Kirishdagi muvaffaqiyatsiz urinishlar chegarasi: IP bo'yicha (parol terish/credential stuffing) va hisob bo'yicha
/// (mavjud bo'lmagan email ham — bloklash hisoblagichidan tashqari). Faqat xato urinishlar sanaladi.
/// Auth:LoginFailuresPerIp, Auth:LoginFailuresPerAccount, Auth:LoginThrottleMinutes.
/// </summary>
public sealed class LoginThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _ip;
    private readonly PartitionedRateLimiter<string> _account;

    public LoginThrottle(AuthOptions o)
    {
        var window = TimeSpan.FromMinutes(Math.Max(1, o.LoginThrottleMinutes));
        PartitionedRateLimiter<string> Make(int limit) => PartitionedRateLimiter.Create<string, string>(k =>
            RateLimitPartition.GetFixedWindowLimiter(k, _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, limit), Window = window, QueueLimit = 0 }));
        _ip = Make(o.LoginFailuresPerIp);
        _account = Make(o.LoginFailuresPerAccount);
    }

    private static string Ip(string? ip) => "ip:" + (ip ?? "unknown");
    private static string Account(string email) => "acc:" + email.Trim().ToLowerInvariant();

    /// <summary>Chegara tugaganmi (urinishni tekshirmasdan oldin).</summary>
    public bool Blocked(string? ip, string email) =>
        _ip.GetStatistics(Ip(ip))?.CurrentAvailablePermits <= 0 || _account.GetStatistics(Account(email))?.CurrentAvailablePermits <= 0;

    public void Failed(string? ip, string email)
    {
        using var a = _ip.AttemptAcquire(Ip(ip));
        using var b = _account.AttemptAcquire(Account(email));
    }

    public void Dispose() { _ip.Dispose(); _account.Dispose(); }
}

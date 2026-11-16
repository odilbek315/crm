namespace Crm.Modules.Identity;

public sealed class AuthOptions
{
    public string SigningKey { get; set; } = "";
    public string DataKey { get; set; } = "";
    public string AppBaseUrl { get; set; } = "http://localhost:5173";
    public string Issuer { get; set; } = "crm";
    public string Audience { get; set; } = "crm-api";
    public int AccessMinutes { get; set; } = 10;
    public int RefreshDays { get; set; } = 30;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockMinutes { get; set; } = 15;
    public int RateLimitPerMinute { get; set; } = 10;
    public string[] AllowedOrigins { get; set; } = [];
    // Argon2id (OWASP tavsiyasi: m=19 MiB, t=2, p=1)
    public int Argon2MemoryKiB { get; set; } = 19456;
    public int Argon2Iterations { get; set; } = 2;
    public int Argon2Parallelism { get; set; } = 1;
}

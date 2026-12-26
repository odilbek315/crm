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
    /// <summary>
    /// /auth/refresh uchun alohida chegara (IP bo'yicha). Har faol sahifa ~AccessMinutes da bir yangilanadi: ofisdagi ko'p xodim
    /// bitta NAT IP'dan chiqsa, umumiy 10/daq chegarasi ularni tizimdan chiqarib yuborardi. Refresh token 256-bit tasodifiy —
    /// taxmin qilib bo'lmaydi, chegara faqat DoS'dan himoya. Env: Auth__RefreshRateLimitPerMinute.
    /// </summary>
    public int RefreshRateLimitPerMinute { get; set; } = 120;
    public string[] AllowedOrigins { get; set; } = [];
    /// <summary>Ro'yxatdan o'tish rejimi: open — hamma; invite — faqat taklif orqali (o'zi ro'yxatdan o'tish yopiq);
    /// closed — yangi hisob umuman yaratilmaydi (taklifni faqat mavjud foydalanuvchilar qabul qiladi). Env: Auth__Registration.</summary>
    public string Registration { get; set; } = "open";
    public string RegistrationMode => Registration?.Trim().ToLowerInvariant() is "invite" or "closed" ? Registration.Trim().ToLowerInvariant() : "open";
    /// <summary>Tasdiqlash/tiklash xatlari fonda yuboriladi (javob vaqti email mavjudligini oshkor qilmaydi).</summary>
    public bool BackgroundMail { get; set; } = true;
    /// <summary>Bir email manziliga bir turdagi autentifikatsiya xati orasidagi eng kam vaqt (pochta bombasi himoyasi).</summary>
    public int MailCooldownSeconds { get; set; } = 60;
    /// <summary>Kirish: bir IP'dan va bir hisobga muvaffaqiyatsiz urinishlar chegarasi (LoginThrottleMinutes oynasida).</summary>
    public int LoginFailuresPerIp { get; set; } = 30;
    public int LoginFailuresPerAccount { get; set; } = 10;
    public int LoginThrottleMinutes { get; set; } = 15;
    // Argon2id (OWASP tavsiyasi: m=19 MiB, t=2, p=1)
    public int Argon2MemoryKiB { get; set; } = 19456;
    public int Argon2Iterations { get; set; } = 2;
    public int Argon2Parallelism { get; set; } = 1;
}

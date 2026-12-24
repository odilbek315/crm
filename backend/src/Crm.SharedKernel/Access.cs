namespace Crm.SharedKernel;

/// <summary>Ma'lumot ko'lami: o'ziniki &lt; jamoasi &lt; butun korxona.</summary>
public enum Scope { Own = 1, Team = 2, Org = 3 }

public static class SystemRoles
{
    public static readonly Guid Owner = new("00000000-0000-0000-0000-0000000000a1");
    public static readonly Guid Admin = new("00000000-0000-0000-0000-0000000000a2");
    public static readonly Guid Manager = new("00000000-0000-0000-0000-0000000000a3");
    public static readonly Guid Sales = new("00000000-0000-0000-0000-0000000000a4");
    public static readonly Guid Accountant = new("00000000-0000-0000-0000-0000000000a5");
    public static readonly Guid Viewer = new("00000000-0000-0000-0000-0000000000a6");
}

/// <summary>Foydalanuvchining shu korxonadagi amaldagi huquqlari (rol + jamoa daraxti).</summary>
public sealed class EffectiveAccess(Guid orgId, Guid userId, Guid roleId, string? roleKey, bool isOwner, Guid? teamId,
    IReadOnlyDictionary<string, Scope> permissions, IReadOnlyList<Guid> teamIds, bool mfaBlocked = false)
{
    public Guid OrgId { get; } = orgId;
    public Guid UserId { get; } = userId;
    public Guid RoleId { get; } = roleId;
    public string? RoleKey { get; } = roleKey;
    public bool IsOwner { get; } = isOwner;
    public Guid? TeamId { get; } = teamId;
    public IReadOnlyDictionary<string, Scope> Permissions { get; } = permissions;
    /// <summary>O'z jamoasi (va sozlamaga qarab quyi jamoalari).</summary>
    public IReadOnlyList<Guid> TeamIds { get; } = teamIds;
    /// <summary>Korxona ikki bosqichli kirishni talab qiladi, foydalanuvchida esa u yoqilmagan: hech qanday ruxsat berilmaydi.</summary>
    public bool MfaBlocked { get; } = mfaBlocked;

    public Scope? ScopeOf(string code) => Permissions.TryGetValue(code, out var s) ? s : null;
    public bool Can(string code) => Permissions.ContainsKey(code);

    /// <summary>Berilgan ruxsatlar to'plamining har biri menda bor va ko'lami mendan oshmaydimi (huquqdan oshirib bermaslik qoidasi).</summary>
    public bool Covers(IEnumerable<KeyValuePair<string, Scope>> required) =>
        required.All(kv => Permissions.TryGetValue(kv.Key, out var mine) && mine >= kv.Value);

    public AccessGrant Grant(string code) => new(OrgId, UserId, Permissions[code], TeamIds);
}

/// <summary>Bitta endpoint uchun hisoblangan ruxsat: so'rovga ko'lam filtri qo'shishda ishlatiladi.</summary>
public sealed record AccessGrant(Guid OrgId, Guid UserId, Scope Scope, IReadOnlyList<Guid> TeamIds);

public interface IAccessService
{
    Task<EffectiveAccess?> Get(Guid orgId, Guid userId, CancellationToken ct = default);
    /// <summary>Rol/a'zo/jamoa o'zgarganda keshni darhol tozalaydi.</summary>
    void Invalidate(Guid orgId);
    /// <summary>Foydalanuvchining barcha korxonalardagi keshini tozalaydi (MFA yoqilganda/o'chirilganda).</summary>
    void InvalidateUser(Guid userId);
    /// <summary>Rolni berish mumkinmi: rol shu korxonaga ko'rinadi, Owner emas, ruxsatlari berayotganning ruxsatidan oshmaydi, Adminni faqat Owner beradi.</summary>
    Task<bool> CanAssignRole(EffectiveAccess actor, Guid roleId, CancellationToken ct = default);
}

/// <summary>Xavfli amallarda (ownerlikni topshirish) parolni qayta tasdiqlash. Identity moduli amalga oshiradi.</summary>
public interface IPasswordVerifier
{
    Task<bool> Verify(Guid userId, string password, CancellationToken ct = default);
}

/// <summary>
/// Qaytarib bo'lmaydigan amallar (korxonani o'chirish, hisobni o'chirish) oldidan qayta tasdiqlash: parol va, 2FA yoqilgan
/// bo'lsa, autentifikator yoki tiklash kodi. Noto'g'ri urinish bloklash hisoblagichiga qo'shiladi. Identity moduli amalga oshiradi.
/// </summary>
public interface IReauthVerifier
{
    Task<bool> Verify(Guid userId, string? password, string? code, CancellationToken ct = default);
}

/// <summary>Uzoq yashaydigan ulanishlar (WebSocket) sessiya hali amalda ekanini davriy tekshirish uchun. Identity moduli amalga oshiradi.</summary>
public interface ISessionValidator
{
    Task<bool> IsActive(Guid sessionId, CancellationToken ct = default);
}

/// <summary>Autentifikatsiya sxemalari nomlari (modullar bir-biriga bog'lanmasdan foydalanadi).</summary>
public static class AuthSchemes
{
    /// <summary>Tashqi dastur API kaliti: "Authorization: Bearer crm_...".</summary>
    public const string ApiKey = "ApiKey";
    public const string ApiKeyPrefix = "crm_";
    /// <summary>API kalit bilan kirgan so'rovdagi kalit identifikatori va doiralari (claim nomlari).</summary>
    public const string KeyClaim = "akey";
    public const string ScopeClaim = "scp";
}

/// <summary>
/// Endpoint API kalit bilan chaqirilishi mumkinligini bildiradi. Belgilanmagan endpointlarga (profil, parol, sessiyalar va h.k.)
/// API kalit bilan kirish taqiqlanadi.
/// </summary>
public sealed class ApiKeyAllowedAttribute : Attribute;

/// <summary>Sirlarni (tashqi xizmat kalitlari) bazada shifrlab saqlash. Maqsad (purpose) bo'yicha alohida kalit; korxona id'si qo'shimcha ma'lumot (AAD) sifatida bog'lanadi.</summary>
public interface ISecretProtector
{
    byte[] Protect(string purpose, Guid orgId, byte[] plain);
    byte[] Unprotect(string purpose, Guid orgId, byte[] blob);
}

public static class EffectiveAccessExtensions
{
    /// <summary>Faqat ko'rsatilgan ruxsat kodlari qoladi (ko'lam o'zgarmaydi). API kaliti uchun: yaratuvchi huquqi ∩ kalit doiralari.</summary>
    public static EffectiveAccess Restrict(this EffectiveAccess a, IReadOnlyCollection<string> codes) =>
        new(a.OrgId, a.UserId, a.RoleId, a.RoleKey, a.IsOwner, a.TeamId,
            a.Permissions.Where(p => codes.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value), a.TeamIds, a.MfaBlocked);
}

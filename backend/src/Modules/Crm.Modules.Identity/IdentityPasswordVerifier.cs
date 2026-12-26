using Crm.SharedKernel;

namespace Crm.Modules.Identity;

public sealed class IdentitySessionValidator(IdentityStore store) : ISessionValidator
{
    public Task<bool> IsActive(Guid sessionId, CancellationToken ct = default) => store.SessionActive(sessionId, ct);
}

/// <summary>Parol + (2FA yoqilgan bo'lsa) kod. Bloklangan yoki faol bo'lmagan hisob tasdiqlanmaydi; xato urinish hisoblanadi.</summary>
public sealed class IdentityReauthVerifier(IdentityStore store, PasswordHasher hasher, DataProtector dp, AuthOptions o) : IReauthVerifier
{
    public async Task<bool> Verify(Guid userId, string? password, string? code, CancellationToken ct = default)
    {
        var u = await store.GetUser(userId, ct);
        if (u is null || u.Status != "active" || u.LockedUntil is { } lu && lu > DateTimeOffset.UtcNow) return false;
        var ok = hasher.Verify(password ?? "", u.PasswordHash)
            && (!u.TotpEnabled || (!string.IsNullOrWhiteSpace(code) && code.Length <= 64 && await IdentityEndpoints.CheckSecondFactor(store, dp, u, code, ct)));
        if (!ok) await store.RecordFailure(u.Id, o.MaxFailedLogins, o.LockMinutes, ct);
        return ok;
    }
}

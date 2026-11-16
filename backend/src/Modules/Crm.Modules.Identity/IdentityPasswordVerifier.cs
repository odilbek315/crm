using Crm.SharedKernel;

namespace Crm.Modules.Identity;

public sealed class IdentityPasswordVerifier(IdentityStore store, PasswordHasher hasher) : IPasswordVerifier
{
    public async Task<bool> Verify(Guid userId, string password, CancellationToken ct = default)
    {
        var u = await store.GetUser(userId, ct);
        return u is not null && hasher.Verify(password, u.PasswordHash);
    }
}

public sealed class IdentitySessionValidator(IdentityStore store) : ISessionValidator
{
    public Task<bool> IsActive(Guid sessionId, CancellationToken ct = default) => store.SessionActive(sessionId, ct);
}

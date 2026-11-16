using System.Collections.Concurrent;
using Crm.SharedKernel;

namespace Crm.Modules.Access;

/// <summary>
/// Huquqlarni hisoblaydi va qisqa muddat keshlaydi. Har o'zgarishda Invalidate() darhol tozalaydi;
/// TTL esa ko'p nusxali (multi-instance) holat uchun xavfsizlik chegarasi (keyin Redis pub/sub bilan almashtiriladi).
/// </summary>
public sealed class AccessService(AccessStore store) : IAccessService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<(Guid Org, Guid User), (EffectiveAccess? Access, DateTime Expires)> _cache = new();

    public async Task<EffectiveAccess?> Get(Guid orgId, Guid userId, CancellationToken ct = default)
    {
        var key = (orgId, userId);
        if (_cache.TryGetValue(key, out var hit) && hit.Expires > DateTime.UtcNow) return hit.Access;
        var access = await store.LoadAccess(orgId, userId, ct);
        _cache[key] = (access, DateTime.UtcNow + Ttl);
        return access;
    }

    public void Invalidate(Guid orgId)
    {
        foreach (var k in _cache.Keys.Where(k => k.Org == orgId)) _cache.TryRemove(k, out _);
    }

    public void InvalidateUser(Guid userId)
    {
        foreach (var k in _cache.Keys.Where(k => k.User == userId)) _cache.TryRemove(k, out _);
    }

    public async Task<bool> CanAssignRole(EffectiveAccess actor, Guid roleId, CancellationToken ct = default)
    {
        if (roleId == SystemRoles.Owner) return false;                          // Ownerlik faqat topshirish orqali
        if (roleId == SystemRoles.Admin && !actor.IsOwner) return false;        // Adminni faqat Owner tayinlaydi
        var role = await store.RoleDetail(actor.OrgId, actor.UserId, roleId, ct);
        return role is not null && actor.Covers(role.Value.Perms);              // huquqdan oshirib bermaslik
    }
}

namespace Crm.SharedKernel;

/// <summary>Joriy so'rovning korxona va foydalanuvchisi. Bo'sh bo'lsa baza 0 qator qaytaradi (fail-closed).</summary>
public interface ITenantContext
{
    Guid? OrgId { get; }
    Guid? UserId { get; }
}

public sealed record TenantContext(Guid? OrgId, Guid? UserId) : ITenantContext;

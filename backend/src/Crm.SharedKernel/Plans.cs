namespace Crm.SharedKernel;

/// <summary>Korxonaning amaldagi tarifi (sinov tugagan bo'lsa — bepul). Limit yo'q bo'lsa — cheksiz.</summary>
public sealed record OrgPlan(string Code, string Name, int Rank, string Status, string SubscribedPlan, DateTime? TrialEndsAt,
    IReadOnlyDictionary<string, long> Limits, IReadOnlySet<string> Features, DateTime? PaidUntil = null)
{
    public bool Has(string feature) => Features.Contains(feature);
    public long? Limit(string key) => Limits.TryGetValue(key, out var v) ? v : null;
}

/// <summary>Tarif cheklovi: foydalanuvchiga ko'rsatiladigan xabar va qaysi tarif kerakligi.</summary>
public sealed record PlanBlock(string Code, string Title, string? Feature = null, string? Limit = null, string? RequiredPlan = null);

public interface IPlanService
{
    Task<OrgPlan> Get(Guid orgId, CancellationToken ct = default);
    /// <summary>Imkoniyat bormi; bo'lmasa — qaysi tarifda borligi bilan blok.</summary>
    Task<PlanBlock?> RequireFeature(Guid orgId, string feature, CancellationToken ct = default);
    /// <summary>Yana <paramref name="adding"/> ta qo'shish limitdan oshadimi. usageKey — org_usage dagi hisoblagich (odatda limit nomi bilan bir xil).</summary>
    Task<PlanBlock?> CheckLimit(Guid orgId, string limit, int adding = 1, string? usageKey = null, CancellationToken ct = default);
    /// <summary>Integratsiya katalogidagi daraja (free/standard/business) uchun.</summary>
    Task<PlanBlock?> RequireTier(Guid orgId, string tier, CancellationToken ct = default);
    void Invalidate(Guid orgId);
    /// <summary>Tariflar jadvali o'zgarganda (platforma admini): barcha kesh.</summary>
    void InvalidateAll();
}

namespace Crm.Modules.Business;

public enum FieldType { Text, Email, Int, Decimal, Date, Timestamp, Guid, Currency }

/// <summary>Resurs maydoni: JSON nomi, ustun, tur va tekshiruv qoidalari.</summary>
public sealed record Field(string Name, string Column, FieldType Type, bool Required = false, int MaxLength = 200,
    string[]? Allowed = null, decimal? Min = null, decimal? Max = null,
    bool Create = true, bool Update = true, bool Filter = false, bool MemberRef = false, bool HttpUrl = false,
    int Digits = 0, // >0 — aniq shuncha raqam, <0 — 1..|Digits| raqam
    bool CustomerRef = false, // mijoz havolasi: foydalanuvchi o'z ko'lamida ko'ra oladigan mijoz bo'lishi shart
    bool DealRef = false); // bitim havolasi: xuddi shunday, deals.read ko'lamida

/// <summary>Bitta resurs (jadval) ta'rifi. Umumiy qatlam shundan ro'yxat/yaratish/tahrirlash/o'chirish endpointlarini quradi.</summary>
public sealed class ResourceDef
{
    public required string Route { get; init; }
    public required string Table { get; init; }
    public required string Prefix { get; init; }      // ruxsat prefiksi: customers → customers.read/write/delete
    public required string Entity { get; init; }      // audit uchun nom
    public required Field[] Fields { get; init; }
    public string[] Search { get; init; } = [];
    public string? ExtraOwn { get; init; }            // "o'ziniki" qo'shimcha sharti
    public bool AllowCreate { get; init; } = true;
    public string WritePermission { get; init; } = "";  // bo'sh bo'lsa Prefix + ".write"
    public string? ExtraSelect { get; init; }         // masalan: c.name as "customerName"
    public string? ExtraJoin { get; init; }
    public string? DeleteGuardSql { get; init; }      // masalan: t.status <> 'Paid'
    public string? DeleteGuardMessage { get; init; }
    public bool AllowDelete { get; init; } = true;
    public string? PlanLimit { get; init; }           // tarif limiti kaliti (masalan, "customers")
}

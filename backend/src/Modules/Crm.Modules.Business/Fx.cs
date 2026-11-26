namespace Crm.Modules.Business;

/// <summary>
/// Summani korxonaning asosiy valyutasiga o'giradigan SQL ifodasi (V0015: to_base). Kurs sanasi — hodisa kuni (Reports:TimeZone),
/// hodisa bo'lmasa bugun. So'rovda @tz parametri bog'langan bo'lishi shart. Kurs yo'q bo'lsa NULL: yig'indiga qo'shilmaydi,
/// /currencies/rates javobidagi "missing" orqali foydalanuvchiga ko'rsatiladi.
/// </summary>
internal static class Fx
{
    public static string Base(string amount, string currency, string? at = null) =>
        $"to_base({amount}, {currency}, ({(at is null ? "now()" : $"coalesce({at}, now())")} at time zone @tz)::date)";
}

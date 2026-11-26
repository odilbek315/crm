namespace Crm.Modules.Business;

/// <summary>
/// Summani korxonaning asosiy valyutasiga o'giradigan SQL ifodasi (V0015: to_base). Kurs sanasi — hodisa kuni (Reports:TimeZone),
/// hodisa bo'lmasa bugun. So'rovda @tz parametri bog'langan bo'lishi shart. Kurs yo'q bo'lsa NULL: yig'indiga qo'shilmaydi,
/// /currencies/rates javobidagi "missing" orqali foydalanuvchiga ko'rsatiladi.
/// </summary>
internal static class Fx
{
    /// <param name="at">Hodisa ustuni ("t.paid_at", "closed_at"). Berilsa hujjatda muzlatilgan kurs (fx_rate/fx_base) ishlatiladi.</param>
    public static string Base(string amount, string currency, string? at = null)
    {
        if (at is null) return $"to_base({amount}, {currency}, (now() at time zone @tz)::date)";
        var alias = at[..(at.LastIndexOf('.') + 1)];
        return $"to_base_fixed({amount}, {currency}, {alias}fx_rate, {alias}fx_base, (coalesce({at}, now()) at time zone @tz)::date)";
    }
}

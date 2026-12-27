using System.Globalization;

namespace Crm.Modules.Business;

/// <summary>
/// Foydalanuvchiga (va AI'ga) ko'rsatiladigan summa/sana o'zbek me'yorida: "2 000 000 so'm", "1 500,5 USD", "15.01.2027".
/// Interfeys bilan bir xil (u ham bo'shliq bilan guruhlaydi); inglizcha "2,000,000.00" chiqmasligi uchun.
/// </summary>
internal static class UzFormat
{
    private static readonly NumberFormatInfo Nfi = new() { NumberGroupSeparator = " ", NumberDecimalSeparator = ",", NumberGroupSizes = [3] };

    public static string Number(decimal v) => v.ToString("#,0.##", Nfi);

    public static string Money(decimal v, string? currency)
    {
        var cur = currency?.Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(cur) ? Number(v) : cur == "UZS" ? $"{Number(v)} so'm" : $"{Number(v)} {cur}";
    }

    public static string Date(DateTime d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}

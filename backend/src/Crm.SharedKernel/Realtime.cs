namespace Crm.SharedKernel;

/// <summary>
/// Foydalanuvchilarga real vaqt hodisasi yuborish (ochiq WebSocket ulanishlariga; bir nechta server nusxasida Redis orqali).
/// Hodisa faqat "nima o'zgardi" signalini tashiydi — ma'lumotning o'zini mijoz odatdagi (ruxsat tekshiriladigan) API dan oladi.
/// </summary>
public interface IRealtime
{
    Task Publish(Guid orgId, IEnumerable<Guid> userIds, string type, object data);
}

/// <summary>Hisobot vaqt zonasidagi bugungi sana (Reports:TimeZone, standart Asia/Tashkent). UTC sanasi 00:00–05:00 orasida kechagi kun bo'lib qoladi.</summary>
public static class LocalDate
{
    public static DateOnly Today(string? timeZone)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timeZone) ? "Asia/Tashkent" : timeZone); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { tz = TimeZoneInfo.Utc; }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
    }
}

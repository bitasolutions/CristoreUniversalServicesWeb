namespace CristoreServicesManagement.Domain;

/// <summary>
/// Business dates and times are East Africa Time (Africa/Nairobi, UTC+3, no daylight saving), whatever time zone the server
/// machine uses. Audit and security timestamps stay in UTC columns (named *Utc) and screens show them in the browser's time.
/// </summary>
public static class BusinessTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Nairobi");

    public static DateTime Now(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone).DateTime;

    public static DateTime Today(DateTimeOffset instant) => Now(instant).Date;
}

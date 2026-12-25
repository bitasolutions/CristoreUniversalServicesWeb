using System.Globalization;

namespace CristoreServicesManagement.Domain;

/// <summary>
/// M25 monthly balance reminders: when this month's run is due. All moments are EAT wall-clock times. A scheduled moment
/// earlier than the last time the setting was switched on (or its day/time changed) is never caught up, so saving the
/// setting never fires a backlog; a moment missed while it was already on catches up later the same month only.
/// </summary>
public static class MonthlyReminderRules
{
    public const string DefaultTime = "09:00";

    public static (int Day, string Time) Validate(int day, string? time)
    {
        if (day is < 1 or > 28) throw new ArgumentException("Day: 1 to 28.");
        if (time is not { Length: 5 } || !DateTime.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new ArgumentException("Time: HH:mm, 00:00 to 23:59.");
        return (day, time);
    }

    public static DateTime ScheduledEat(int year, int month, int day, string time)
    {
        var t = DateTime.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture);
        return new DateTime(year, month, day, t.Hour, t.Minute, 0);
    }

    public static bool IsDue(DateTime nowEat, int day, string time, DateTime? sinceEat)
    {
        var scheduled = ScheduledEat(nowEat.Year, nowEat.Month, day, time);
        // On a later day (catch-up or a blocked run's retry) it still waits for the set time: never a midnight send.
        return nowEat >= scheduled && nowEat.TimeOfDay >= scheduled.TimeOfDay && (sinceEat is null || scheduled >= sinceEat);
    }

    /// <summary>The next moment a run would start: this month's if it is still to come (and allowed), else next month's.</summary>
    public static DateTime NextRunEat(DateTime nowEat, int day, string time, DateTime? sinceEat, bool ranThisMonth)
    {
        var scheduled = ScheduledEat(nowEat.Year, nowEat.Month, day, time);
        if (!ranThisMonth && (sinceEat is null || scheduled >= sinceEat))
        {
            if (nowEat <= scheduled) return scheduled;
            var todayAtTime = nowEat.Date + scheduled.TimeOfDay;
            return nowEat <= todayAtTime ? todayAtTime : nowEat;
        }
        var next = nowEat.AddMonths(1);
        return ScheduledEat(next.Year, next.Month, day, time);
    }
}

using System.Globalization;

namespace CristoreServicesManagement.Domain;

public enum LicenceState { NotSet, Active, EndsSoon, Expired }

/// <summary>
/// Owner 29 Dec 2026: each company has its own licence (end date, charge, period; no packages). The end date is the last
/// usable day (EAT). An expired company is view only. The desktop warned when 5 days or fewer were left; so does the web.
/// </summary>
public static class LicenceRules
{
    public const int WarningDays = 5;
    public const int MaxPeriodMonths = 120;

    // Owner 29 Dec 2026: a company without a licence gets this one: one day at KES 1,500, renewed monthly by default.
    // Keep in step with master migration 0004_default_licences.sql.
    public const decimal DefaultCharge = 1500m;
    public const int DefaultDays = 1;
    public const int DefaultPeriodMonths = 1;

    /// <summary>The default licence's last usable day: tomorrow (EAT).</summary>
    public static DateTime DefaultEndsOn(DateTime today) => today.Date.AddDays(DefaultDays);

    public static int? DaysLeft(DateTime? endsOn, DateTime today) => endsOn is { } end ? (end.Date - today.Date).Days : null;

    public static LicenceState State(DateTime? endsOn, DateTime today) => DaysLeft(endsOn, today) switch
    {
        null => LicenceState.NotSet,
        < 0 => LicenceState.Expired,
        <= WarningDays => LicenceState.EndsSoon,
        _ => LicenceState.Active
    };

    /// <summary>One more period: from the current end date while it still runs, otherwise from today.</summary>
    public static DateTime Extend(DateTime? endsOn, DateTime today, int months) =>
        (endsOn is { } end && end.Date >= today.Date ? end.Date : today.Date).AddMonths(months);

    public static void Validate(DateTime endsOn, decimal charge, int periodMonths, DateTime today)
    {
        if (charge <= 0 || decimal.Round(charge, 2) != charge || charge > 99_999_999)
            throw new ArgumentException("Charge must be more than zero, with at most two decimal places.");
        if (periodMonths is < 1 or > MaxPeriodMonths) throw new ArgumentException($"Period must be 1 to {MaxPeriodMonths} months.");
        if (endsOn.Date > today.Date.AddYears(10) || endsOn.Year < 2000) throw new ArgumentException("End date must be within the next 10 years.");
    }

    public static string ExpiredMessage(DateTime endsOn) =>
        $"Licence expired on {endsOn.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}. View only — contact Cristore to renew.";
}

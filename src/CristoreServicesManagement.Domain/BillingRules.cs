using System.Globalization;

namespace CristoreServicesManagement.Domain;

/// <summary>
/// M13 regular-customer billing (owner decisions 19 December 2026). Labels and spellings match what the desktop
/// InvoicingService writes, so the desktop keeps reading the same rows.
/// </summary>
public static class BillingRules
{
    public static void RequireWritableYear(int year, DateTime today)
    {
        if (year < today.Year) throw new ArgumentException($"Previous billing years are read-only. {year} cannot be changed.");
    }

    /// <summary>Owner: regular payment entry, matching and direct month changes belong to the current EAT business year.</summary>
    public static void RequireCurrentPaymentYear(int year, DateTime date, DateTime today)
    {
        if (year != today.Year || date.Year != today.Year)
            throw new ArgumentException($"Monthly payments and matching are allowed only for the current year ({today.Year}).");
    }

    /// <summary>
    /// Owner 29 Dec 2026: a monthly payment or match goes to the customer's latest billed year from the current year on
    /// (<paramref name="payableYear"/>); once next year's list exists, the current year takes no more payments. The date stays in today's year.
    /// </summary>
    public static void RequirePaymentYear(int year, int payableYear, DateTime date, DateTime today)
    {
        if (payableYear <= today.Year) { RequireCurrentPaymentYear(year, date, today); return; }
        if (date.Year != today.Year)
            throw new ArgumentException($"Monthly payments and matching need a payment date in the current year ({today.Year}).");
        if (year != payableYear)
            throw new ArgumentException($"{payableYear} billing has been generated for this customer. Monthly payments can only be for {payableYear}.");
    }

    /// <summary>The year a monthly payment goes to: the customer's latest billing year when it is later than today's, otherwise today's.</summary>
    public static int PayableYear(int? latestBilledYear, DateTime today) => latestBilledYear is { } y && y > today.Year ? y : today.Year;

    public const string CreditCarried = "Credit carried", PaidNothing = "Paid nothing", NewCustomer = "New customer", MissingBills = "Missing bills", NoRecentPayment = "No payment 12 months";
    public static readonly string[] AllFlags = [CreditCarried, PaidNothing, NewCustomer, MissingBills, NoRecentPayment];

    private static readonly string[] Columns = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    /// <summary>Bill line invoice_no and memo, e.g. "Jan/2027".</summary>
    public static string BillLabel(int year, int month) => $"{new DateTime(year, month, 1).ToString("MMM", CultureInfo.InvariantCulture)}/{year}";

    /// <summary>paidtoday.paidmonth and the payment statement invoice_no, e.g. "august/2026".</summary>
    public static string PaidMonth(DateTime date) => $"{date.ToString("MMMM", CultureInfo.InvariantCulture).ToLowerInvariant()}/{date.Year}";

    /// <summary>"March": the month as people read it.</summary>
    public static string MonthName(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month is >= 1 and <= 12 ? month : throw new ArgumentOutOfRangeException(nameof(month)));

    /// <summary>The only source of dbo.balance month column names put into SQL text.</summary>
    public static string MonthColumn(int month) =>
        month is >= 1 and <= 12 ? Columns[month - 1] : throw new ArgumentOutOfRangeException(nameof(month));

    /// <summary>Brought forward into the next year from a closed year; a negative result is kept as credit.</summary>
    public static decimal NewBf(int prevStartingMonth, decimal prevCharges, decimal prevBf, decimal prevReceived) =>
        (13 - Math.Clamp(prevStartingMonth, 1, 12)) * prevCharges + prevBf - prevReceived;

    /// <summary>A customer opened during the billed year is billed from that month; anyone else from January.</summary>
    public static int StartingMonth(int year, DateTime accountDate) => accountDate.Year == year ? accountDate.Month : 1;

    /// <summary>noRecentPayment: nothing (net) paid in the 12 months up to the business date; flagged only when the customer owes.</summary>
    public static string[] Flags(bool previousYearFound, decimal newBf, decimal prevReceived, bool rowExists, bool noRecentPayment = false)
    {
        if (rowExists) return [MissingBills];
        if (!previousYearFound) return [NewCustomer];
        var flags = new List<string>();
        if (newBf < 0) flags.Add(CreditCarried);
        if (prevReceived == 0) flags.Add(PaidNothing);
        if (noRecentPayment && newBf > 0) flags.Add(NoRecentPayment);
        return [.. flags];
    }

    /// <summary>In December the next year is prepared; otherwise the current one.</summary>
    public static int DefaultYear(DateTime today) => today.Month == 12 ? today.Year + 1 : today.Year;

    /// <summary>The desktop month columns hold whole shillings (decimal(15,0)).</summary>
    public static decimal Amount(decimal amount) =>
        amount > 0 && amount == decimal.Truncate(amount) ? amount : throw new ArgumentException("Enter the amount in whole shillings.");

    public static string DesktopPaidMode(string mode) => mode switch
    {
        "Cash" => "CASH",
        "M-Pesa" => "Mpesa",
        "Bank transfer" => "Bank",
        _ => throw new ArgumentException("Choose Cash, M-Pesa or Bank transfer.")
    };
}

using System.Globalization;

namespace CristoreServicesManagement.Domain;

/// <summary>
/// Ported from desktop Frm/Client/Customer.cs (ValidEntries, SetFirstPayment, FindPeriod) and
/// CustomerService.CurrentNumber/MonthlyBilling (UniversalServices; identical in UniversalServices-lic),
/// plus the canonical dbo.customer column limits the desktop did not check. See docs/modules/M04-customers-plan.md.
/// </summary>
public static class CustomerRules
{
    public static readonly string[] Statuses = ["Active", "InActive"];
    public static readonly string[] Categories = ["Cash", "Credit"];
    /// <summary>Monthly, Quarterly, Half yearly, Yearly (desktop FindPeriod).</summary>
    public static readonly int[] Periods = [1, 3, 6, 12];
    public static readonly string[] Months = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[..12];
    public const decimal AmountMax = 9999999999999.99m; // decimal(15,2) statement amount / customer charges

    public sealed record Values(string Name, string MpesaName, string Contact1, string Contact2, string Status, DateTime AccountDate,
        string Category, int? EstateId, string HouseNo, string? Road, int PaymentPeriod, decimal Charges, DateTime? PreviousPayDate,
        decimal OpeningBalance, bool SmsAllowed, bool WhatsAppAllowed, string FirstPaymentMonth);

    /// <summary>Desktop SetFirstPayment: next month, or the current month when the company setting is on.</summary>
    public static string DefaultFirstPaymentMonth(DateTime today, bool currentMonthAsStartMonth)
    {
        var index = currentMonthAsStartMonth ? today.Month : today.Month + 1;
        return Months[index is >= 2 and <= 12 ? index - 1 : 0];
    }

    /// <summary>M33: the year of the first payment. A month before the account date's month means next year (December + January → January
    /// next year); requested must be the account date's year or the next one.</summary>
    public static int FirstPaymentYear(DateTime accountDate, string firstPaymentMonth, int? requested)
    {
        var year = accountDate.Year;
        if (requested is { } r)
            return r == year || r == year + 1 ? r : throw new ArgumentException($"First payment year must be {year} or {year + 1}.");
        return Array.IndexOf(Months, firstPaymentMonth) + 1 < accountDate.Month ? year + 1 : year;
    }

    /// <summary>M33: garbage pickup days, in week order.</summary>
    public static readonly string[] PickupDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    /// <summary>M33: blank means not set (null); otherwise one of <see cref="PickupDays"/>, any letter case.</summary>
    public static string? NormalizePickupDay(string? day)
    {
        if (string.IsNullOrWhiteSpace(day)) return null;
        return PickupDays.FirstOrDefault(d => string.Equals(d, day.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Pick a day from Monday to Saturday.");
    }

    /// <summary>Desktop CurrentNumber: estate code + RIGHT(start_no, 3).</summary>
    public static string HouseCode(string estateCode, int startNo)
    {
        var number = startNo.ToString(CultureInfo.InvariantCulture);
        return estateCode + (number.Length > 3 ? number[^3..] : number);
    }

    /// <summary>
    /// Desktop MonthlyBilling (2024+ branch): when the account date is after January, the months before the first
    /// payment month are entered as settled in a single column: month (FP−1) = charges × (FP−1). Null when nothing is entered.
    /// </summary>
    public static (string Month, decimal Amount)? PrepaidMonths(DateTime accountDate, string firstPaymentMonth, decimal charges)
    {
        if (accountDate.Month <= 1) return null;
        var index = Array.IndexOf(Months, firstPaymentMonth); // zero-based = (FP month number − 1)
        return index > 0 ? (Months[index - 1], charges * index) : null;
    }

    /// <summary>
    /// Validates in the desktop ValidEntries order, then the column limits. Upper-cases name and house no. like the desktop.
    /// existingStatus/existingCategory allow an unchanged legacy value (e.g. category "Invoice") on edit.
    /// </summary>
    public static Values Normalize(string? name, string? mpesaName, string? contact1, string? contact2, string? status, DateTime accountDate,
        string? category, int? estateId, string? houseNo, string? road, int paymentPeriod, decimal charges, DateTime? previousPayDate,
        decimal openingBalance, bool smsAllowed, bool whatsAppAllowed, string? firstPaymentMonth,
        string? existingStatus = null, string? existingCategory = null, string? existingContact1 = null, string? existingContact2 = null)
    {
        var n = (name ?? "").Trim().ToUpperInvariant();
        var m = (mpesaName ?? "").Trim();
        var t1 = (contact1 ?? "").Trim();
        var t2 = (contact2 ?? "").Trim();
        var s = (status ?? "").Trim();
        var c = (category ?? "").Trim();
        var f = (firstPaymentMonth ?? "").Trim();
        var h = (houseNo ?? "").Trim().ToUpperInvariant();
        var r = string.IsNullOrWhiteSpace(road) ? null : road.Trim();
        if (n.Length == 0) throw new ArgumentException("Name is required.");
        if (m.Length == 0) throw new ArgumentException("M-Pesa name is required.");
        if (t1.Length == 0) throw new ArgumentException("Tel number is required.");
        // Owner (26 Dec 2026): numbers are saved as 0 + 9 digits (07…, 01…), never 254/+254. An unchanged old number is kept.
        t1 = NormalizePhone(t1, "Tel number", existingContact1);
        t2 = NormalizePhone(t2, "Second tel number", existingContact2);
        if (!Periods.Contains(paymentPeriod)) throw new ArgumentException("Payment type is not selected.");
        if (!Statuses.Contains(s) && s != existingStatus) throw new ArgumentException("Customer status is not selected.");
        if (!Categories.Contains(c) && c != existingCategory) throw new ArgumentException("Customer type is not selected.");
        if (!Months.Contains(f)) throw new ArgumentException("Customer first payment month is not selected.");
        Limit(n, 100, "Name"); Limit(m, 255, "M-Pesa name"); Limit(t1, 10, "Tel number"); Limit(t2, 10, "Second tel number");
        Limit(h, 45, "House no."); Limit(r ?? "", 150, "Road");
        if (accountDate.Year < 1900 || accountDate.Year > 9999 || (previousPayDate is { } p && p.Year < 1900)) throw new ArgumentException("Use valid dates.");
        // Owner 29 Dec 2026: charges are required and above zero.
        if (charges <= 0 || decimal.Round(charges, 2) != charges || charges > AmountMax) throw new ArgumentException("Charges must be more than zero, with at most two decimal places.");
        if (decimal.Round(openingBalance, 2) != openingBalance || Math.Abs(openingBalance) > AmountMax) throw new ArgumentException("Opening balance must have at most two decimal places.");
        return new(n, m, t1, t2, s, accountDate.Date, c, estateId is > 0 ? estateId : null, h, r, paymentPeriod, charges, previousPayDate?.Date,
            openingBalance, smsAllowed, whatsAppAllowed, f);
    }

    /// <summary>
    /// Owner rule (19 Dec 2026): a new account cannot be back-dated into an earlier year or dated in the future.
    /// The account date must fall between 1 January of the current year and today. Edits apply it only when the date changes.
    /// </summary>
    public static void AccountDateInCurrentYear(DateTime accountDate, DateTime today)
    {
        if (accountDate.Date > today.Date) throw new ArgumentException("Account date cannot be in the future.");
        if (accountDate.Year < today.Year) throw new ArgumentException($"Account date must be in {today.Year}; an account cannot start in an earlier year.");
    }

    /// <summary>The tel numbers a customer row would hold: tel, plus second tel when entered. Both must differ.</summary>
    public static IReadOnlyList<string> Phones(string contact1, string contact2)
    {
        if (contact2.Length > 0 && string.Equals(PhoneKey(contact1) ?? contact1, PhoneKey(contact2) ?? contact2, StringComparison.Ordinal)) throw new ArgumentException("Second tel number must differ from the tel number.");
        return contact2.Length > 0 ? [contact1, contact2] : [contact1];
    }

    /// <summary>
    /// A customer number in its saved form: 0 + 9 digits. +254/254 + 9 digits and bare 9 digits starting 7 or 1 become 0 + 9 digits;
    /// spaces and dashes are ignored. Null when the value cannot be read as such a number (used to compare old stored values).
    /// </summary>
    public static string? PhoneKey(string? value)
    {
        var t = new string((value ?? "").Where(ch => ch is not (' ' or '-')).ToArray());
        if (t.StartsWith('+')) t = t[1..];
        if (t.Length == 0 || !t.All(char.IsAsciiDigit)) return null;
        if (t.Length == 12 && t.StartsWith("254", StringComparison.Ordinal)) t = t[3..];
        if (t.Length == 9) return t[0] is '7' or '1' ? "0" + t : null;
        return t.Length == 10 && t[0] == '0' ? t : null;
    }

    /// <summary>The number to save: empty stays empty; an unchanged old value (<paramref name="existing"/>) is kept; otherwise PhoneKey or refused.</summary>
    public static string NormalizePhone(string? value, string field, string? existing = null)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return "";
        if (existing is not null && string.Equals(v, existing.Trim(), StringComparison.Ordinal)) return v;
        return PhoneKey(v) ?? throw new ArgumentException($"{field} must be 10 digits starting with 0, for example 0712345678.");
    }

    private static void Limit(string value, int max, string field)
    {
        if (value.Length > max) throw new ArgumentException($"{field} must be at most {max} characters.");
        // varchar columns: characters outside printable ASCII would be stored as '?'.
        if (value.Any(ch => ch is < ' ' or > '~')) throw new ArgumentException($"{field}: use letters, digits, spaces and common punctuation only.");
    }
}

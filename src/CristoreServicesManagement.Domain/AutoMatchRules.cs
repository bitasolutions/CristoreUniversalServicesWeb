using System.Globalization;

namespace CristoreServicesManagement.Domain;

/// <summary>M24 automatic matching: which month a matched payment pays for, and the date it is posted with.</summary>
public static class AutoMatchRules
{
    /// <summary>
    /// The desktop "auto clear" month (CustomerService.GetPendingUnpaidMonth): the first month from the customer's first
    /// billed month with nothing paid. <paramref name="months"/> holds January..December paid values. Null when all are paid.
    /// </summary>
    public static int? FirstOpenMonth(int startingMonth, IReadOnlyList<decimal> months)
    {
        var start = startingMonth is >= 1 and <= 12 ? startingMonth : 1;
        for (var m = start; m <= 12; m++)
            if (months[m - 1] <= 0) return m;
        return null;
    }

    /// <summary>The M-Pesa transaction date (yyyy-MM-dd) when it is in the current year and not after today; otherwise today.</summary>
    public static DateTime PostingDate(string? transactionDate, DateTime todayEat) =>
        DateTime.TryParseExact((transactionDate ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            && d.Year == todayEat.Year && d.Date <= todayEat.Date
            ? d.Date
            : todayEat.Date;
}

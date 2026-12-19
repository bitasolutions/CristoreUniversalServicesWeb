namespace CristoreServicesManagement.Domain;

/// <summary>
/// Ported from desktop Frm/Invoices/CustomerOpeningBalance.cs (UniversalServices; identical in UniversalServices-lic),
/// "opening balance" and "charges" modes, scoped to one dbo.balance year row (owner decision). See docs/modules/M05-opening-balances-plan.md.
/// </summary>
public static class OpeningBalanceRules
{
    public const decimal BfMax = 99999999.99m;            // dbo.balance.bf decimal(10,2)
    public const decimal ChargesMax = 99999999.99m;       // dbo.balance.charges decimal(10,2)
    public const decimal BalanceMax = 9999999999999.99m;  // dbo.balance.cbalance / openingbalance decimal(15,2)
    public const int ReasonMin = 5;
    public const int ReasonMax = 500;

    public sealed record Opening(decimal Annual, decimal Bf, decimal Charges, decimal OpeningBalance, string Reason);

    /// <summary>Desktop opening mode: annual and balance forward entered, charges &gt; 0; opening balance = annual + bf.</summary>
    public static Opening ValidateOpening(decimal? annual, decimal? bf, decimal charges, string? reason)
    {
        if (annual is null) throw new ArgumentException("Annual balance is required.");
        if (bf is null) throw new ArgumentException("Balance forward is required.");
        var c = Charges(charges);
        var a = Amount(annual.Value, BalanceMax, "Annual balance");
        var b = Amount(bf.Value, BfMax, "Balance forward");
        var opening = Amount(a + b, BalanceMax, "Opening balance (annual + balance forward)");
        return new(a, b, c, opening, Reason(reason));
    }

    /// <summary>Desktop charges mode: paid = months − bf; cbalance = charges × 12 − paid.</summary>
    public static decimal ChargesBalance(decimal charges, decimal monthsPaid, decimal bf) =>
        Amount(charges * 12 - (monthsPaid - bf), BalanceMax, "Resulting current balance");

    public static decimal Charges(decimal charges)
    {
        if (charges <= 0) throw new ArgumentException("Charges are required and must be greater than zero.");
        return Amount(charges, ChargesMax, "Charges");
    }

    public static string Reason(string? reason)
    {
        var r = (reason ?? "").Trim();
        if (r.Length < ReasonMin) throw new ArgumentException($"A reason of at least {ReasonMin} characters is required.");
        if (r.Length > ReasonMax) throw new ArgumentException($"Reason must be at most {ReasonMax} characters.");
        return r;
    }

    private static decimal Amount(decimal value, decimal max, string field)
    {
        if (decimal.Round(value, 2) != value) throw new ArgumentException($"{field} must have at most two decimal places.");
        if (Math.Abs(value) > max) throw new ArgumentException($"{field} is too large.");
        return value;
    }
}

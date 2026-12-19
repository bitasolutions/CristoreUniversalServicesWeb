namespace CristoreServicesManagement.Domain;

/// <summary>
/// M12 money modes (owner decision 19 December 2026): exactly Cash, M-Pesa and Bank transfer, for payments received and
/// expense payments alike. Cash always uses the Petty cash account, M-Pesa the Mobile money account, Bank transfer a chosen bank account.
/// </summary>
public static class MoneyRules
{
    public const int ReferenceMax = 50;
    public static readonly string[] Modes = ["Cash", "M-Pesa", "Bank transfer"];

    public static string Mode(string? value) =>
        Modes.FirstOrDefault(m => string.Equals(m, (value ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Choose Cash, M-Pesa or Bank transfer.");

    /// <summary>The money_account.kind a mode pays into or out of.</summary>
    public static string KindFor(string mode) => mode switch
    {
        "Cash" => "Cash",
        "M-Pesa" => "MobileMoney",
        "Bank transfer" => "Bank",
        _ => throw new ArgumentException("Choose Cash, M-Pesa or Bank transfer.")
    };

    /// <summary>Trimmed and upper-cased; required for M-Pesa (the transaction code) and Bank transfer.</summary>
    public static string? Reference(string mode, string? value)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        if (v.Length == 0)
            return mode switch
            {
                "M-Pesa" => throw new ArgumentException("Enter the M-Pesa code."),
                "Bank transfer" => throw new ArgumentException("Enter the bank reference."),
                _ => null
            };
        if (v.Length > ReferenceMax || !v.All(ch => ch is >= ' ' and <= '~'))
            throw new ArgumentException($"Reference must be at most {ReferenceMax} letters, digits or common punctuation.");
        return v;
    }

    public const int AccountNameMax = 60, BankNameMax = 60, AccountNumberMax = 40;

    /// <summary>Required, trimmed, single spaces, case kept ("Petty cash"), printable ASCII.</summary>
    public static string AccountName(string? value)
    {
        var v = string.Join(' ', (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (v.Length == 0) throw new ArgumentException("Account name is required.");
        if (v.Length > AccountNameMax) throw new ArgumentException($"Account name must be at most {AccountNameMax} characters.");
        if (!v.All(ch => ch is >= ' ' and <= '~')) throw new ArgumentException("Account name: use letters, digits, spaces and common punctuation only.");
        return v;
    }

    /// <summary>Any sign (an account may start overdrawn), at most two decimal places.</summary>
    public static decimal OpeningBalance(decimal value)
    {
        if (Math.Abs(value) > ExpenseRules.AmountMax || decimal.Round(value, 2) != value)
            throw new ArgumentException("Opening balance must have at most two decimal places.");
        return value;
    }
}

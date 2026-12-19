namespace CristoreServicesManagement.Domain;

/// <summary>
/// M11 port of desktop Frm/Expenses (ExpenseType, AddExpense; identical in UniversalServices-lic) plus the owner-approved
/// simple payables: an expense is paid when entered (desktop behaviour) or saved as a bill (onaccount) and paid later, in full
/// or in parts. The desktop allowed empty and duplicate type names; here new or renamed names are required and unique.
/// </summary>
public static class ExpenseRules
{
    public const int TypeNameMax = 105, ServiceNameMax = 255, SupplierNameMax = 105, PhoneMax = 20, NotesMax = 255, MemoMax = 255, ReferenceMax = 50;
    public const decimal AmountMax = 9_999_999_999_999.99m;
    public static readonly string[] PaymentModes = ["Cash", "M-Pesa", "Bank", "Cheque"];

    /// <summary>Required, trimmed, single spaces, upper-cased (the desktop lists are in capitals), printable ASCII.</summary>
    public static string Name(string? value, int max, string label)
    {
        var v = string.Join(' ', (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        if (v.Length == 0) throw new ArgumentException($"{label} is required.");
        if (v.Length > max) throw new ArgumentException($"{label} must be at most {max} characters.");
        if (!Printable(v)) throw new ArgumentException($"{label}: use letters, digits, spaces and common punctuation only.");
        return v;
    }

    public static string? Optional(string? value, int max, string label)
    {
        var v = (value ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (v.Length == 0) return null;
        if (v.Length > max) throw new ArgumentException($"{label} must be at most {max} characters.");
        if (!Printable(v)) throw new ArgumentException($"{label}: use letters, digits, spaces and common punctuation only.");
        return v;
    }

    public static string? Phone(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return null;
        if (v.Length > PhoneMax || !v.All(ch => char.IsAsciiDigit(ch) || ch is '+' or ' ' or '-'))
            throw new ArgumentException("Phone: digits, spaces, + and - only, up to 20 characters.");
        return v;
    }

    public static decimal Charges(decimal value)
    {
        if (value < 0 || value > AmountMax || decimal.Round(value, 2) != value)
            throw new ArgumentException("Charges must be zero or more, with at most two decimal places.");
        return value;
    }

    public static decimal Amount(decimal value, string label = "Amount")
    {
        if (value <= 0 || value > AmountMax || decimal.Round(value, 2) != value)
            throw new ArgumentException($"{label} must be greater than zero, with at most two decimal places.");
        return value;
    }

    /// <summary>Not in the future (by the server's local date) and not before 2000.</summary>
    public static DateTime Date(DateTime value, DateTime today, string label = "Date")
    {
        var d = value.Date;
        if (d > today.Date) throw new ArgumentException($"{label} cannot be in the future.");
        if (d.Year < 2000) throw new ArgumentException($"{label} must be in 2000 or later.");
        return d;
    }

    public static string Mode(string? value)
    {
        var m = PaymentModes.FirstOrDefault(p => string.Equals(p, (value ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        return m ?? throw new ArgumentException("Choose how it was paid: " + string.Join(", ", PaymentModes) + ".");
    }

    public static string Status(bool payLater, decimal paid, decimal balance, DateTime? due, DateTime today) =>
        !payLater || balance <= 0 ? "Paid" : due is { } d && d.Date < today.Date ? "Overdue" : paid > 0 ? "Part paid" : "Unpaid";

    private static bool Printable(string v) => v.All(ch => ch is >= ' ' and <= '~');
}

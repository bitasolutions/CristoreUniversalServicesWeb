namespace CristoreServicesManagement.Domain;

/// <summary>
/// M12 invoices for credit customers (desktop Frm/Invoices/InvoiceGenerator: services with editable charges, no future date),
/// with quantities, a due date and part payments applied oldest invoice first.
/// </summary>
public static class InvoiceRules
{
    public const int DescriptionMax = 255, NotesMax = 255, ReasonMax = 150, DefaultDueDays = 30, MaxLines = 100;
    public const decimal QuantityMax = 9_999_999.99m;
    /// <summary>Desktop customer categories that may be invoiced; "Invoice" is the legacy name for Credit.</summary>
    public static readonly string[] CreditCategories = ["Credit", "Invoice"];

    public static string Number(string prefix, int n) => $"{prefix}-{n:000000}";

    public static decimal Line(decimal quantity, decimal unitPrice)
    {
        if (quantity <= 0 || quantity > QuantityMax || decimal.Round(quantity, 2) != quantity)
            throw new ArgumentException("Quantity must be greater than zero, with at most two decimal places.");
        if (unitPrice < 0 || unitPrice > ExpenseRules.AmountMax || decimal.Round(unitPrice, 2) != unitPrice)
            throw new ArgumentException("Price must be zero or more, with at most two decimal places.");
        return Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
    }

    public static string Status(bool cancelled, decimal total, decimal paid, DateTime dueDate, DateTime today) =>
        cancelled ? "Cancelled"
        : paid >= total ? "Paid"
        : dueDate.Date < today.Date ? "Overdue"
        : paid > 0 ? "Part paid"
        : "Unpaid";

    /// <summary>Spreads a payment over open invoices in the order given (oldest first), skipping settled ones.</summary>
    public static IReadOnlyList<(int InvoiceId, decimal Amount)> Allocate(decimal amount, IReadOnlyList<(int InvoiceId, decimal Balance)> oldestFirst)
    {
        if (amount > oldestFirst.Where(i => i.Balance > 0).Sum(i => i.Balance))
            throw new ArgumentException("The payment is more than the customer owes on invoices.");
        var result = new List<(int, decimal)>();
        var left = amount;
        foreach (var (id, balance) in oldestFirst)
        {
            if (left <= 0) break;
            if (balance <= 0) continue;
            var applied = Math.Min(left, balance);
            result.Add((id, applied));
            left -= applied;
        }
        return result;
    }
}

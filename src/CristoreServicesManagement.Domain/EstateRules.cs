namespace CristoreServicesManagement.Domain;

/// <summary>
/// Ported from desktop frmEstate.IsValidEntry (UniversalServices, identical in UniversalServices-lic),
/// in the same order, plus the column limits of canonical dbo.estate the desktop did not check.
/// </summary>
public static class EstateRules
{
    public const int CodeMax = 5;      // dbo.estate.estate_no varchar(5)
    public const int NameMax = 255;    // dbo.estate.estate varchar(255)
    public const decimal ChargesMax = 9999999999999.99m; // decimal(15,2)

    public sealed record Values(string Code, string Name, int StartNo, decimal Charges);

    /// <summary>Trims and upper-cases like the desktop, then validates. Throws ArgumentException with a user-facing message.</summary>
    public static Values Normalize(string? code, string? name, int startNo, decimal charges)
    {
        var n = (name ?? "").Trim().ToUpperInvariant();
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (n.Length == 0) throw new ArgumentException("Name is required.");
        if (c.Length == 0) throw new ArgumentException("Estate code is required.");
        if (c.Length > CodeMax) throw new ArgumentException($"Estate code must be at most {CodeMax} characters.");
        if (n.Length > NameMax) throw new ArgumentException($"Name must be at most {NameMax} characters.");
        // The columns are varchar: anything outside printable ASCII would be stored as '?'.
        if (!IsPrintableAscii(c) || !IsPrintableAscii(n)) throw new ArgumentException("Use letters, digits, spaces and common punctuation only.");
        if (charges <= 0) throw new ArgumentException("Charges are required and must be greater than zero.");
        if (decimal.Round(charges, 2) != charges || charges > ChargesMax) throw new ArgumentException("Charges must have at most two decimal places.");
        if (startNo < 1) throw new ArgumentException("Start number must be 1 or more.");
        return new(c, n, startNo, charges);
    }

    private static bool IsPrintableAscii(string value) => value.All(ch => ch is >= ' ' and <= '~');
}

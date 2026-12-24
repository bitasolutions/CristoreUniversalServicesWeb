using System.Text.RegularExpressions;

namespace CristoreServicesManagement.Domain;

/// <summary>
/// M21 system account numbers (company letter + running number, e.g. K1, K2) and customer ID numbers.
/// New in the web port; the desktop had neither. See docs/superpowers/specs/2026-12-24-mpesa-automation-design.md (A).
/// </summary>
public static partial class SystemAccountRules
{
    public const int IdNoMaxLength = 30;

    /// <summary>Company letter: 1 to 5 letters A–Z, stored upper-case.</summary>
    public static string NormalizePrefix(string? prefix)
    {
        var value = (prefix ?? "").Trim().ToUpperInvariant();
        if (!PrefixPattern().IsMatch(value)) throw new ArgumentException("Company letter: use 1 to 5 letters A to Z.");
        return value;
    }

    public static string Format(string prefix, int number) => $"{prefix}{number}";

    /// <summary>The form used to compare numbers typed by people: upper-case, no spaces or hyphens (<c>k 1-2</c> → <c>K12</c>).</summary>
    public static string Match(string? value) =>
        (value ?? "").ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);

    /// <summary>Trimmed, upper-case, inner spaces removed; blank becomes null so blanks never collide.</summary>
    public static string? NormalizeIdNo(string? value)
    {
        var id = (value ?? "").Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        if (id.Length == 0) return null;
        if (id.Length > IdNoMaxLength || !IdPattern().IsMatch(id)) throw new ArgumentException("ID number: up to 30 letters, digits, / or -.");
        return id;
    }

    [GeneratedRegex("^[A-Z]{1,5}$")]
    private static partial Regex PrefixPattern();

    [GeneratedRegex("^[A-Z0-9/-]+$")]
    private static partial Regex IdPattern();
}

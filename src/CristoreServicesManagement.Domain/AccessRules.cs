using System.Text.RegularExpressions;

namespace CristoreServicesManagement.Domain;

/// <summary>
/// M07 web roles and users (web-only; the desktop's free-text dbo.user role is not used). Role codes are permanent keys that
/// app.Users.RoleName references; display names are free to change except for the built-in Admin and User roles.
/// All methods throw ArgumentException with a user-facing message.
/// </summary>
public static partial class AccessRules
{
    public const string AdminRole = "admin";
    public const string UserRole = "user";
    public const int RoleNameMax = 50;
    public const int UsernameMin = 3, UsernameMax = 50;
    /// <summary>Same bounds as the self-service change-password endpoint.</summary>
    public const int PasswordMin = 4, PasswordMax = 128; // owner rule (29 Dec 2026): at least 4 characters, nothing else (128 is only a size guard)

    public static bool IsBuiltIn(string code) => code is AdminRole or UserRole;

    public static string RoleName(string? name)
    {
        var n = Regex.Replace((name ?? "").Trim(), @"\s+", " ");
        if (n.Length < 2) throw new ArgumentException("Role name must be at least 2 characters.");
        if (n.Length > RoleNameMax) throw new ArgumentException($"Role name must be at most {RoleNameMax} characters.");
        if (!RoleNamePattern().IsMatch(n)) throw new ArgumentException("Role name: use letters, digits, spaces, '-' and '_' only.");
        return n;
    }

    /// <summary>Distinct, known permissions in the order of <paramref name="known"/>.</summary>
    public static IReadOnlyList<string> Permissions(IEnumerable<string?>? input, IReadOnlyList<string> known)
    {
        var given = (input ?? []).Select(p => (p ?? "").Trim()).ToHashSet(StringComparer.Ordinal);
        var unknown = given.Where(p => !known.Contains(p)).ToList();
        if (unknown.Count > 0) throw new ArgumentException($"Unknown permission: {string.Join(", ", unknown)}.");
        return known.Where(given.Contains).ToList();
    }

    public static string Username(string? username)
    {
        var u = (username ?? "").Trim();
        if (u.Length < UsernameMin || u.Length > UsernameMax)
            throw new ArgumentException($"Username must be {UsernameMin} to {UsernameMax} characters.");
        if (!UsernamePattern().IsMatch(u))
            throw new ArgumentException("Username: start with a letter or digit and use letters, digits, '.', '_' and '-' only (no spaces).");
        return u;
    }

    public static string Password(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < PasswordMin || password.Length > PasswordMax)
            throw new ArgumentException($"Use a password of at least {PasswordMin} characters.");
        return password;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 _-]*$")]
    private static partial Regex RoleNamePattern();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex UsernamePattern();
}

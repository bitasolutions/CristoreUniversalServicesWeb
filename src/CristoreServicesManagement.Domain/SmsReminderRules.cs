using System.Globalization;
using System.Text.RegularExpressions;

namespace CristoreServicesManagement.Domain;

public static partial class SmsReminderRules
{
    // GSM 03.38 default alphabet; escape-table characters consume two septets.
    private const string Gsm = "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";
    private const string Extended = "\f^{}\\[~]|€";
    [GeneratedRegex("<[^<>]*>")]
    private static partial Regex Tokens();

    /// <summary>A value that is missing (no system account number, no paybill) leaves its token, so Measure refuses the message.</summary>
    public static string Render(string template, string customer, decimal? balance, string company, string tel, decimal? paid, DateTime date,
        string? systemAccount = null, string? paybill = null, string? code = null)
    {
        var values = new Dictionary<string, string> {
            ["<Customer Name>"] = customer.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? customer,
            ["<Bal>"] = balance?.ToString("N2", CultureInfo.InvariantCulture) ?? "<Bal>", ["<Name>"] = company, ["<Tel>"] = tel,
            ["<Paid>"] = paid?.ToString("N2", CultureInfo.InvariantCulture) ?? "<Paid>", ["<Month>"] = date.ToString("MMMM", CultureInfo.InvariantCulture),
            ["<SysAcc>"] = string.IsNullOrWhiteSpace(systemAccount) ? "<SysAcc>" : systemAccount,
            ["<Paybill>"] = string.IsNullOrWhiteSpace(paybill) ? "<Paybill>" : paybill,
            ["<Code>"] = string.IsNullOrWhiteSpace(code) ? "<Code>" : code
        };
        return Tokens().Replace(template, match => values.GetValueOrDefault(match.Value, match.Value));
    }

    public static (string Encoding, int Units, int Limit, string? Error) Measure(string message, bool placeholders = true)
    {
        var gsm = message.All(c => Gsm.Contains(c) || Extended.Contains(c));
        var units = gsm ? message.Sum(c => Extended.Contains(c) ? 2 : 1) : message.Length;
        var limit = gsm ? 160 : 70;
        var error = string.IsNullOrWhiteSpace(message) ? "The rendered message is empty."
            : placeholders && (message.Contains('<') || message.Contains('>')) ? "The rendered message contains an unresolved or unknown placeholder."
            : units > limit ? $"The rendered message exceeds one SMS ({units}/{limit} units). Shorten the message; no text was truncated."
            : null;
        return (gsm ? "GSM-7" : "Unicode", units, limit, error);
    }
}

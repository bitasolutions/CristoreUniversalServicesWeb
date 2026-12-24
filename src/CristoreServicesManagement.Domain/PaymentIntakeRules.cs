using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CristoreServicesManagement.Domain;

/// <summary>A received payment from any source, before it is written to dbo.mpesa_details. Times are EAT.</summary>
public sealed record IncomingPayment(string Source, string TransactionId, string? ShortCode, decimal Amount, DateTime PaidAtEat,
    string? Name, string? Phone, string? BillRef);

public static class PaymentSources
{
    public const string C2b = "c2b";
    public const string Pull = "pull";
    public const string Family = "family";
    public const string Equity = "equity";
}

/// <summary>
/// M22 payment intake: reads M-Pesa C2B (also Family Bank, same field names), Equity Bank and pull payloads into one shape,
/// keeps only real Kenyan mobile numbers (Safaricom may send masked or hashed ones), and handles the per-company link secret.
/// </summary>
public static class PaymentIntakeRules
{
    public const int TransactionIdMax = 40;
    private static readonly string[] EquityTimeFormats = ["yyyy-MM-dd HH:mm:ss", "yyyyMMddHHmmss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.fff", "dd/MM/yyyy HH:mm:ss"];

    public static IncomingPayment FromC2b(string json, string source, DateTime nowEat)
    {
        var o = Read(json);
        return Build(source, Text(o, "TransID"), Text(o, "BusinessShortCode"), Text(o, "TransAmount"),
            Time(Text(o, "TransTime"), ["yyyyMMddHHmmss"], nowEat),
            Name(Text(o, "FirstName"), Text(o, "MiddleName"), Text(o, "LastName")), Text(o, "MSISDN"), Text(o, "BillRefNumber"));
    }

    public static IncomingPayment FromEquity(string json, DateTime nowEat)
    {
        var o = Read(json);
        return Build(PaymentSources.Equity, Text(o, "bankreference"), Text(o, "billerCode"), Text(o, "billAmount"),
            Time(Text(o, "transactionDate"), EquityTimeFormats, nowEat), Name(Text(o, "debitcustname")), Text(o, "phonenumber"), Text(o, "billNumber"));
    }

    public static IncomingPayment FromPull(string transactionId, DateTime trxDate, string? msisdn, string? billReference, string amount, string shortCode) =>
        Build(PaymentSources.Pull, transactionId, shortCode, amount, trxDate, null, msisdn, billReference);

    /// <summary>Local form 0XXXXXXXXX (as SMS rows store it), or null when the number is masked, hashed or not a Kenyan mobile.</summary>
    public static string? RealPhone(string? msisdn)
    {
        var t = new string((msisdn ?? "").Where(ch => ch is not (' ' or '-')).ToArray()).TrimStart('+');
        if (t.Length == 0 || !t.All(char.IsAsciiDigit)) return null;
        if (t.StartsWith("254", StringComparison.Ordinal)) t = t[3..];
        else if (t.StartsWith('0')) t = t[1..];
        return t.Length == 9 && t[0] is '7' or '1' ? "0" + t : null;
    }

    public static string NewSecret() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    public static bool Matches(byte[]? stored, string? secret) =>
        stored is { Length: 32 } && !string.IsNullOrEmpty(secret) && CryptographicOperations.FixedTimeEquals(stored, Hash(secret));

    private static IncomingPayment Build(string source, string? transactionId, string? shortCode, string? amount, DateTime paidAt,
        string? name, string? phone, string? billRef)
    {
        var id = (transactionId ?? "").Trim();
        if (id.Length == 0) throw new ArgumentException("The transaction id is missing.");
        if (id.Length > TransactionIdMax) throw new ArgumentException("The transaction id is too long.");
        if (!decimal.TryParse((amount ?? "").Replace(",", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ArgumentException("The amount must be a positive number.");
        var code = Blank(shortCode);
        var reference = Blank(billRef);
        return new(source, id, code is null ? null : Cut(code, 50), decimal.Round(value, 2), paidAt, name is null ? null : Cut(name, 200),
            RealPhone(phone), reference is null ? null : Cut(reference, 50));
    }

    private static Dictionary<string, string?> Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("The payment is not a JSON object.");
            var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in doc.RootElement.EnumerateObject())
                map[p.Name] = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number => p.Value.GetRawText(),
                    _ => null
                };
            return map;
        }
        catch (JsonException) { throw new ArgumentException("The payment is not valid JSON."); }
    }

    private static string? Text(Dictionary<string, string?> o, string key) => o.TryGetValue(key, out var v) ? v : null;

    private static DateTime Time(string? value, string[] formats, DateTime nowEat) =>
        DateTime.TryParseExact((value ?? "").Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : nowEat;

    private static string? Name(params string?[] parts)
    {
        var words = parts.SelectMany(p => (p ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var name = string.Join(' ', words);
        return name.Length == 0 ? null : name;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}

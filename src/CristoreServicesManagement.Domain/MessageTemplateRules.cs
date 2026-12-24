namespace CristoreServicesManagement.Domain;

/// <summary>
/// M08 port of desktop Frm/Communication/Templates/SmsTemplate and Helpers/RecreateMessage (UniversalServices; identical in -lic).
/// dbo.TblSms: messagetitle varchar(55), template varchar(160) (one SMS), templatetype 'Sms', and one *identifiers column per
/// placeholder holding the token when used, "" otherwise. RecreateMessage only replaces a token when its identifier column is set,
/// so the web derives the identifiers from the saved text (the desktop took them from checkboxes, which could disagree with it).
/// </summary>
public static class MessageTemplateRules
{
    public const string Type = "Sms";
    public const int TitleMax = 55;
    public const int TemplateMax = 160;
    /// <summary>The desktop payment-receipt flow looks this template up by title (CustomerService: messagetitle='payment receipt').</summary>
    public const string PaymentReceiptTitle = "PAYMENT RECEIPT";

    /// <summary>M21: the template the "Send account number" button uses.</summary>
    public const string AccountNumberTitle = "ACCOUNT NUMBER";

    /// <summary>M24: the thank-you an unmatched Buy Goods payment gets (the receipt itself uses PAYMENT RECEIPT).</summary>
    public const string PaymentReceivedTitle = "PAYMENT RECEIVED";

    public const string CustomerName = "<Customer Name>", Balance = "<Bal>", CompanyName = "<Name>", CompanyTel = "<Tel>", Paid = "<Paid>", Month = "<Month>";
    /// <summary>M21 web-only tokens (no TblSms identifier columns): the customer's system account number and the company paybill/till.</summary>
    public const string SystemAccount = "<SysAcc>", Paybill = "<Paybill>";
    /// <summary>M24 web-only token: the M-Pesa code of the payment a receipt is for.</summary>
    public const string Code = "<Code>";
    public static readonly string[] Tokens = [CustomerName, Balance, CompanyName, CompanyTel, Paid, Month, SystemAccount, Paybill, Code];

    public sealed record Values(string Title, string Template, string Member, string Balance, string Name, string Tel, string Paid, string Month);

    /// <summary>Title required, upper-cased (desktop CharacterCasing.Upper); message required, one SMS (160), single line. Throws ArgumentException.</summary>
    public static Values Normalize(string? title, string? template)
    {
        var t = (title ?? "").Trim().ToUpperInvariant();
        if (t.Length == 0) throw new ArgumentException("Title is required.");
        if (t.Length > TitleMax) throw new ArgumentException($"Title must be at most {TitleMax} characters.");
        if (!Printable(t)) throw new ArgumentException("Title: use letters, digits, spaces and common punctuation only.");
        // Line breaks become spaces: the column is one SMS and the desktop templates are single-line.
        var m = (template ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (m.Length == 0) throw new ArgumentException("Message is required.");
        if (m.Length > TemplateMax) throw new ArgumentException($"Message must be at most {TemplateMax} characters (one SMS).");
        if (!Printable(m)) throw new ArgumentException("Message: use letters, digits, spaces and common punctuation only.");
        string Flag(string token) => m.Contains(token, StringComparison.Ordinal) ? token : "";
        return new(t, m, Flag(CustomerName), Flag(Balance), Flag(CompanyName), Flag(CompanyTel), Flag(Paid), Flag(Month));
    }

    private static bool Printable(string v) => v.All(ch => ch is >= ' ' and <= '~');
}

namespace CristoreServicesManagement.Domain;

/// <summary>
/// Ported from desktop Frm/Estate/CompanyDetail.IsValid and Frm/Communication/Settings/SmsSettings (UniversalServices; identical in
/// UniversalServices-lic), plus the canonical dbo.company_details / dbo.tblsmssettings column limits the desktop did not check.
/// See docs/modules/M06-M10-settings-roles-messaging-mpesa-plan.md.
/// </summary>
public static class SettingsRules
{
    public const int LogoMaxBytes = 1024 * 1024;

    public sealed record Company(string Name, string Address, string Contact, string Email, string Footer1, string Footer2, string Lnm,
        bool SendPaymentReceipt, bool AutoClear, bool EnableWhatsApp, bool MpesaApi, string ServerUrl, bool UseWhatApi, string WhatApiBaseUrl,
        string? NewWhatApiKey, string InstanceName, string SenderNo, bool CurrentMonthAsStartMonth, bool UseSmsGatewayApp);

    public sealed record Sms(string ComNo, int? Baud, int? GsmTimeOut, string ApiAddress, string? NewApiKey, string SenderId, string PartnerId,
        int? Mode, int? Pin, string WhatsApp);

    /// <summary>Desktop order: name, address, contact required; name and address upper-cased. Throws ArgumentException with a user-facing message.</summary>
    public static Company NormalizeCompany(string? name, string? address, string? contact, string? email, string? footer1, string? footer2, string? lnm,
        bool sendPaymentReceipt, bool autoClear, bool enableWhatsApp, bool mpesaApi, string? serverUrl, bool useWhatApi, string? whatApiBaseUrl,
        string? newWhatApiKey, string? instanceName, string? senderNo, bool currentMonthAsStartMonth, bool useSmsGatewayApp)
    {
        var n = Line(name, "Name", 255).ToUpperInvariant();
        var a = Line(address, "Address", 110).ToUpperInvariant();
        var c = Line(contact, "Contact", 50);
        if (n.Length == 0) throw new ArgumentException("Name is required.");
        if (a.Length == 0) throw new ArgumentException("Address is required.");
        if (c.Length == 0) throw new ArgumentException("Contact is required.");
        var e = Line(email, "Email", 100);
        if (e.Length > 0 && (!e.Contains('@') || e.Contains(' '))) throw new ArgumentException("Enter a valid email address, or leave it empty.");
        var key = string.IsNullOrEmpty(newWhatApiKey) ? null : Line(newWhatApiKey, "WhatsApp API key", 150);
        // Desktop: enabling the SMS gateway switches both WhatsApp options off.
        if (useSmsGatewayApp) enableWhatsApp = useWhatApi = false;
        return new(n, a, c, e, Block(footer1, "Footer 1"), Block(footer2, "Footer 2"), Line(lnm, "Till / paybill (LNM)", 30),
            sendPaymentReceipt, autoClear, enableWhatsApp, mpesaApi, Url(serverUrl, "M-Pesa API URL", 150), useWhatApi,
            Url(whatApiBaseUrl, "WhatsApp API URL", 150), key, Line(instanceName, "WhatsApp instance", 50), Line(senderNo, "WhatsApp number", 50),
            currentMonthAsStartMonth, useSmsGatewayApp);
    }

    public static Sms NormalizeSms(string? comNo, int? baud, int? gsmTimeOut, string? apiAddress, string? newApiKey, string? senderId,
        string? partnerId, int? mode, int? pin, string? whatsApp)
    {
        if (baud is < 0 || gsmTimeOut is < 0 || mode is < 0 || pin is < 0) throw new ArgumentException("Baud, timeout, mode and pin cannot be negative.");
        var w = Line(whatsApp, "WhatsApp test number", 13);
        // Desktop test-WhatsApp rule: international format without the leading 0.
        if (w.Length > 0 && (w.StartsWith('0') || !w.All(char.IsAsciiDigit))) throw new ArgumentException("WhatsApp number must be digits in 254… format (no leading 0).");
        var key = string.IsNullOrEmpty(newApiKey) ? null : Line(newApiKey, "SMS API key", 64);
        return new(Line(comNo, "COM port", 55), baud, gsmTimeOut, Url(apiAddress, "SMS API address", 100), key, Line(senderId, "Sender id", 100),
            Line(partnerId, "Partner id", 100), mode, pin, w);
    }

    /// <summary>Accepts PNG, JPEG or BMP (checked by content, not name) up to 1 MB. Returns the bytes and content type.</summary>
    public static (byte[] Bytes, string ContentType) Logo(string base64)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new ArgumentException("The logo could not be read. Choose a PNG, JPEG or BMP image."); }
        if (bytes.Length == 0) throw new ArgumentException("The logo is empty.");
        if (bytes.Length > LogoMaxBytes) throw new ArgumentException("The logo must be at most 1 MB.");
        return (bytes, ImageType(bytes) ?? throw new ArgumentException("The logo must be a PNG, JPEG or BMP image."));
    }

    public static string? ImageType(byte[] b) =>
        b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 ? "image/png"
        : b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "image/jpeg"
        : b.Length >= 2 && b[0] == 0x42 && b[1] == 0x4D ? "image/bmp"
        : b.Length >= 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 ? "image/gif" // legacy desktop logos may be GIF (served, not accepted)
        : null;

    // varchar columns: anything outside printable ASCII would be stored as '?'.
    private static string Line(string? value, string field, int max)
    {
        var v = (value ?? "").Trim();
        if (v.Length > max) throw new ArgumentException($"{field} must be at most {max} characters.");
        if (!v.All(ch => ch is >= ' ' and <= '~')) throw new ArgumentException($"{field}: use letters, digits, spaces and common punctuation only.");
        return v;
    }

    private static string Block(string? value, string field)
    {
        var v = (value ?? "").Trim();
        if (v.Length > 2000) throw new ArgumentException($"{field} must be at most 2000 characters.");
        if (!v.All(ch => ch is >= ' ' and <= '~' or '\r' or '\n')) throw new ArgumentException($"{field}: use letters, digits, spaces and common punctuation only.");
        return v;
    }

    private static string Url(string? value, string field, int max)
    {
        var v = Line(value, field, max);
        if (v.Length > 0 && (!Uri.TryCreate(v, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            throw new ArgumentException($"{field} must be a full http(s) address, or empty.");
        return v;
    }
}

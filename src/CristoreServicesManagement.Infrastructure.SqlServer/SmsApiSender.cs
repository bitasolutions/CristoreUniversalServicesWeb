using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Domain;
using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>Desktop SMS API protocol, shared by test sends and reminders. No automatic retries.</summary>
public sealed class SmsApiSender(HttpClient http, ITenantConnectionFactory connections, IDesktopSecretProtector protector) : ISmsApiSender
{
    private async Task<Settings?> Load(CancellationToken ct)
    {
        await using var c = await connections.OpenAsync(ct);
        return await c.QuerySingleOrDefaultAsync<Settings>(new CommandDefinition(
            "SELECT TOP (1) id AS Id, apiaddress AS ApiAddress, apikey AS ApiKey, senderid AS SenderId, partnerid AS PartnerId FROM dbo.tblsmssettings ORDER BY id", cancellationToken: ct));
    }
    private string? Error(Settings? s) => s is null || string.IsNullOrWhiteSpace(s.ApiAddress) ? "Save the SMS API address in SMS settings first."
        : string.IsNullOrEmpty(s.ApiKey) ? "Save the SMS API key in SMS settings first."
        : !protector.Configured ? "SMS sending needs the server's desktop-compatible key cipher, which is not configured yet."
        : Address(s) is null ? "The saved SMS API address is not a full http(s) address." : null;
    private static Uri? Address(Settings s)
    {
        var value = s.ApiAddress!.Trim();
        return Uri.TryCreate((value.EndsWith('/') ? value : value + "/").ToLowerInvariant(), UriKind.Absolute, out var url)
            && url.Scheme is "http" or "https" ? url : null;
    }
    public async Task<SmsApiConfiguration> Configuration(CancellationToken ct)
    {
        var s = await Load(ct);
        return new(StoreSql.Version(s ?? (object)"missing"), s?.SenderId ?? "", Error(s));
    }
    public async Task<SmsApiResult> Send(string mobile, string message, string? expectedVersion, CancellationToken ct)
    {
        mobile = SettingsRules.KenyanMobile(mobile);
        var s = await Load(ct);
        if (Error(s) is { } error) throw new ArgumentException(error);
        if (expectedVersion is not null && expectedVersion != StoreSql.Version(s!))
            throw new ArgumentException("The SMS settings changed. Make a new preview.");
        var url = Address(s!)!;
        string key;
        try { key = protector.Unprotect(s!.ApiKey!); }
        catch (Exception e) when (e is not OperationCanceledException) { throw new ArgumentException("The saved SMS API key could not be opened. Save it again in SMS settings."); }
        var payload = new Payload(key, s!.PartnerId ?? "", message, s.SenderId ?? "", mobile);
        string state; string description;
        try
        {
            using var response = await http.PostAsJsonAsync(url, payload, ct);
            var first = Parse(await response.Content.ReadAsStringAsync(ct))?.Responses?.FirstOrDefault();
            state = (int)response.StatusCode == 200 && first?.Code == "200" ? "Accepted"
                : (int)response.StatusCode == 200 && int.TryParse(first?.Code, out _) ? "Rejected" : "Unknown";
            description = Clip(first?.Description) ?? (response.IsSuccessStatusCode ? "The SMS API gave no response details." : $"The SMS API answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            state = "Unknown";
            description = e is OperationCanceledException ? "The SMS API did not answer in time." : "The SMS API could not be reached.";
        }
        return new(state, description, url.Host, s.Id);
    }
    public async Task<decimal?> Balance(CancellationToken ct)
    {
        var s = await Load(ct);
        if (Error(s) is not null) return null;
        string key;
        try { key = protector.Unprotect(s!.ApiKey!); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
        // Desktop: the API address's scheme and host, then /api/services/getbalance with the key and partner in the query.
        var url = $"{Address(s!)!.GetLeftPart(UriPartial.Authority)}/api/services/getbalance?apikey={Uri.EscapeDataString(key)}&partnerID={Uri.EscapeDataString(s!.PartnerId ?? "")}";
        try
        {
            using var response = await http.GetAsync(url, ct);
            if ((int)response.StatusCode != 200) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("response-code", out var code) || Text(code) != "200") return null;
            return root.TryGetProperty("credit", out var credit) && decimal.TryParse(Text(credit), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { return null; }
    }
    private static string? Text(JsonElement e) => e.ValueKind switch { JsonValueKind.String => e.GetString()?.Trim(), JsonValueKind.Number => e.GetRawText(), _ => null };
    private static string? Clip(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length > 200 ? v.Trim()[..200] : v.Trim();
    private static Response? Parse(string body) { try { return JsonSerializer.Deserialize<Response>(body); } catch (JsonException) { return null; } }
    private sealed record Settings(int Id, string? ApiAddress, string? ApiKey, string? SenderId, string? PartnerId);
    private sealed record Payload(
        [property: JsonPropertyName("apikey")] string ApiKey, [property: JsonPropertyName("partnerID")] string PartnerId,
        [property: JsonPropertyName("message")] string Message, [property: JsonPropertyName("shortcode")] string ShortCode,
        [property: JsonPropertyName("mobile")] string Mobile);
    private sealed record Response([property: JsonPropertyName("responses")] List<Item>? Responses);
    private sealed record Item([property: JsonPropertyName("response-code")] JsonElement RawCode, [property: JsonPropertyName("response-description")] string? Description)
    {
        public string? Code => RawCode.ValueKind switch { JsonValueKind.String => RawCode.GetString(), JsonValueKind.Number => RawCode.GetRawText(), _ => null };
    }
}

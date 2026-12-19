using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// Port of the desktop SmsSettings "Test SMS" (CommunicationService.SendMessage / ApiResponsesList / Result): POST
/// {apikey, partnerID, message, shortcode, mobile} as JSON to the tenant's lower-cased SMS API address (with a trailing slash). It counts as
/// sent only when the HTTP status is 200 and the first "responses" item has response-code "200". The API key is decrypted on the
/// server only (desktop-compatible cipher) and is never returned, logged or audited. Every attempt is audited.
/// </summary>
public sealed class SmsTestSender(HttpClient http, ITenantConnectionFactory connections, IDesktopSecretProtector protector, TimeProvider clock) : ISmsTestSender
{
    public const string TestMessage = "This is Test Message";

    public async Task<SmsTestResult> SendTest(SmsTestRequest request, Actor actor, CancellationToken ct)
    {
        var mobile = SettingsRules.KenyanMobile(request?.Tel);
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        var s = await c.QuerySingleOrDefaultAsync<Settings>(new CommandDefinition(
            "SELECT TOP (1) id AS Id, apiaddress AS ApiAddress, apikey AS ApiKey, senderid AS SenderId, partnerid AS PartnerId FROM dbo.tblsmssettings ORDER BY id",
            cancellationToken: ct));
        if (s is null || string.IsNullOrWhiteSpace(s.ApiAddress)) throw new ArgumentException("Save the SMS API address in SMS settings first.");
        if (string.IsNullOrEmpty(s.ApiKey)) throw new ArgumentException("Save the SMS API key in SMS settings first.");
        if (!protector.Configured) throw new ArgumentException("Test SMS needs the server's desktop-compatible key cipher, which is not configured yet.");
        var trimmed = s.ApiAddress.Trim();
        if (!Uri.TryCreate((trimmed.EndsWith('/') ? trimmed : trimmed + "/").ToLowerInvariant(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new ArgumentException("The saved SMS API address is not a full http(s) address.");
        var payload = new Payload(protector.Unprotect(s.ApiKey), s.PartnerId ?? "", TestMessage, s.SenderId ?? "", mobile);

        bool sent; string description;
        try
        {
            using var response = await http.PostAsJsonAsync(url, payload, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var first = Parse(body)?.Responses?.FirstOrDefault();
            sent = response.IsSuccessStatusCode && (int)response.StatusCode == 200 && first?.Code == "200";
            description = Clip(first?.Description) ?? (response.IsSuccessStatusCode ? "The SMS API gave no response details." : $"The SMS API answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            sent = false;
            description = e is TaskCanceledException ? "The SMS API did not answer in time." : "The SMS API could not be reached.";
        }

        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'SmsSettings',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action = sent ? "SmsTestSent" : "SmsTestFailed", entityId = s.Id, details = JsonSerializer.Serialize(new { mobile, host = url.Host, description }),
                now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, cancellationToken: ct));
        return new(sent, mobile, sent ? description ?? "Sent." : description);
    }

    private static string? Clip(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length > 200 ? v.Trim()[..200] : v.Trim();

    private static Response? Parse(string body)
    {
        try { return JsonSerializer.Deserialize<Response>(body); } catch (JsonException) { return null; }
    }

    private sealed record Settings(int Id, string? ApiAddress, string? ApiKey, string? SenderId, string? PartnerId);
    private sealed record Payload(
        [property: JsonPropertyName("apikey")] string ApiKey, [property: JsonPropertyName("partnerID")] string PartnerId,
        [property: JsonPropertyName("message")] string Message, [property: JsonPropertyName("shortcode")] string ShortCode,
        [property: JsonPropertyName("mobile")] string Mobile);
    private sealed record Response([property: JsonPropertyName("responses")] List<Item>? Responses);
    private sealed record Item([property: JsonPropertyName("response-code")] JsonElement RawCode, [property: JsonPropertyName("response-description")] string? Description)
    {
        // Gateways send the code as a string or a number.
        public string? Code => RawCode.ValueKind switch { JsonValueKind.String => RawCode.GetString(), JsonValueKind.Number => RawCode.GetRawText(), _ => null };
    }
}

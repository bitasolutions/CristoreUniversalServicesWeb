using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M22 Safaricom pull (ported from the reference MpesaPullWorker): OAuth client-credentials token, then
/// POST pulltransactions/v1/query for one shortcode and window. The key, secret and token never leave this class.
/// </summary>
public sealed class SafaricomPullClient(HttpClient http) : ISafaricomPullClient
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    public async Task<IReadOnlyList<PullTransaction>> Query(string baseUrl, string key, string secret, string shortCode, DateTime startEat, DateTime endEat,
        CancellationToken ct)
    {
        var root = baseUrl.TrimEnd('/');
        using var auth = new HttpRequestMessage(HttpMethod.Get, root + "/oauth/v1/generate?grant_type=client_credentials");
        auth.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{key}:{secret}")));
        using var authResponse = await http.SendAsync(auth, ct);
        if (!authResponse.IsSuccessStatusCode) throw new PullFailedException($"Safaricom sign-in failed (HTTP {(int)authResponse.StatusCode}). Check the M-Pesa API key and secret.");
        var token = (await ReadJson(authResponse, ct)).TryGetProperty("access_token", out var t) ? t.GetString() : null;
        if (string.IsNullOrEmpty(token)) throw new PullFailedException("Safaricom sign-in returned no token.");

        using var query = new HttpRequestMessage(HttpMethod.Post, root + "/pulltransactions/v1/query")
        {
            Content = JsonContent.Create(new Dictionary<string, string>
            {
                ["ShortCode"] = shortCode,
                ["StartDate"] = startEat.ToString(TimeFormat, CultureInfo.InvariantCulture),
                ["EndDate"] = endEat.ToString(TimeFormat, CultureInfo.InvariantCulture),
                ["OffSetValue"] = "0"
            })
        };
        query.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(query, ct);
        if (!response.IsSuccessStatusCode) throw new PullFailedException($"Safaricom pull failed (HTTP {(int)response.StatusCode}).");
        var body = await ReadJson(response, ct);
        if (body.TryGetProperty("ResponseCode", out var code) && code.ToString() != "0")
        {
            var reason = body.TryGetProperty("ResponseMessage", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            reason = string.IsNullOrWhiteSpace(reason) ? "code " + code : reason.Trim();
            throw new PullFailedException("Safaricom refused the pull: " + (reason.Length > 200 ? reason[..200] : reason));
        }
        if (!body.TryGetProperty("Response", out var pages) || pages.ValueKind != JsonValueKind.Array) return [];
        var list = new List<PullTransaction>();
        foreach (var page in pages.EnumerateArray())
            if (page.ValueKind == JsonValueKind.Array) foreach (var item in page.EnumerateArray()) Add(list, item);
            else Add(list, page);
        return list;
    }

    private static void Add(List<PullTransaction> list, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return;
        string? Text(string name) => item.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;
        var id = Text("transactionId");
        if (string.IsNullOrWhiteSpace(id)) return;
        list.Add(new(id.Trim(), Time(Text("trxDate")), Text("msisdn"), Text("billreference"), Text("amount") ?? ""));
    }

    /// <summary>Safaricom sends local (EAT) times; a time with an offset is converted to EAT.</summary>
    private static DateTime Time(string? value)
    {
        var text = (value ?? "").Trim();
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var withOffset) && HasOffset(text))
            return BusinessTime.Now(withOffset);
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ? local : DateTime.MinValue;
    }

    private static bool HasOffset(string text) => text.EndsWith('Z') || (text.Length > 6 && text[^6] is '+' or '-' && text[^3] == ':');

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { throw new PullFailedException("Safaricom sent an unreadable reply."); }
    }
}

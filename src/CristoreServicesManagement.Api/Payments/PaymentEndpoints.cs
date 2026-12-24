using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Domain;
using Microsoft.AspNetCore.Identity;

namespace CristoreServicesManagement.Api.Payments;

/// <summary>
/// M22 public payment links: /api/pay/{code}/{secret}/… . Safaricom and the banks call these without a session. The company is
/// found by its code and the secret is checked against the hash in that company's own database; any failure is a bare 404 so a
/// caller learns nothing about which companies exist. Bodies are stored as received and processed in the background.
/// </summary>
public static class PaymentEndpoints
{
    public const string Prefix = "/api/pay";
    private const int MaxBody = 16 * 1024;
    private static readonly object Accepted = new { ResultCode = 0, ResultDesc = "Accepted" };
    private static readonly object Rejected = new { ResultCode = 1, ResultDesc = "Rejected" };
    /// <summary>Safaricom and the banks read property names exactly as written (ResultCode, not resultCode).</summary>
    internal static readonly JsonSerializerOptions Exact = new() { PropertyNamingPolicy = null };

    public static void MapPaymentEndpoints(this WebApplication app)
    {
        var group = app.MapGroup(Prefix + "/{code}/{secret}").AllowAnonymous().RequireRateLimiting("payment-intake")
            .ExcludeFromDescription().AddEndpointFilter(async (context, next) =>
            {
                var http = context.HttpContext;
                var code = http.Request.RouteValues["code"] as string ?? "";
                var secret = http.Request.RouteValues["secret"] as string ?? "";
                try { await http.RequestServices.GetRequiredService<ITenantContextResolver>().ResolveByCodeAsync(code, http.RequestAborted); }
                catch (TenantRoutingException) { return Results.NotFound(); }
                if (!await http.RequestServices.GetRequiredService<IPaymentIntakeStore>().LinkMatches(secret, http.RequestAborted)) return Results.NotFound();
                return await next(context);
            });

        group.MapPost("/c2b/validate", () => Results.Json(Accepted, Exact));
        group.MapPost("/c2b/confirm", (HttpRequest request, IPaymentIntakeStore store, IPaymentInboxSignal signal, TimeProvider clock, CancellationToken ct) =>
            ReceiveC2b(request, PaymentSources.C2b, store, signal, clock, ct));
        group.MapPost("/family/notify", (HttpRequest request, IPaymentIntakeStore store, IPaymentInboxSignal signal, TimeProvider clock, CancellationToken ct) =>
            ReceiveC2b(request, PaymentSources.Family, store, signal, clock, ct));

        // Equity Bank: log in with the username/password set in Settings, then call validation and notification with the Bearer token.
        group.MapPost("/equity/auth/login/v1", EquityLogin);
        group.MapPost("/equity/validation", EquityValidation);
        group.MapPost("/equity/notification", EquityNotification);
    }

    public static readonly TimeSpan EquityTokenLifetime = TimeSpan.FromMinutes(60);
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<EquityCredential>().HashPassword(new(""), PaymentIntakeRules.NewSecret()));

    private static async Task<IResult> EquityLogin(HttpRequest request, IPaymentIntakeStore store, IPasswordHasher<EquityCredential> hasher, TimeProvider clock, CancellationToken ct)
    {
        var fields = Fields(await Body(request, ct));
        var username = fields?.GetValueOrDefault("username")?.Trim() ?? "";
        var password = fields?.GetValueOrDefault("password") ?? "";
        var account = await store.FindEquityAccount(ct);
        // The hash is always checked, even without an account, so a wrong username takes as long as a wrong password.
        var verified = hasher.VerifyHashedPassword(new(username), account?.PasswordHash ?? DummyHash.Value, password) != PasswordVerificationResult.Failed;
        if (account is null || !verified || password.Length == 0 || !string.Equals(username, account.Username, StringComparison.OrdinalIgnoreCase))
            return Results.Json(new { message = "Invalid username or password" }, Exact, statusCode: 401);
        var token = PaymentIntakeRules.NewSecret();
        var expires = clock.GetUtcNow().UtcDateTime + EquityTokenLifetime;
        await store.SaveEquityToken(PaymentIntakeRules.Hash(token), expires, ct);
        return Results.Json(new { token, refreshToken = "", expiresAt = expires, tokenType = "Bearer" }, Exact);
    }

    private static async Task<IResult> EquityValidation(HttpRequest request, IPaymentIntakeStore store, CancellationToken ct)
    {
        if (!await EquityAuthorized(request, store, ct)) return Results.Json(new { message = "Unauthorized" }, Exact, statusCode: 401);
        var fields = Fields(await Body(request, ct));
        if (fields is null) return Results.Json(new { description = "FAILED" }, Exact, statusCode: 400);
        var billNumber = fields.GetValueOrDefault("billNumber") ?? "";
        var customerName = await store.EquityCustomerName(billNumber, ct);
        return Results.Json(new { customerName, billNumber, amount = fields.GetValueOrDefault("amount") ?? "", description = "OK" }, Exact);
    }

    private static async Task<IResult> EquityNotification(HttpRequest request, IPaymentIntakeStore store, IPaymentInboxSignal signal, TimeProvider clock, CancellationToken ct)
    {
        if (!await EquityAuthorized(request, store, ct)) return Results.Json(new { message = "Unauthorized" }, Exact, statusCode: 401);
        var body = await Body(request, ct);
        IncomingPayment payment;
        try { payment = PaymentIntakeRules.FromEquity(body ?? "", BusinessTime.Now(clock.GetUtcNow())); }
        catch (ArgumentException) { return Results.Json(new { ResponseCode = "400", ResponseMessage = "FAILED" }, Exact, statusCode: 400); }
        var stored = await store.Receive(payment.Source, payment.TransactionId, payment.ShortCode, body!, ct);
        if (stored) signal.Signal();
        return Results.Json(new { ResponseCode = "200", ResponseMessage = stored ? "SUCCESS" : "DUPLICATE TRANSACTION" }, Exact);
    }

    private static async Task<bool> EquityAuthorized(HttpRequest request, IPaymentIntakeStore store, CancellationToken ct)
    {
        var header = request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return false;
        var token = header[scheme.Length..].Trim();
        return token.Length is > 0 and <= 100 && await store.EquityTokenValid(token, ct);
    }

    /// <summary>Top-level string/number fields of a JSON object (names case-insensitive), or null when the body is not a JSON object.</summary>
    private static Dictionary<string, string?>? Fields(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in doc.RootElement.EnumerateObject())
                map[p.Name] = p.Value.ValueKind switch { JsonValueKind.String => p.Value.GetString(), JsonValueKind.Number => p.Value.GetRawText(), _ => null };
            return map;
        }
        catch (JsonException) { return null; }
    }

    private static async Task<IResult> ReceiveC2b(HttpRequest request, string source, IPaymentIntakeStore store, IPaymentInboxSignal signal,
        TimeProvider clock, CancellationToken ct)
    {
        var body = await Body(request, ct);
        IncomingPayment payment;
        try { payment = PaymentIntakeRules.FromC2b(body ?? "", source, BusinessTime.Now(clock.GetUtcNow())); }
        catch (ArgumentException) { return Results.Json(Rejected, Exact, statusCode: 400); }
        if (await store.Receive(payment.Source, payment.TransactionId, payment.ShortCode, body!, ct)) signal.Signal();
        return Results.Json(Accepted, Exact);
    }

    /// <summary>The raw body, or null when it is larger than 16 KB.</summary>
    internal static async Task<string?> Body(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxBody) return null;
        using var reader = new StreamReader(request.Body);
        var buffer = new char[MaxBody + 1];
        var read = 0;
        while (read <= MaxBody)
        {
            var n = await reader.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct);
            if (n == 0) break;
            read += n;
        }
        return read > MaxBody ? null : new string(buffer, 0, read);
    }
}

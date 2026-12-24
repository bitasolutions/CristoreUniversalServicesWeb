using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Api.Payments;

/// <summary>No-op until the inbox processor is registered (M22 Task 4 replaces it).</summary>
public sealed class NoPaymentInboxSignal : IPaymentInboxSignal
{
    public void Signal() { }
}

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

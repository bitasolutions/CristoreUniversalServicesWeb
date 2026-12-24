using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M24: sends dbo.payment_receipt_queue rows through the configured SMS API. A row is claimed (UPDLOCK, READPAST) and marked failed
/// before sending, so two senders never send it and a crash mid-send never sends it again. Every outcome is one "receipt" log line.
/// </summary>
public sealed class SqlReceiptStore(ITenantConnectionFactory connections, TimeProvider clock, ISmsApiSender sender) : IReceiptStore
{
    private const string Interrupted = "Stopped while sending; the SMS may have been sent.";

    private sealed record Item(int Id, int? CustomerId, string? Account, string? Phone, string Message, string Kind, string? TransactionId);

    public async Task<int> SendPending(int max, CancellationToken ct)
    {
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        var handled = 0;
        while (handled < max && !ct.IsCancellationRequested && await SendNext(c, ct)) handled++;
        return handled;
    }

    private async Task<bool> SendNext(SqlConnection c, CancellationToken ct)
    {
        Item? item;
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            item = await c.QuerySingleOrDefaultAsync<Item>(new CommandDefinition("""
                SELECT TOP (1) id AS Id, customerid AS CustomerId, account AS Account, phone AS Phone, message AS Message, kind AS Kind, transactionid AS TransactionId
                FROM dbo.payment_receipt_queue WITH (UPDLOCK, READPAST, ROWLOCK) WHERE status = 'pending' ORDER BY id
                """, transaction: tx, cancellationToken: ct));
            if (item is null) return false;
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.payment_receipt_queue SET status = 'failed', error = @Interrupted WHERE id = @Id",
                new { Interrupted, item.Id }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
        }

        var (status, description) = await Send(c, item, ct);
        var label = item.Kind == "thanks" ? "Thank-you" : "Receipt";
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            await c.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.payment_receipt_queue SET status = @status, sentutc = @now, error = @error WHERE id = @Id",
                new { status, now = clock.GetUtcNow().UtcDateTime, error = status == "sent" ? null : Cut(description, 400), item.Id }, tx, cancellationToken: ct));
            await AutomationLogSql.Write(c, tx, new(AutomationKinds.Receipt, status == "sent" ? "done" : status, item.CustomerId, item.Account, item.Phone,
                item.TransactionId, Cut($"{label}: {description}", 400)!, null), clock, ct);
            await tx.CommitAsync(ct);
        }
        return true;
    }

    private async Task<(string Status, string Description)> Send(SqlConnection c, Item item, CancellationToken ct)
    {
        var appMode = await c.ExecuteScalarAsync<bool?>(new CommandDefinition(
            "SELECT TOP (1) UseSmsGatewayApp FROM dbo.company_details ORDER BY idcompany", cancellationToken: ct)) ?? false;
        if (appMode) return ("skipped", "Company settings select the mobile-app gateway. Receipts use the configured SMS API only.");
        if (string.IsNullOrWhiteSpace(item.Phone)) return ("skipped", "No valid mobile number.");
        var config = await sender.Configuration(ct);
        if (config.Error is not null) return ("skipped", config.Error);
        try
        {
            var result = await sender.Send(item.Phone, item.Message, config.Version, ct);
            return result.State switch
            {
                "Accepted" => ("sent", "Accepted by the SMS API; delivery is not confirmed."),
                "Unknown" => ("failed", $"Delivery unknown: {result.Description} The SMS may have been sent; it is not sent again."),
                _ => ("failed", $"Not sent ({result.State}): {result.Description}")
            };
        }
        catch (Exception e) when (e is ArgumentException or HttpRequestException)
        {
            return ("failed", e.Message);
        }
    }

    private static string? Cut(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}

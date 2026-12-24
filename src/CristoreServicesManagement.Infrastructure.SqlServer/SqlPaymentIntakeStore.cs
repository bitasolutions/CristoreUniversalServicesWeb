using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M22: payments received through the company's own links wait in dbo.payment_inbox until processed.</summary>
public sealed partial class SqlPaymentIntakeStore(ITenantConnectionFactory connections, TimeProvider clock) : IPaymentIntakeStore
{
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<bool> LinkMatches(string secret, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var hash = await c.ExecuteScalarAsync<byte[]?>(new CommandDefinition(
            "SELECT TOP (1) PaymentLinkHash FROM dbo.company_details ORDER BY idcompany", cancellationToken: ct));
        return PaymentIntakeRules.Matches(hash, secret);
    }

    public async Task<bool> Receive(string source, string transactionId, string? shortCode, string payloadJson, CancellationToken ct)
    {
        await using var c = await Open(ct);
        try { return await Insert(c, source, transactionId, shortCode, payloadJson, ct) == 1; }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return false; }
    }

    private Task<int> Insert(SqlConnection c, string source, string transactionId, string? shortCode, string payloadJson, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.payment_inbox(source, transactionid, shortcode, payload, receivedutc)
            SELECT @source, @id, @shortcode, @payload, @now
            WHERE NOT EXISTS (SELECT 1 FROM dbo.payment_inbox WITH (UPDLOCK, HOLDLOCK) WHERE source = @source AND transactionid = @id)
            """, new
        {
            source = Ansi(source, 10), id = Ansi(transactionId, 40), shortcode = Ansi(shortCode, 50),
            payload = payloadJson, now = clock.GetUtcNow().UtcDateTime
        }, cancellationToken: ct));
}

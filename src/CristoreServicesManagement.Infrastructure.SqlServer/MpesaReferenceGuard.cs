using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M14: a source M-Pesa receipt cannot fund both regular billing and an invoice. Call while holding BillingLock.</summary>
internal static class MpesaReferenceGuard
{
    public static async Task EnsureAvailable(SqlConnection c, DbTransaction tx, string? reference, CancellationToken ct)
    {
        var used = await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT CASE WHEN EXISTS (
                SELECT 1 FROM dbo.paidtoday p WHERE p.transactionno=@reference
                  AND NOT EXISTS (SELECT 1 FROM dbo.regular_payment r JOIN dbo.regular_payment_reversal v ON v.paymentid=r.id WHERE r.number=p.payment_id)
            ) OR EXISTS (
                SELECT 1 FROM dbo.customer_receipt WHERE mode='M-Pesa' AND reference=@reference AND reversedutc IS NULL
            ) THEN 1 ELSE 0 END
            """, new { reference = Ansi(reference, 100) }, tx, cancellationToken: ct));
        if (used != 0) throw new ArgumentException("This transaction number is already recorded.");
    }
}

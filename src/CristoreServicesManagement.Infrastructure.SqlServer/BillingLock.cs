using System.Data.Common;
using CristoreServicesManagement.Application;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M13: generation, regular payments and their reversals all take this one exclusive, transaction-owned lock (the database is the
/// tenant), so a payment cannot slip between a year being closed and its brought-forward being written.
/// </summary>
internal static class BillingLock
{
    public static async Task Take(SqlConnection c, DbTransaction tx, CancellationToken ct)
    {
        var result = await c.QuerySingleAsync<int>(new CommandDefinition("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = N'cristore-billing', @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 30000;
            SELECT @r;
            """, transaction: tx, cancellationToken: ct, commandTimeout: 40));
        if (result < 0) throw new ConcurrencyConflictException("Billing is busy; try again.");
    }
}

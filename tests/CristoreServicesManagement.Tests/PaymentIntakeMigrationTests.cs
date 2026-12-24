using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M22: migration 023 adds payment intake schema (inbox, link hash, Equity auth, API columns on mpesa_details).
[Collection("Internal tenant SQL")]
public sealed class PaymentIntakeMigrationTests(IsolatedTenantDatabases databases)
{
    [InternalSqlFact]
    public async Task Migration023AddsIntakeSchemaAndReplaysCleanly()
    {
        await using var db = new SqlConnection(databases.TenantA);
        foreach (var (table, column) in new[]
        {
            ("dbo.mpesa_details", "Ho"), ("dbo.mpesa_details", "FromApi"), ("dbo.mpesa_details", "ProcessingDate"), ("dbo.mpesa_details", "BillRefNumber"),
            ("dbo.tblMpesaApiAuth", "IsPaybill"), ("dbo.tblMpesaApiAuth", "TillNumber"), ("dbo.tblMpesaApiAuth", "PullEnabled"),
            ("dbo.company_details", "PaymentLinkHash"),
            ("dbo.equity_api_auth", "passwordhash"), ("dbo.equity_api_auth", "tokenhash"), ("dbo.equity_api_auth", "tokenexpiresutc"),
            ("dbo.payment_inbox", "transactionid"), ("dbo.payment_inbox", "attempts"), ("dbo.payment_inbox", "nextattemptutc")
        })
            Assert.True(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH(@table, @column)", new { table, column }) is not null, $"{table}.{column}");

        await db.ExecuteAsync("DELETE dbo.payment_inbox WHERE transactionid = 'MIG023X1'");
        const string insert = "INSERT dbo.payment_inbox(source, transactionid, payload, receivedutc) VALUES('c2b', 'MIG023X1', '{}', SYSUTCDATETIME())";
        await db.ExecuteAsync(insert);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(insert));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        Assert.Equal("pending", await db.ExecuteScalarAsync<string>("SELECT status FROM dbo.payment_inbox WHERE transactionid = 'MIG023X1'"));
        await db.ExecuteAsync("DELETE dbo.payment_inbox WHERE transactionid = 'MIG023X1'");

        await IsolatedTenantDatabases.Script(databases.TenantA, "database/universal/023_payment_intake.sql");

        // Review fix I2: the app (app_runtime) removes the Equity login with DELETE.
        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreIntakeProbe') IS NULL BEGIN CREATE USER CristoreIntakeProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreIntakeProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreIntakeProbe'");
        try { await db.ExecuteAsync("DELETE dbo.equity_api_auth WHERE 1=0"); }
        finally { await db.ExecuteAsync("REVERT"); }
    }
}

using System.Data;
using CristoreServicesManagement.Contracts;
using Dapper;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M15 read-only port of desktop StatementView/ReportCustomerStatement. No manufactured opening or balance entries.</summary>
public sealed partial class SqlBillingStore
{
    private const string StatementColumns = """
        s.idcustomer_statement AS Id,ISNULL(s.invoice_no,'') AS Number,s.[date] AS [Date],s.entrydate AS EntryDate,
        ISNULL(s.amount,0) AS Amount,ISNULL(s.paid,0) AS Paid,s.memo AS Memo,s.statementcomment AS Comment,
        CAST(ISNULL(s.IsOpeningAcc,0) AS bit) AS Opening,m.ReceiptDate,m.ReceiptMatches
        """;
    private const string StatementReceipts = """
        OUTER APPLY (SELECT CASE WHEN COUNT(*)=1 THEN MAX(md.transaction_date) END AS ReceiptDate,COUNT(*) AS ReceiptMatches
            FROM dbo.mpesa_details md WHERE md.transaction_number=s.memo AND ISNULL(s.memo,'')<>'') m
        """;
    private static string StatementAccount(string account)
    {
        var value = account?.Trim() ?? "";
        if (value.Length is < 1 or > 45) throw new ArgumentException("Choose a customer account (maximum 45 characters).");
        return value;
    }

    public async Task<IReadOnlyList<int>?> StatementYears(string account, CancellationToken ct)
    {
        account = StatementAccount(account);
        await using var c = await Open(ct);
        var args = new { account = Ansi(account, 45) };
        if (await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.customer WHERE account=@account", args, cancellationToken: ct)) == 0)
            return null;
        return (await c.QueryAsync<int>(new CommandDefinition("SELECT DISTINCT billyear FROM dbo.customer_statement WHERE cust_acc=@account AND billyear BETWEEN 1900 AND 2100 ORDER BY billyear DESC", args, cancellationToken: ct))).AsList();
    }

    public async Task<CustomerStatementPage?> Statement(string account, int year, int skip, int take, bool all, CancellationToken ct)
    {
        account = StatementAccount(account);
        if (year is < 1900 or > 2100) throw new ArgumentException("Choose a statement year between 1900 and 2100.");
        skip = all ? 0 : Math.Max(0, skip);
        take = all ? 5000 : Math.Clamp(take, 1, 100);
        await using var c = await Open(ct);
        // Totals and rows must describe the same read, particularly when printing the complete year.
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var args = new { account = Ansi(account, 45), year, skip, take };
        var customer = await c.QuerySingleOrDefaultAsync<(string Name, string? EstateName, string? HouseNo)?>(new CommandDefinition("""
            SELECT c.name,e.estate,c.gate_house_no FROM dbo.customer c LEFT JOIN dbo.estate e ON e.id=c.estateid WHERE c.account=@account
            """, args, tx, cancellationToken: ct));
        if (customer is not { } row) return null;
        var totals = await c.QuerySingleAsync<(int Total, decimal Amount, decimal Paid)>(new CommandDefinition("""
            SELECT COUNT(*),ISNULL(SUM(amount),0),ISNULL(SUM(paid),0)
            FROM dbo.customer_statement WHERE cust_acc=@account AND billyear=@year
            """, args, tx, cancellationToken: ct));
        if (all && totals.Total > 5000) throw new ArgumentException("This statement has more than 5,000 entries. Printing was stopped; no partial statement was produced.");
        var lines = (await c.QueryAsync<CustomerStatementLine>(new CommandDefinition($"""
            SELECT {StatementColumns} FROM dbo.customer_statement s {StatementReceipts}
            WHERE s.cust_acc=@account AND s.billyear=@year
            ORDER BY s.[date],s.idcustomer_statement OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, tx, cancellationToken: ct))).AsList();
        await tx.CommitAsync(ct);
        return new(account, row.Name, row.EstateName, row.HouseNo, year, lines, totals.Total, totals.Amount, totals.Paid);
    }
}
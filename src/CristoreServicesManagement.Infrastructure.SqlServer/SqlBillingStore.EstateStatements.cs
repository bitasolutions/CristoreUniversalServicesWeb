using System.Data;
using CristoreServicesManagement.Contracts;
using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M16 reads complete saved statements for the customer's current estate. Never writes, fills gaps or synthesizes balances.</summary>
public sealed partial class SqlBillingStore
{
    private const string EstateStatementSummary = """
        WITH summary AS (
            SELECT c.account AS Account,c.name AS Name,c.gate_house_no AS HouseNo,COUNT(*) AS Entries,
                ISNULL(SUM(s.amount),0) AS Amount,ISNULL(SUM(s.paid),0) AS Paid
            FROM dbo.customer c JOIN dbo.customer_statement s ON s.cust_acc=c.account
            WHERE c.estateid=@estateId AND s.billyear=@year
            GROUP BY c.account,c.name,c.gate_house_no)
        """;
    private sealed record EstateStatementCustomer(string Account, string Name, string? HouseNo, int Entries, decimal Amount, decimal Paid);

    public async Task<EstateStatementPage?> EstateStatements(int estateId, int year, int skip, int take, bool all, CancellationToken ct)
    {
        if (estateId < 1) throw new ArgumentException("Choose an estate.");
        if (year is < 1900 or > 2100) throw new ArgumentException("Choose a statement year between 1900 and 2100.");
        skip = all ? 0 : Math.Max(0, skip);
        take = all ? 500 : Math.Clamp(take, 1, 100);
        var args = new { estateId, year, skip, take };
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var estate = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT estate FROM dbo.estate WHERE id=@estateId", args, tx, cancellationToken: ct));
        if (estate is null) return null;
        var totals = await c.QuerySingleAsync<(int Customers, int Entries, decimal Amount, decimal Paid)>(new CommandDefinition(EstateStatementSummary + """
            SELECT COUNT(*),ISNULL(SUM(Entries),0),ISNULL(SUM(Amount),0),ISNULL(SUM(Paid),0) FROM summary
            """, args, tx, cancellationToken: ct));
        if (all && (totals.Customers > 500 || totals.Entries > 5000))
            throw new ArgumentException("The estate batch exceeds 500 customers or 5,000 entries. Printing was stopped; no partial batch was produced. Individual customer statements remain available.");
        var customers = (await c.QueryAsync<EstateStatementCustomer>(new CommandDefinition(EstateStatementSummary + """
            SELECT Account,Name,HouseNo,Entries,Amount,Paid FROM summary
            ORDER BY CASE WHEN ISNULL(HouseNo,'')='' THEN 1 ELSE 0 END,HouseNo,Name,Account
            OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, tx, cancellationToken: ct))).AsList();
        var lines = new Dictionary<string, List<CustomerStatementLine>>(StringComparer.Ordinal);
        if (all && totals.Entries > 0)
        {
            // One entry query for the complete estate, preserving one row per canonical entry.
            var rows = await c.QueryAsync<string, CustomerStatementLine, (string Account, CustomerStatementLine Line)>(new CommandDefinition($"""
                SELECT c.account AS Account,{StatementColumns}
                FROM dbo.customer_statement s JOIN dbo.customer c ON c.account=s.cust_acc {StatementReceipts}
                WHERE c.estateid=@estateId AND s.billyear=@year
                ORDER BY s.[date],s.idcustomer_statement
                """, args, tx, cancellationToken: ct), (account, line) => (account, line), splitOn: "Id");
            foreach (var row in rows)
            {
                if (!lines.TryGetValue(row.Account, out var entries)) lines[row.Account] = entries = [];
                entries.Add(row.Line);
            }
        }
        var items = customers.Select(customer => new CustomerStatementPage(customer.Account, customer.Name, estate, customer.HouseNo, year,
            lines.TryGetValue(customer.Account, out var entries) ? entries : [], customer.Entries, customer.Amount, customer.Paid)).ToList();
        // Canonical account identifiers retain their stored casing in output; SQL account matching follows the tenant's collation.
        if (all && (items.Count != totals.Customers || items.Sum(item => item.Items.Count) != totals.Entries || items.Any(item => item.Items.Count != item.Total)))
            throw new ArgumentException("The complete estate statements could not be assembled. No partial batch was produced.");
        await tx.CommitAsync(ct);
        return new(estateId, estate, year, items, totals.Customers, totals.Entries, totals.Amount, totals.Paid, all);
    }
}
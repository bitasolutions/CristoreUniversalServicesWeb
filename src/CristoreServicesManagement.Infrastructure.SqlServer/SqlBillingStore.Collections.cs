using System.Data;
using CristoreServicesManagement.Contracts;
using Dapper;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M20 Collections by date, the port of the desktop PaidByDate screen and ReportPaidByDate (identical in both desktop sources): dbo.paidtoday rows
/// whose entry date is in the range, with the customer name and the M-Pesa transaction date. Unlike the desktop's inner join, payments of accounts no
/// longer in dbo.customer are listed (name empty) so the total is the money actually recorded. Read only.
/// </summary>
public sealed partial class SqlBillingStore
{
    private const int CollectionsLimit = 20000;
    private sealed record CollectionTotals(int Total, decimal Amount);

    private const string CollectionsFrom = """
        FROM (
            SELECT p.idpaidtoday AS Id,p.entrydate AS EntryDate,p.[date] AS [Date],p.customer AS Account,c.name AS Name,e.estate AS EstateName,
                p.paidmonth AS PaidMonth,
                CASE WHEN LTRIM(RTRIM(ISNULL(p.paidmode,'')))='' THEN 'Not recorded' ELSE UPPER(LTRIM(RTRIM(p.paidmode))) END AS Mode,
                p.transactionno AS Reference,p.amount AS Amount,p.username AS Username,c.estateid AS EstateId
            FROM dbo.paidtoday p
            LEFT JOIN dbo.customer c ON c.account=p.customer
            LEFT JOIN dbo.estate e ON e.id=c.estateid
            WHERE p.entrydate BETWEEN @from AND @to
        ) x
        """;
    private const string CollectionsWhere = "\n" + """
        WHERE (@estateId IS NULL OR x.EstateId=@estateId)
          AND (@mode IS NULL OR UPPER(x.Mode)=UPPER(@mode))
          AND (@pattern IS NULL OR x.Name LIKE @pattern OR x.Account LIKE @pattern OR x.Reference LIKE @pattern)
        """;

    public async Task<CollectionsPage> Collections(CollectionsQuery q, CancellationToken ct)
    {
        if (q.From.Year is < 2000 or > 2100 || q.To.Year is < 2000 or > 2100) throw new ArgumentException("Choose dates between 2000 and 2100.");
        var from = q.From.Date; var to = q.To.Date;
        if (from > to) throw new ArgumentException("The From date must be on or before the To date.");
        if (q.EstateId is <= 0) throw new ArgumentException("Choose an estate or All estates.");
        var mode = string.IsNullOrWhiteSpace(q.Mode) ? null : q.Mode.Trim();
        if (mode is { Length: > 55 }) throw new ArgumentException("Mode of payment must be at most 55 characters.");
        var term = q.Search?.Trim() ?? "";
        var args = new { from, to, estateId = q.EstateId, mode = Ansi(mode, 55), pattern = Search(term),
            skip = q.All ? 0 : Math.Max(0, q.Skip), take = q.All ? CollectionsLimit : Math.Clamp(q.Take, 1, 100) };
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        string? estate = null;
        if (q.EstateId.HasValue)
        {
            estate = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT estate FROM dbo.estate WHERE id=@estateId", args, tx, cancellationToken: ct));
            if (estate is null) throw new ArgumentException("The selected estate does not exist.");
        }
        var totals = await c.QuerySingleAsync<CollectionTotals>(new CommandDefinition(
            "SELECT COUNT(*) AS Total,ISNULL(SUM(x.Amount),0) AS Amount " + CollectionsFrom + CollectionsWhere, args, tx, cancellationToken: ct, commandTimeout: 120));
        if (q.All && totals.Total > CollectionsLimit)
            throw new ArgumentException($"This report exceeds {CollectionsLimit:N0} payments. Narrow the dates or filters; no partial report was produced.");
        var byDay = (await c.QueryAsync<CollectionDay>(new CommandDefinition(
            "SELECT x.EntryDate AS [Date],COUNT(*) AS [Count],SUM(x.Amount) AS Amount " + CollectionsFrom + CollectionsWhere + " GROUP BY x.EntryDate ORDER BY x.EntryDate DESC",
            args, tx, cancellationToken: ct, commandTimeout: 120))).AsList();
        var byMode = (await c.QueryAsync<CollectionMode>(new CommandDefinition(
            "SELECT x.Mode,COUNT(*) AS [Count],SUM(x.Amount) AS Amount " + CollectionsFrom + CollectionsWhere + " GROUP BY x.Mode ORDER BY x.Mode",
            args, tx, cancellationToken: ct, commandTimeout: 120))).AsList();
        // The M-Pesa date is looked up per listed row (TOP 1) so a repeated transaction number can never repeat a payment.
        var rows = (await c.QueryAsync<CollectionRow>(new CommandDefinition(
            "SELECT x.Id,x.EntryDate,x.[Date],x.Account,x.Name,x.EstateName,x.PaidMonth,x.Mode,x.Reference,m.MpesaDate,x.Amount,x.Username " + CollectionsFrom + """

            OUTER APPLY (SELECT TOP (1) md.transaction_date AS MpesaDate FROM dbo.mpesa_details md
                         WHERE md.transaction_number=x.Reference ORDER BY md.idvouchermpesa) m
            """ + CollectionsWhere + """

            ORDER BY x.EntryDate DESC,x.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, tx, cancellationToken: ct, commandTimeout: 120))).AsList();
        await tx.CommitAsync(ct);
        if (q.All && rows.Count != totals.Total) throw new ArgumentException("The complete report could not be read. No partial report was produced.");
        return new(from, to, q.EstateId, estate, term, mode, rows, totals.Total, totals.Amount, byDay, byMode, q.All);
    }
}

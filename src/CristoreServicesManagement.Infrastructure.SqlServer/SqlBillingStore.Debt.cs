using System.Data;
using CristoreServicesManagement.Contracts;
using Dapper;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M18 Who owes reuses the accepted M13 billing balance; legacy period aggregates remain untouched.</summary>
public sealed partial class SqlBillingStore
{
    private sealed record DebtTotals(int Total, decimal Bf, decimal Paid, decimal Balance, decimal Owing, decimal Credit);
    private const string DebtWhere = """
        WHERE (@debtPeriod IS NULL OR x.PaymentPeriod=@debtPeriod)
          AND (@balance='all' OR (@balance='owing' AND x.Balance>0) OR (@balance='clear' AND x.Balance<=0))
        """;
    private const string DebtDefaultOrder = "x.EstateName,x.HouseBlank,x.HousePrefix,x.HouseNumber,x.HouseNo,x.Name,x.Account,x.RowId";

    public async Task<BillingDebtPage> WhoOwes(BillingDebtQuery q, CancellationToken ct)
    {
        if (q.Year is < 2000 or > 2100) throw new ArgumentException("Choose a year between 2000 and 2100.");
        if (q.EstateId is <= 0) throw new ArgumentException("Choose an estate or All estates.");
        if (q.Period is not (null or 1 or 3 or 6 or 12)) throw new ArgumentException("Choose a payment period: 1, 3, 6 or 12 months.");
        var balance = string.IsNullOrWhiteSpace(q.Balance) ? "owing" : q.Balance.Trim().ToLowerInvariant();
        if (balance is not ("owing" or "clear" or "all")) throw new ArgumentException("Choose a balance filter: owing, clear or all.");
        var term = q.Search?.Trim() ?? "";
        var pattern = Search(term);
        var direction = q.Descending ? "DESC" : "ASC";
        var sort = q.Sort ?? "";
        var column = sort switch {
            "" => null, "estateName" => "x.EstateName", "name" => "x.Name", "account" => "x.Account", "contact" => "x.Contact",
            "paymentPeriod" => "x.PaymentPeriod", "startingMonth" => "x.StartingMonth", "charges" => "x.Charges", "bf" => "x.Bf",
            "paid" => "x.Paid", "balance" => "x.Balance", "houseNo" => "x.HouseNo",
            _ => throw new ArgumentException("Unknown report sort field.")
        };
        var order = column is null ? DebtDefaultOrder : sort == "houseNo"
            ? $"x.HouseBlank,x.HousePrefix {direction},x.HouseNumber {direction},x.HouseNo {direction},x.Name,x.Account,x.RowId"
            : $"{column} {direction}" + (sort == "account" ? ",x.RowId" : ",x.Account,x.RowId");
        if (q.GroupByEstate && column is not null && sort != "estateName") order = "x.EstateName," + order;
        var today = Today;
        var upTo = q.Year < today.Year ? 12 : q.Year == today.Year ? today.Month : 0;
        var args = new { year = q.Year, currentYear = today.Year, estateId = q.EstateId, period = (int?)null, debtPeriod = q.Period,
            pattern, upTo, balance, skip = q.All ? 0 : Math.Max(0, q.Skip), take = q.All ? 5000 : Math.Clamp(q.Take, 1, 100) };
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        string? estate = null;
        if (q.EstateId.HasValue)
        {
            estate = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT estate FROM dbo.estate WHERE id=@estateId", args, tx, cancellationToken: ct));
            if (estate is null) throw new ArgumentException("The selected estate does not exist.");
        }
        var totals = await c.QuerySingleAsync<DebtTotals>(new CommandDefinition(MonthlyCte + "\n" + """
            SELECT COUNT(*) AS Total,ISNULL(SUM(x.Bf),0) AS Bf,ISNULL(SUM(x.Paid),0) AS Paid,ISNULL(SUM(x.Balance),0) AS Balance,
                ISNULL(SUM(CASE WHEN x.Balance>0 THEN x.Balance ELSE 0 END),0) AS Owing,
                ISNULL(SUM(CASE WHEN x.Balance<0 THEN -x.Balance ELSE 0 END),0) AS Credit FROM x
            """ + "\n" + DebtWhere, args, tx, cancellationToken: ct, commandTimeout: 120));
        if (q.All && totals.Total > 5000)
            throw new ArgumentException("This report exceeds 5,000 balance rows. Narrow the estate/search/period filters; no partial report was produced.");
        var rows = (await c.QueryAsync<BillingDebtRow>(new CommandDefinition(MonthlyCte + "\n" + """
            SELECT x.RowId,x.Account,x.Name,x.Contact,x.HouseNo,x.EstateName,x.PaymentPeriod,x.StartingMonth,x.Charges,x.Bf,x.Paid,x.Balance
            FROM x
            """ + "\n" + DebtWhere + $" ORDER BY {order} OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, tx, cancellationToken: ct, commandTimeout: 120))).AsList();
        if (q.All && rows.Count != totals.Total) throw new ArgumentException("The complete report could not be read. No partial report was produced.");
        await tx.CommitAsync(ct);
        return new(q.Year, upTo, today, q.EstateId, estate, term, balance, q.Period, rows, totals.Total, totals.Bf, totals.Paid,
            totals.Balance, totals.Owing, totals.Credit, q.All);
    }
}
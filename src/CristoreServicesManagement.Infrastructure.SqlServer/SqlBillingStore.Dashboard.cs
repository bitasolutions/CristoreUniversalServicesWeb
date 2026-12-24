using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M23 admin dashboard. Billed and outstanding reuse MonthlyCte (the Who owes balance and its upTo rule); collected is paidtoday by
/// entry date (Collections by date), so the figures agree with those reports. Read-only.
/// </summary>
public sealed partial class SqlBillingStore : IDashboardStore
{
    private sealed record StartCharges(int StartingMonth, decimal Charges);
    private sealed record EstateBalance(int? EstateId, decimal Billed, decimal Outstanding, int Owing);
    private sealed record EstateCollected(int? EstateId, int Month, decimal Amount);
    private sealed record CustomerCounts(int? EstateId, int Active, int Inactive, int New);
    private sealed record Mpesa(decimal Amount, int Count, int Unmatched);
    private sealed record EstateName(int Id, string Name, decimal? Charges);

    public async Task<DashboardView> Dashboard(int? year, int? month, int? estateId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = Today;
        var y = year ?? today.Year;
        var m = month ?? today.Month;
        if (y is < 2000 or > 2100) throw new ArgumentException("Choose a year between 2000 and 2100.");
        if (m is < 1 or > 12) throw new ArgumentException("Choose a month from 1 to 12.");
        if (estateId is <= 0) throw new ArgumentException("The selected estate does not exist.");
        // Months that have started: all of a past year, up to this month in the current year, none in a future year.
        var started = y < today.Year ? 12 : y == today.Year ? today.Month : 0;
        // Outstanding is what Who owes shows for the year: all 12 months of a past year, up to today this year (whatever month
        // is selected, as payments are counted for the whole year), nothing yet for a future year.
        var upTo = started;
        // Billed in the selected month: rows whose starting month has come by then; none once the month is in the future.
        var billedUpTo = m <= started ? m : 0;
        var from = new DateTime(y, 1, 1);
        var args = new { year = y, currentYear = today.Year, estateId, period = (int?)null, pattern = (string?)null, upTo, billedUpTo, month = m, from, to = from.AddYears(1), today };

        await using var c = await Open(ct);
        var estates = (await c.QueryAsync<EstateName>(new CommandDefinition(
            "SELECT id AS Id, estate AS Name, charges AS Charges FROM dbo.estate ORDER BY estate", cancellationToken: ct))).ToList();
        var selected = estateId is null ? null : estates.FirstOrDefault(e => e.Id == estateId)
            ?? throw new ArgumentException("The selected estate does not exist.");

        var starts = (await c.QueryAsync<StartCharges>(new CommandDefinition(MonthlyCte + "\n" +
            "SELECT x.StartingMonth, SUM(x.Charges) AS Charges FROM x GROUP BY x.StartingMonth", args, cancellationToken: ct, commandTimeout: 120))).ToList();
        var balances = (await c.QueryAsync<EstateBalance>(new CommandDefinition(MonthlyCte + "\n" + """
            SELECT bb.estateid AS EstateId,
                   SUM(CASE WHEN x.StartingMonth <= @billedUpTo THEN x.Charges ELSE 0 END) AS Billed,
                   SUM(CASE WHEN x.Balance > 0 THEN x.Balance ELSE 0 END) AS Outstanding,
                   SUM(CASE WHEN x.Balance > 0 THEN 1 ELSE 0 END) AS Owing
            FROM x JOIN dbo.balance bb ON bb.idbalance = x.RowId
            GROUP BY bb.estateid
            """, args, cancellationToken: ct, commandTimeout: 120))).ToList();
        var collected = (await c.QueryAsync<EstateCollected>(new CommandDefinition("""
            SELECT c.estateid AS EstateId, MONTH(p.entrydate) AS Month, SUM(p.amount) AS Amount
            FROM dbo.paidtoday p LEFT JOIN dbo.customer c ON c.account = p.customer
            WHERE p.entrydate >= @from AND p.entrydate < @to AND (@estateId IS NULL OR c.estateid = @estateId)
            GROUP BY c.estateid, MONTH(p.entrydate)
            """, args, cancellationToken: ct))).Where(x => x.Month <= started).ToList();
        var counts = (await c.QueryAsync<CustomerCounts>(new CommandDefinition("""
            SELECT estateid AS EstateId,
                   SUM(CASE WHEN status = 'Active' THEN 1 ELSE 0 END) AS Active,
                   SUM(CASE WHEN status = 'Active' THEN 0 ELSE 1 END) AS Inactive,
                   SUM(CASE WHEN YEAR(account_date) = @year AND MONTH(account_date) = @month THEN 1 ELSE 0 END) AS New
            FROM dbo.customer WHERE @estateId IS NULL OR estateid = @estateId
            GROUP BY estateid
            """, args, cancellationToken: ct))).ToList();
        var mpesa = await c.QuerySingleAsync<Mpesa>(new CommandDefinition("""
            SELECT ISNULL(SUM(amount), 0) AS Amount, COUNT(*) AS Count, ISNULL(SUM(CASE WHEN ISNULL(status, 0) = 1 THEN 0 ELSE 1 END), 0) AS Unmatched
            FROM dbo.mpesa_details WHERE entry_date = @today
            """, args, cancellationToken: ct));
        var zeroCharges = await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(DISTINCT c.account) FROM dbo.customer c JOIN dbo.balance b ON b.account = c.account
            WHERE c.status = 'Active' AND b.[year] = @year AND ISNULL(b.charges, 0) = 0 AND (@estateId IS NULL OR c.estateid = @estateId)
            """, args, cancellationToken: ct));
        var mustChange = await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM app.Users WHERE MustChangePassword = 1 AND IsProtectedAdministrator = 0", cancellationToken: ct));
        var smsKeyMissing = await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.tblsmssettings', N'U') IS NULL SELECT 0;
            ELSE SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.tblsmssettings WHERE LTRIM(RTRIM(ISNULL(apikey, ''))) <> '') THEN 0 ELSE 1 END;
            """, cancellationToken: ct));

        var months = Enumerable.Range(1, 12).Select(n => new DashboardMonth(n,
            n <= started ? starts.Where(s => s.StartingMonth <= n).Sum(s => s.Charges) : 0,
            collected.Where(x => x.Month == n).Sum(x => x.Amount))).ToList();

        DashboardEstateRow Row(int? id, string name) => new(id, name,
            counts.Where(x => x.EstateId == id).Sum(x => x.Active),
            balances.Where(x => x.EstateId == id).Sum(x => x.Billed),
            collected.Where(x => x.EstateId == id && x.Month == m).Sum(x => x.Amount),
            balances.Where(x => x.EstateId == id).Sum(x => x.Outstanding));
        var rows = (selected is null ? estates : [selected]).Select(e => Row(e.Id, e.Name)).ToList();
        // Customers or payments without an estate still count in the totals; they get their own row so the table adds up.
        if (selected is null)
        {
            var known = estates.Select(e => (int?)e.Id).ToHashSet();
            var orphan = new DashboardEstateRow(null, "(No estate)",
                counts.Where(x => !known.Contains(x.EstateId)).Sum(x => x.Active),
                balances.Where(x => !known.Contains(x.EstateId)).Sum(x => x.Billed),
                collected.Where(x => !known.Contains(x.EstateId) && x.Month == m).Sum(x => x.Amount),
                balances.Where(x => !known.Contains(x.EstateId)).Sum(x => x.Outstanding));
            if (orphan is not { Customers: 0, Billed: 0, Collected: 0, Outstanding: 0 }) rows.Add(orphan);
        }
        var total = new DashboardEstateRow(null, "Total", rows.Sum(r => r.Customers), rows.Sum(r => r.Billed), rows.Sum(r => r.Collected), rows.Sum(r => r.Outstanding));

        var tiles = new DashboardTiles(counts.Sum(x => x.Active), counts.Sum(x => x.New), counts.Sum(x => x.Inactive), total.Billed, total.Collected,
            total.Outstanding, balances.Sum(x => x.Owing), mpesa.Amount, mpesa.Count, mpesa.Unmatched);

        var bare = estates.Where(e => (e.Charges ?? 0) == 0).Select(e => e.Name).ToList();
        var attention = new List<DashboardAttention>
        {
            new("mpesa-unmatched", mpesa.Unmatched, "Unmatched M-Pesa payments today"),
            new("zero-charges", zeroCharges, $"Active customers with charges 0 in {y}"),
            new("estate-no-charges", bare.Count, "Estates with no default charges" +
                (bare.Count == 0 ? "" : $" ({string.Join(", ", bare.Take(3))}{(bare.Count > 3 ? ", …" : "")})")),
            new("must-change-password", mustChange, "Users who must change their password"),
            new("sms-key", smsKeyMissing, "SMS API key is not set")
        }.Where(a => a.Count > 0).ToList();

        return new(y, m, BusinessTime.Now(now), selected?.Id, selected?.Name, tiles, months, attention, rows, total);
    }
}

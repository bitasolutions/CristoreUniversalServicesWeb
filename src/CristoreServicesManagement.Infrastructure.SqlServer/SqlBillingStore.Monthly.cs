using CristoreServicesManagement.Contracts;
using Dapper;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// The desktop GeneralList view: one balance row per customer/year with twelve month columns. Historical views retain stored members; current views show active customers
/// sorted by estate, house number and name. A payment is a
/// lump sum in the month it is for, so a month counts as skipped only when nothing is in it and the customer still owes at that month
/// (running balance = bf + months billed so far x charges - everything paid so far); paying ahead covers the following months.
/// </summary>
public sealed partial class SqlBillingStore
{
    private const string MonthlyCte = """
        WITH x AS (
            SELECT b.idbalance AS RowId, b.account AS Account, c.name AS Name, c.contact1 AS Contact, c.gate_house_no AS HouseNo, e.estate AS EstateName,
                   ISNULL(b.charges,0) AS Charges, ISNULL(b.bf,0) AS Bf, s.StartingMonth, ISNULL(c.paymentperiod,1) AS PaymentPeriod,
                   ISNULL(b.january,0) AS M1, ISNULL(b.february,0) AS M2, ISNULL(b.march,0) AS M3, ISNULL(b.april,0) AS M4,
                   ISNULL(b.may,0) AS M5, ISNULL(b.june,0) AS M6, ISNULL(b.july,0) AS M7, ISNULL(b.august,0) AS M8,
                   ISNULL(b.september,0) AS M9, ISNULL(b.october,0) AS M10, ISNULL(b.november,0) AS M11, ISNULL(b.december,0) AS M12,
                   ISNULL(g.Gaps,0) AS Gaps, ISNULL(g.Paid,0) AS Paid,
                   (CASE WHEN @upTo >= s.StartingMonth THEN @upTo - s.StartingMonth + 1 ELSE 0 END) * ISNULL(b.charges,0) + ISNULL(b.bf,0) - ISNULL(g.Paid,0) AS Balance,
                   hb.HouseBlank, hb.HousePrefix, hn.HouseNumber
            FROM dbo.balance b
            JOIN dbo.customer c ON c.account=b.account
            LEFT JOIN dbo.estate e ON e.id=b.estateid
            CROSS APPLY (SELECT CASE WHEN b.StartingMonth BETWEEN 1 AND 12 THEN b.StartingMonth ELSE 1 END AS StartingMonth) s
            CROSS APPLY (SELECT LTRIM(RTRIM(ISNULL(c.gate_house_no,''))) AS H) h
            CROSS APPLY (SELECT CASE WHEN h.H='' THEN 1 ELSE 0 END AS HouseBlank, LEFT(h.H, PATINDEX('%[^A-Za-z]%', h.H + '0') - 1) AS HousePrefix,
                                CASE WHEN PATINDEX('%[0-9]%', h.H)=0 THEN '' ELSE SUBSTRING(h.H, PATINDEX('%[0-9]%', h.H), 50) END AS FromDigit) hb
            CROSS APPLY (SELECT CASE WHEN hb.FromDigit='' THEN 2147483647
                                     ELSE CAST(LEFT(LEFT(hb.FromDigit, PATINDEX('%[^0-9]%', hb.FromDigit + 'x') - 1), 9) AS int) END AS HouseNumber) hn
            -- Starting month, bf and charges ride in the VALUES rows: SQL Server refuses outer columns mixed into an aggregate.
            CROSS APPLY (SELECT SUM(CASE WHEN q.n >= q.st AND q.n <= @upTo AND q.v <= 0 AND q.run > 0 THEN 1 ELSE 0 END) AS Gaps, SUM(q.v) AS Paid
                         FROM (SELECT m.n, m.st, ISNULL(m.v,0) AS v,
                                      ISNULL(m.bf,0) + (m.n - m.st + 1) * ISNULL(m.ch,0) - SUM(ISNULL(m.v,0)) OVER (ORDER BY m.n ROWS UNBOUNDED PRECEDING) AS run
                               FROM (VALUES(1,b.january,s.StartingMonth,b.bf,b.charges),(2,b.february,s.StartingMonth,b.bf,b.charges),(3,b.march,s.StartingMonth,b.bf,b.charges),(4,b.april,s.StartingMonth,b.bf,b.charges),
                                           (5,b.may,s.StartingMonth,b.bf,b.charges),(6,b.june,s.StartingMonth,b.bf,b.charges),(7,b.july,s.StartingMonth,b.bf,b.charges),(8,b.august,s.StartingMonth,b.bf,b.charges),
                                           (9,b.september,s.StartingMonth,b.bf,b.charges),(10,b.october,s.StartingMonth,b.bf,b.charges),(11,b.november,s.StartingMonth,b.bf,b.charges),(12,b.december,s.StartingMonth,b.bf,b.charges)) m(n,v,st,bf,ch)) q) g
            WHERE b.[year]=@year AND (@year<@currentYear OR c.status='Active') AND (@estateId IS NULL OR b.estateid=@estateId) AND (@period IS NULL OR c.paymentperiod=@period)
              AND (@pattern IS NULL OR c.name LIKE @pattern OR b.account LIKE @pattern OR c.contact1 LIKE @pattern OR c.gate_house_no LIKE @pattern))
        """;

    private sealed record MonthlyRow(int RowId, string Account, string Name, string? Contact, string? HouseNo, string? EstateName, decimal Charges, decimal Bf,
        int StartingMonth, int PaymentPeriod, decimal M1, decimal M2, decimal M3, decimal M4, decimal M5, decimal M6, decimal M7, decimal M8, decimal M9,
        decimal M10, decimal M11, decimal M12);

    private sealed record MonthlyTotals(int Total, int? WithGaps, decimal? M1, decimal? M2, decimal? M3, decimal? M4, decimal? M5, decimal? M6,
        decimal? M7, decimal? M8, decimal? M9, decimal? M10, decimal? M11, decimal? M12);

    public async Task<BillingMonthlyPage> Monthly(BillingMonthlyQuery q, CancellationToken ct)
    {
        if (q.Year is < 2000 or > 2100) throw new ArgumentException("Choose a year between 2000 and 2100.");
        var balance = string.IsNullOrWhiteSpace(q.Balance) ? null
            : q.Balance.Trim().ToLowerInvariant() is "owing" or "clear" ? q.Balance.Trim().ToLowerInvariant()
            : throw new ArgumentException("Choose a balance filter: owing or clear.");
        if (q.Period is not (null or 1 or 3 or 6 or 12)) throw new ArgumentException("Choose a payment period: 1, 3, 6 or 12 months.");
        var skip = q.All ? 0 : Math.Max(0, q.Skip);
        var take = q.All ? 1_000_000 : Math.Clamp(q.Take, 1, 100);
        var today = Today;
        // Months due so far: a closed year all twelve, the current year up to this month, a future year none.
        var upTo = q.Year < today.Year ? 12 : q.Year == today.Year ? today.Month : 0;
        var args = new { year = q.Year, currentYear = today.Year, estateId = q.EstateId, pattern = Search(q.Search), gapsOnly = q.GapsOnly, balance, period = q.Period, upTo, skip, take };
        const string where = """
             WHERE (@gapsOnly=0 OR x.Gaps>0)
               AND (@balance IS NULL OR (@balance='owing' AND x.Balance>0) OR (@balance='clear' AND x.Balance<=0))
            """;
        await using var c = await Open(ct);
        var t = await c.QuerySingleAsync<MonthlyTotals>(new CommandDefinition(MonthlyCte + """
             SELECT COUNT(*) AS Total, SUM(CASE WHEN x.Gaps>0 THEN 1 ELSE 0 END) AS WithGaps,
                   SUM(x.M1) AS M1, SUM(x.M2) AS M2, SUM(x.M3) AS M3, SUM(x.M4) AS M4, SUM(x.M5) AS M5, SUM(x.M6) AS M6,
                   SUM(x.M7) AS M7, SUM(x.M8) AS M8, SUM(x.M9) AS M9, SUM(x.M10) AS M10, SUM(x.M11) AS M11, SUM(x.M12) AS M12
             FROM x
            """ + where, args, cancellationToken: ct, commandTimeout: 120));
        var rows = await c.QueryAsync<MonthlyRow>(new CommandDefinition(MonthlyCte + """
             SELECT x.RowId, x.Account, x.Name, x.Contact, x.HouseNo, x.EstateName, x.Charges, x.Bf, x.StartingMonth, x.PaymentPeriod,
                    x.M1, x.M2, x.M3, x.M4, x.M5, x.M6, x.M7, x.M8, x.M9, x.M10, x.M11, x.M12
             FROM x
            """ + where + """
             ORDER BY x.EstateName, x.HouseBlank, x.HousePrefix, x.HouseNumber, x.HouseNo, x.Name, x.Account, x.RowId
             OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, cancellationToken: ct, commandTimeout: 120));
        var items = rows.Select(r =>
        {
            decimal[] months = [r.M1, r.M2, r.M3, r.M4, r.M5, r.M6, r.M7, r.M8, r.M9, r.M10, r.M11, r.M12];
            var states = States(months, r.Charges, r.Bf, r.StartingMonth, upTo);
            var paid = months.Sum();
            var due = Math.Max(0, upTo - r.StartingMonth + 1);
            return new BillingMonthlyRow(r.RowId, r.Account, r.Name, r.Contact, r.HouseNo, r.EstateName, r.Charges, r.Bf, r.StartingMonth, months,
                paid, due * r.Charges + r.Bf - paid, states.Count(s => s == "skipped"), states.Count(s => s == "short"), states, r.PaymentPeriod);
        }).ToList();
        decimal[] totals = [t.M1 ?? 0, t.M2 ?? 0, t.M3 ?? 0, t.M4 ?? 0, t.M5 ?? 0, t.M6 ?? 0, t.M7 ?? 0, t.M8 ?? 0, t.M9 ?? 0, t.M10 ?? 0, t.M11 ?? 0, t.M12 ?? 0];
        return new(q.Year, upTo, items, t.Total, totals, t.WithGaps ?? 0);
    }

    /// <summary>The state of each month (see BillingMonthlyRow). "skipped" must agree with the Gaps rule of MonthlyCte.</summary>
    internal static string[] States(decimal[] months, decimal charges, decimal bf, int startingMonth, int upTo)
    {
        var states = new string[12];
        var paid = 0m;
        for (var n = 1; n <= 12; n++)
        {
            var v = months[n - 1];
            paid += v;
            if (n < startingMonth) { states[n - 1] = v > 0 ? "paid" : "none"; continue; }
            var owing = bf + (n - startingMonth + 1) * charges - paid > 0;
            states[n - 1] = v > 0 ? (n <= upTo && owing && v < charges ? "short" : "paid")
                : n > upTo ? (owing ? "future" : "covered")
                : owing ? "skipped" : "covered";
        }
        return states;
    }
}

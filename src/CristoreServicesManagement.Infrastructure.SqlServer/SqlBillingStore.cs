using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M13 yearly billing of regular customers (port of desktop GeneralList "All Estate Create" → InvoicingService.MonthlyBilling, approach A
/// chosen by the owner 19 December 2026). Writes the same dbo.balance rows and "Invoice/Bill" statement lines as the desktop, but checks
/// every customer row and every bill label before adding it (the desktop only checked "any row for the year", which tripled 2025 bills),
/// Carries credits for previous-year members; new current-year customers keep the normal registration path. Previous years are read-only.
/// </summary>
public sealed partial class SqlBillingStore(ITenantConnectionFactory connections, TimeProvider clock) : IBillingStore
{
    private const string Received = "CONVERT(decimal(15,2), b.january+b.february+b.march+b.april+b.may+b.june+b.july+b.august+b.september+b.october+b.november+b.december)";

    private DateTime Today => BusinessTime.Today(clock.GetUtcNow());
    private DateTime NowUtc => clock.GetUtcNow().UtcDateTime;
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    private sealed record Candidate(string Account, string Name, string? EstateName, string HouseNo, int? EstateId, decimal Charges, int StartingMonth,
        bool RowExists, bool PreviousYearFound, decimal? PreviousCharges, decimal? PreviousBf, decimal? PreviousReceived, decimal NewBf, int BillLines, string[] Flags);

    private sealed record NewRow(string Account, string Name, string? EstateName, string? HouseNo, int? EstateId, decimal Charges, DateTime AccountDate,
        int? PrevId, int? PrevStart, decimal? PrevCharges, decimal? PrevBf, decimal? PrevReceived);

    private sealed record ExistingRow(string Account, string Name, string? EstateName, string? HouseNo, int? EstateId, decimal Charges, int StartingMonth, decimal Bf);

    public async Task<BillingPreview> Preview(int year, int? estateId, string? flag, int skip, int take, CancellationToken ct)
    {
        if (year is < 2000 or > 2100) throw new ArgumentException("Choose a year between 2000 and 2100.");
        if (flag is not null && !BillingRules.AllFlags.Contains(flag)) throw new ArgumentException("Unknown flag.");
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        await using var c = await Open(ct);
        var all = (await Candidates(c, null, year, ct)).Where(x => estateId is null || x.EstateId == estateId).ToList();
        var flagCounts = BillingRules.AllFlags.ToDictionary(f => f, f => all.Count(x => x.Flags.Contains(f)));
        var filtered = all.Where(x => flag is null || x.Flags.Contains(flag)).ToList();
        var page = filtered.Skip(skip).Take(take).Select(x => new BillingPreviewLine(x.Account, x.Name, x.EstateName, x.HouseNo, x.Charges, x.StartingMonth,
            x.PreviousBf, x.PreviousReceived, x.NewBf, x.BillLines, x.Flags)).ToList();
        return new(year, page, filtered.Count, filtered.Count, filtered.Sum(x => x.BillLines), filtered.Sum(x => x.NewBf), flagCounts);
    }

    public async Task<BillingRunView> Generate(BillingRunInput input, Actor actor, CancellationToken ct)
    {
        var year = input?.Year ?? 0;
        var today = Today;
        BillingRules.RequireWritableYear(year, today);
        if (year > today.Year + 1) throw new ArgumentException($"Generate {today.Year} or {today.Year + 1} only.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await BillingLock.Take(c, tx, ct);
        // Recomputed under the lock: the preview the user saw is never trusted.
        var candidates = await Candidates(c, tx, year, ct);
        if (candidates.Count == 0) throw new ArgumentException($"Nothing to generate for {year}.");
        var username = await Username(c, tx, actor, ct);
        var nowUtc = NowUtc;
        var runId = await c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.billing_run([year],username,recordedutc,customers,rowscreated,billlines,totalbf) OUTPUT inserted.id
            VALUES(@year,@username,@nowUtc,@customers,@rows,@lines,@totalBf)
            """, new
        {
            year, username = Ansi(username, 45), nowUtc, customers = candidates.Count, rows = candidates.Count(x => !x.RowExists),
            lines = candidates.Sum(x => x.BillLines), totalBf = candidates.Sum(x => x.NewBf)
        }, tx, cancellationToken: ct));
        foreach (var x in candidates)
            await c.ExecuteAsync(new CommandDefinition("""
                DECLARE @id int = (SELECT TOP (1) idbalance FROM dbo.balance WITH (UPDLOCK, HOLDLOCK) WHERE account=@account AND [year]=@year ORDER BY idbalance);
                DECLARE @created bit = 0, @lines int, @start int = @startingMonth, @charges decimal(10,2) = @billCharges;
                IF @id IS NULL
                BEGIN
                    INSERT dbo.balance(account,code,january,february,march,april,may,june,july,august,september,october,november,december,
                                       [year],estateid,charges,cbalance,bf,openingbalance,StartingMonth)
                    VALUES(@account,'',0,0,0,0,0,0,0,0,0,0,0,0,@year,@estateId,@charges,@bf,@bf,@bf,@start);
                    SET @id = SCOPE_IDENTITY(); SET @created = 1;
                END
                ELSE SELECT @start = StartingMonth, @charges = charges FROM dbo.balance WHERE idbalance=@id;
                IF @start NOT BETWEEN 1 AND 12 SET @start = 1;
                INSERT dbo.customer_statement(invoice_no,cust_acc,[date],amount,paid,memo,entrydate,statementcomment,billyear,IsOpeningAcc)
                SELECT l.label, @account, @today, @charges, 0, l.label, @today, 'Invoice/Bill', @year, 0
                FROM (SELECT CHOOSE(m,'Jan','Feb','Mar','Apr','May','Jun','Jul','Aug','Sep','Oct','Nov','Dec') + '/' + CAST(@year AS varchar(4)) AS label
                      FROM (VALUES(1),(2),(3),(4),(5),(6),(7),(8),(9),(10),(11),(12)) v(m) WHERE m >= @start) l
                WHERE NOT EXISTS (SELECT 1 FROM dbo.customer_statement s WITH (UPDLOCK, HOLDLOCK)
                                  WHERE s.cust_acc=@account AND s.billyear=@year AND s.statementcomment='Invoice/Bill' AND s.invoice_no=l.label);
                SET @lines = @@ROWCOUNT;
                INSERT dbo.billing_run_line(runid,account,balanceid,rowcreated,billlines,startingmonth,previousyearfound,previouscharges,previousbf,previousreceived,newbf,flags)
                VALUES(@runId,@account,@id,@created,@lines,@start,@prevFound,@prevCharges,@prevBf,@prevReceived,@bf,@flags);
                """, new
            {
                runId, year, today, account = Ansi(x.Account, 45), estateId = x.EstateId, billCharges = x.Charges, bf = x.NewBf, startingMonth = x.StartingMonth,
                prevFound = x.PreviousYearFound, prevCharges = x.PreviousCharges, prevBf = x.PreviousBf, prevReceived = x.PreviousReceived,
                flags = Ansi(string.Join(", ", x.Flags), 80)
            }, tx, cancellationToken: ct));
        await Audit(c, tx, clock, actor, "BillingGenerated", "BillingRun", runId,
            new { year, customers = candidates.Count, rows = candidates.Count(x => !x.RowExists), lines = candidates.Sum(x => x.BillLines) }, ct);
        var run = (await RunView(c, tx, runId, ct))!;
        await tx.CommitAsync(ct);
        return run;
    }

    public async Task<BillingRunList> Runs(int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        await using var c = await Open(ct);
        var total = await c.QuerySingleAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.billing_run", cancellationToken: ct));
        var rows = await c.QueryAsync<BillingRunView>(new CommandDefinition(RunSelect + " ORDER BY id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY",
            new { skip, take }, cancellationToken: ct));
        return new(rows.ToList(), total);
    }

    public async Task<BillingRunPage?> Run(int id, string? search, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        await using var c = await Open(ct);
        if (await RunView(c, null, id, ct) is not { } run) return null;
        var args = new { id, pattern = Search(search), skip, take };
        const string from = """
            FROM dbo.billing_run_line l LEFT JOIN dbo.customer c ON c.account=l.account
            WHERE l.runid=@id AND (@pattern IS NULL OR l.account LIKE @pattern OR c.name LIKE @pattern)
            """;
        var total = await c.QuerySingleAsync<int>(new CommandDefinition("SELECT COUNT(*) " + from, args, cancellationToken: ct));
        var rows = await c.QueryAsync<BillingRunLineView>(new CommandDefinition($"""
            SELECT l.account AS Account, ISNULL(c.name,'') AS Name, l.balanceid AS BalanceId, l.rowcreated AS RowCreated, l.billlines AS BillLines,
              l.startingmonth AS StartingMonth, l.previouscharges AS PreviousCharges, l.previousbf AS PreviousBf, l.previousreceived AS PreviousReceived,
              l.newbf AS NewBf, l.flags AS Flags
            {from} ORDER BY l.id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, args, cancellationToken: ct));
        return new(run, rows.ToList(), total);
    }

    private const string RunSelect = """
        SELECT id AS Id, [year] AS Year, username AS Username, recordedutc AS RecordedUtc, customers AS Customers, rowscreated AS RowsCreated,
          billlines AS BillLines, totalbf AS TotalBf FROM dbo.billing_run
        """;

    private static Task<BillingRunView?> RunView(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<BillingRunView>(new CommandDefinition(RunSelect + " WHERE id=@id", new { id }, tx, cancellationToken: ct));

    /// <summary>
    /// What the year still needs: active regular customers without a row (new bf from the previous year's row), and any row of the year
    /// whose bill labels from its starting month to December are incomplete. Ordered by estate, house and account.
    /// </summary>
    private static async Task<List<Candidate>> Candidates(SqlConnection c, DbTransaction? tx, int year, CancellationToken ct)
    {
        var labels = (await c.QueryAsync<(string Account, string Label)>(new CommandDefinition("""
            SELECT DISTINCT cust_acc, invoice_no FROM dbo.customer_statement WHERE billyear=@year AND statementcomment='Invoice/Bill'
            """, new { year }, tx, cancellationToken: ct, commandTimeout: 120))).ToHashSet();
        int Missing(string account, int start) => Enumerable.Range(start, 13 - start).Count(m => !labels.Contains((account, BillingRules.BillLabel(year, m))));

        var created = await c.QueryAsync<NewRow>(new CommandDefinition($"""
            SELECT c.account AS Account, c.name AS Name, e.estate AS EstateName, c.gate_house_no AS HouseNo, c.estateid AS EstateId, c.charges AS Charges,
              c.account_date AS AccountDate, p.idbalance AS PrevId, p.StartingMonth AS PrevStart, p.charges AS PrevCharges, p.bf AS PrevBf, p.Received AS PrevReceived
            FROM dbo.customer c
            LEFT JOIN dbo.estate e ON e.id=c.estateid
            OUTER APPLY (SELECT TOP (1) b.idbalance, b.StartingMonth, b.charges, b.bf, {Received} AS Received
                         FROM dbo.balance b WHERE b.account=c.account AND b.[year]=@prev ORDER BY b.idbalance) p
            WHERE c.status='Active' AND c.category='Cash' AND ISNULL(c.paymentperiod,1)=1 AND c.account_date <= DATEFROMPARTS(@year,12,31)
              AND p.idbalance IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM dbo.balance b WHERE b.account=c.account AND b.[year]=@year)
            """, new { year, prev = year - 1 }, tx, cancellationToken: ct, commandTimeout: 120));
        var existing = await c.QueryAsync<ExistingRow>(new CommandDefinition("""
            SELECT b.account AS Account, ISNULL(c.name,'') AS Name, e.estate AS EstateName, c.gate_house_no AS HouseNo, b.estateid AS EstateId,
              b.charges AS Charges, b.StartingMonth AS StartingMonth, b.bf AS Bf
            FROM (SELECT MIN(idbalance) AS id FROM dbo.balance WHERE [year]=@year GROUP BY account) f
            JOIN dbo.balance b ON b.idbalance=f.id
            LEFT JOIN dbo.customer c ON c.account=b.account
            LEFT JOIN dbo.estate e ON e.id=b.estateid
            """, new { year }, tx, cancellationToken: ct, commandTimeout: 120));

        var result = new List<Candidate>();
        foreach (var r in created)
        {
            var found = r.PrevId is not null;
            var start = found ? 1 : BillingRules.StartingMonth(year, r.AccountDate);
            var bf = found ? BillingRules.NewBf(r.PrevStart ?? 1, r.PrevCharges ?? 0, r.PrevBf ?? 0, r.PrevReceived ?? 0) : 0;
            result.Add(new(r.Account, r.Name, r.EstateName, r.HouseNo ?? "", r.EstateId, r.Charges, start, false, found, r.PrevCharges, r.PrevBf, r.PrevReceived,
                bf, Missing(r.Account, start), BillingRules.Flags(found, bf, r.PrevReceived ?? 0, false)));
        }
        foreach (var r in existing)
        {
            var start = r.StartingMonth is >= 1 and <= 12 ? r.StartingMonth : 1;
            var missing = Missing(r.Account, start);
            if (missing > 0)
                result.Add(new(r.Account, r.Name, r.EstateName, r.HouseNo ?? "", r.EstateId, r.Charges, start, true, false, null, null, null, r.Bf, missing,
                    BillingRules.Flags(true, r.Bf, 0, true)));
        }
        return result.OrderBy(x => x.EstateName).ThenBy(x => x.HouseNo).ThenBy(x => x.Account, StringComparer.Ordinal).ToList();
    }
}

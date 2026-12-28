using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M32: the year row and bills one candidate needs (shared by Generate and Reactivate), and who a run set InActive.</summary>
public sealed partial class SqlBillingStore
{
    /// <summary>Adds the customer's row for the year when missing (bf from the candidate) and every missing bill label from its starting
    /// month to December. Returns the row id, whether it was created, the bill lines added and the starting month used.</summary>
    private static Task<(int Id, bool Created, int Lines, int Start)> WriteYear(SqlConnection c, DbTransaction tx, Candidate x, int year, DateTime today, CancellationToken ct) =>
        c.QuerySingleAsync<(int, bool, int, int)>(new CommandDefinition("""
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
            SELECT @id, @created, @lines, @start;
            """, new
        {
            year, today, account = Ansi(x.Account, 45), estateId = x.EstateId, billCharges = x.Charges, bf = x.NewBf, startingMonth = x.StartingMonth
        }, tx, cancellationToken: ct));

    private sealed record CustomerState(string Account, string Status);

    /// <summary>Sets an InActive customer Active, then for every billed year from the current business year on (oldest first, so each
    /// year's brought-forward comes from the row just added) adds the row and bills Generate would give them. Null when not found.</summary>
    public async Task<CustomerReactivation?> Reactivate(int customerId, Actor actor, CancellationToken ct)
    {
        var today = Today;
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await BillingLock.Take(c, tx, ct);
        var customer = await c.QuerySingleOrDefaultAsync<CustomerState>(new CommandDefinition(
            "SELECT account AS Account, ISNULL(status,'') AS Status FROM dbo.customer WITH (UPDLOCK, HOLDLOCK) WHERE idcustomer=@customerId",
            new { customerId }, tx, cancellationToken: ct));
        if (customer is null) return null;
        if (string.Equals(customer.Status.Trim(), "Active", StringComparison.OrdinalIgnoreCase)) throw new ConcurrencyConflictException("The customer is already active.");
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.customer SET status='Active' WHERE idcustomer=@customerId",
            new { customerId }, tx, cancellationToken: ct));
        var years = await c.QueryAsync<int>(new CommandDefinition("SELECT DISTINCT [year] FROM dbo.billing_run WHERE [year] >= @first ORDER BY [year]",
            new { first = today.Year }, tx, cancellationToken: ct));
        var added = new List<int>();
        foreach (var year in years)
            foreach (var x in await Candidates(c, tx, year, today, ct, customer.Account))
            {
                var (_, created, lines, _) = await WriteYear(c, tx, x, year, today, ct);
                if ((created || lines > 0) && !added.Contains(year)) added.Add(year);
            }
        var username = await Username(c, tx, actor, ct);
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.billing_run_inactive SET reactivatedutc=@nowUtc, reactivatedby=@username WHERE account=@account AND reactivatedutc IS NULL
            """, new { nowUtc = NowUtc, username = Ansi(username, 45), account = Ansi(customer.Account, 45) }, tx, cancellationToken: ct));
        await Audit(c, tx, clock, actor, "CustomerReactivated", "Customer", customerId, new { account = customer.Account, years = added }, ct);
        await tx.CommitAsync(ct);
        return new(customerId, customer.Account, added);
    }

    public async Task<BillingRunInactivePage?> RunInactive(int id, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        await using var c = await Open(ct);
        if (await RunView(c, null, id, ct) is null) return null;
        var total = await c.QuerySingleAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.billing_run_inactive WHERE runid=@id", new { id }, cancellationToken: ct));
        var rows = await c.QueryAsync<BillingRunInactiveLine>(new CommandDefinition("""
            SELECT c.idcustomer AS CustomerId, i.account AS Account, ISNULL(c.name,'') AS Name, i.newbf AS NewBf, ISNULL(c.status,'') AS Status,
              i.reactivatedutc AS ReactivatedUtc, i.reactivatedby AS ReactivatedBy
            FROM dbo.billing_run_inactive i
            OUTER APPLY (SELECT TOP (1) idcustomer, name, status FROM dbo.customer WHERE account=i.account ORDER BY idcustomer) c
            WHERE i.runid=@id ORDER BY i.id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
            """, new { id, skip, take }, cancellationToken: ct));
        return new(rows.ToList(), total);
    }
}

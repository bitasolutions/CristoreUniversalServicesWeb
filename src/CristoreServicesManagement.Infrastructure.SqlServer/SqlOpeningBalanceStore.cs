using System.Data.Common;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M05 opening balances on canonical dbo.balance. Port of desktop Frm/Invoices/GeneralList (year list) and
/// CustomerOpeningBalance (UniversalServices; identical in -lic). Owner decisions: every change touches only the selected
/// year row (the desktop updated all years of the account), needs a reason and is audited, and the OB/{account} statement
/// line gets its AMOUNT set to the new balance forward (the desktop set paid). See docs/modules/M05-opening-balances-plan.md.
/// </summary>
public sealed class SqlOpeningBalanceStore(ITenantConnectionFactory connections, TimeProvider clock) : IOpeningBalanceStore
{
    private const string Paid = "(b.january+b.february+b.march+b.april+b.may+b.june+b.july+b.august+b.september+b.october+b.november+b.december)";
    private const string Columns = $"""
        b.idbalance AS Id, b.account AS Account, c.name AS Name, c.estate_no AS HouseCode, b.estateid AS EstateId, e.estate AS EstateName,
        b.[year] AS Year, b.charges AS Charges, b.bf AS Bf, b.openingbalance AS OpeningBalance, b.cbalance AS CBalance,
        CONVERT(decimal(18,2),{Paid}) AS Paid, c.charges AS CustomerCharges
        """;
    private const string Joins = "LEFT JOIN dbo.customer c ON c.account=b.account LEFT JOIN dbo.estate e ON e.id=b.estateid";

    private DateTime Now() => BusinessTime.Now(clock.GetUtcNow());
    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };
    private async Task<SqlConnection> Open(CancellationToken ct) => (SqlConnection)await connections.OpenAsync(ct);

    public async Task<IReadOnlyList<int>> Years(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return (await c.QueryAsync<int>(new CommandDefinition("SELECT DISTINCT [year] FROM dbo.balance ORDER BY [year] DESC", cancellationToken: ct))).AsList();
    }

    public async Task<BalancePage> Rows(int year, string? search, int? estateId, int skip, int take, CancellationToken ct)
    {
        if (year is < 1900 or > 9999) throw new ArgumentException("Select a valid year.");
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is { Length: > 100 }) throw new ArgumentException("Search must be at most 100 characters.");
        var pattern = term is null ? null : "%" + term.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
        const string where = """
            WHERE b.[year]=@year AND (@estateId IS NULL OR b.estateid=@estateId)
              AND (@pattern IS NULL OR c.name LIKE @pattern OR b.account LIKE @pattern OR c.estate_no LIKE @pattern)
            """;
        var args = new { year, estateId, pattern = Ansi(pattern, 255), skip, take };
        await using var c = await Open(ct);
        var total = await c.QuerySingleAsync<int>(new CommandDefinition($"SELECT COUNT(*) FROM dbo.balance b {Joins} {where}", args, cancellationToken: ct));
        var items = (await c.QueryAsync<BalanceRowView>(new CommandDefinition(
            $"SELECT {Columns}, CONVERT(decimal(15,2),NULL) AS StatementAmount, CONVERT(int,NULL) AS StatementYear, CONVERT(int,NULL) AS FirstYear, CONVERT(int,NULL) AS LastYear FROM dbo.balance b {Joins} {where} ORDER BY b.account OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct))).AsList();
        return new(items, total);
    }

    public async Task<BalanceRowView?> Row(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await Load(c, null, id, ct);
    }

    public async Task<BalanceRowView?> ChangeOpening(int id, OpeningBalanceChange change, Actor actor, CancellationToken ct)
    {
        if (change?.Original is null) throw new ArgumentException("The loaded balance values are required.");
        var v = OpeningBalanceRules.ValidateOpening(change.Annual, change.Bf, change.Charges, change.Reason);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadForChange(c, tx, id, change.Original, ct);
        if (before is null) { await tx.RollbackAsync(ct); return null; }
        BillingRules.RequireWritableYear(before.Year, Now().Date);

        // Desktop: UPDATE balance SET cbalance=annual, bf, charges, openingbalance=annual+bf (all years; here the selected year only).
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.balance SET cbalance=@Annual,bf=@Bf,charges=@Charges,openingbalance=@OpeningBalance WHERE idbalance=@id",
            new { v.Annual, v.Bf, v.Charges, v.OpeningBalance, id }, tx, cancellationToken: ct));

        // OB/{account} statement line. The line belongs to one bill year, so it follows only that year's balance forward:
        // it is updated when the selected year is its bill year, and created (IsOpeningAcc=1, kept by invoicing cleanup)
        // only when it is missing and the selected year is the account's first balance year. Otherwise it is left unchanged.
        var invoice = Ansi("OB/" + before.Account, 45);
        var line = await c.QuerySingleOrDefaultAsync<StatementRow>(new CommandDefinition(
            "SELECT TOP (1) idcustomer_statement AS Id, amount AS Amount, billyear AS BillYear FROM dbo.customer_statement WITH (UPDLOCK) WHERE invoice_no=@invoice AND cust_acc=@account ORDER BY idcustomer_statement",
            new { invoice, account = Ansi(before.Account, 45) }, tx, cancellationToken: ct));
        object statement;
        if (line is not null && line.BillYear == before.Year)
        {
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.customer_statement SET amount=@Bf WHERE idcustomer_statement=@Id", new { v.Bf, line.Id }, tx, cancellationToken: ct));
            statement = new { action = "updated", invoice = invoice.Value, before = line.Amount, after = v.Bf, billYear = line.BillYear };
        }
        else if (line is not null)
            statement = new { action = "unchanged", invoice = invoice.Value, reason = $"The opening line belongs to bill year {line.BillYear}.", amount = line.Amount, billYear = line.BillYear };
        else if (before.Year == before.FirstYear)
        {
            var today = Now().Date;
            // Desktop insert values (memo OPENINGBAL, comment CUSTOMER OPENING BALANCE, amount = bf); bill year = the selected year.
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.customer_statement(invoice_no,cust_acc,date,amount,paid,memo,entrydate,statementcomment,billyear,IsOpeningAcc)
                VALUES(@invoice,@account,@today,@Bf,0,'OPENINGBAL',@today,'CUSTOMER OPENING BALANCE',@year,1)
                """, new { invoice, account = Ansi(before.Account, 45), today, v.Bf, year = before.Year }, tx, cancellationToken: ct));
            statement = new { action = "inserted", invoice = invoice.Value, after = v.Bf, billYear = before.Year };
        }
        else
            statement = new { action = "unchanged", invoice = invoice.Value, reason = $"No opening line, and {before.Year} is not the account's first balance year ({before.FirstYear})." };

        var after = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "OpeningBalanceChanged", id, new { account = before.Account, year = before.Year, reason = v.Reason, before, after, statement }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    public async Task<BalanceRowView?> ChangeCharges(int id, BalanceChargesChange change, Actor actor, CancellationToken ct)
    {
        if (change?.Original is null) throw new ArgumentException("The loaded balance values are required.");
        var charges = OpeningBalanceRules.Charges(change.Charges);
        var reason = OpeningBalanceRules.Reason(change.Reason);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var before = await LoadForChange(c, tx, id, change.Original, ct);
        if (before is null) { await tx.RollbackAsync(ct); return null; }
        BillingRules.RequireWritableYear(before.Year, Now().Date);

        // Desktop: paid = months − bf; cbalance = charges × 12 − paid (all years; here the selected year only).
        var cbalance = OpeningBalanceRules.ChargesBalance(charges, before.Paid, before.Bf);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.balance SET charges=@charges,cbalance=@cbalance WHERE idbalance=@id",
            new { charges, cbalance, id }, tx, cancellationToken: ct));
        // Desktop also set customer.charges. The customer's charge is the current billing rate, so it follows only the
        // account's latest balance year; correcting an older year leaves it unchanged.
        object customer = new { action = "unchanged", charges = before.CustomerCharges, reason = $"{before.Year} is not the account's latest balance year ({before.LastYear})." };
        if (before.Year == before.LastYear)
        {
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.customer SET charges=@charges WHERE account=@account",
                new { charges, account = Ansi(before.Account, 45) }, tx, cancellationToken: ct));
            customer = new { action = "updated", before = before.CustomerCharges, after = charges };
        }
        var after = (await Load(c, tx, id, ct))!;
        await Audit(c, tx, actor, "BalanceChargesChanged", id, new { account = before.Account, year = before.Year, reason, before, after, customer }, ct);
        await tx.CommitAsync(ct);
        return after;
    }

    /// <summary>Locks the year row; null when missing. Refuses rows without a customer and rows changed since loaded.</summary>
    private static async Task<BalanceRowView?> LoadForChange(SqlConnection c, DbTransaction tx, int id, BalanceSnapshot original, CancellationToken ct)
    {
        var row = await Load(c, tx, id, ct, locked: true);
        if (row is null) return null;
        if (row.Name is null) throw new ArgumentException("This balance row has no customer record and cannot be corrected here.");
        if (row.Charges != original.Charges || row.Bf != original.Bf || row.OpeningBalance != original.OpeningBalance || row.CBalance != original.CBalance || row.Paid != original.Paid)
            throw new ConcurrencyConflictException("This balance was changed since you opened it. Reload it and try again.");
        return row;
    }

    private static Task<BalanceRowView?> Load(SqlConnection c, DbTransaction? tx, int id, CancellationToken ct, bool locked = false) =>
        c.QuerySingleOrDefaultAsync<BalanceRowView>(new CommandDefinition($"""
            SELECT {Columns}, s.amount AS StatementAmount, s.billyear AS StatementYear, y.FirstYear, y.LastYear
            FROM dbo.balance b {(locked ? "WITH (UPDLOCK, HOLDLOCK)" : "")} {Joins}
            OUTER APPLY (SELECT TOP (1) amount, billyear FROM dbo.customer_statement WHERE invoice_no='OB/'+b.account AND cust_acc=b.account ORDER BY idcustomer_statement) s
            OUTER APPLY (SELECT MIN([year]) AS FirstYear, MAX([year]) AS LastYear FROM dbo.balance x WHERE x.account=b.account) y
            WHERE b.idbalance=@id
            """, new { id }, tx, cancellationToken: ct));

    private sealed record StatementRow(int Id, decimal Amount, int? BillYear);

    private async Task Audit(SqlConnection c, DbTransaction tx, Actor actor, string action, int id, object details, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("INSERT app.AuditEvents(ActorId,Action,EntityType,EntityId,Details,RecordedUtc,CorrelationId) VALUES(@Id,@action,N'Balance',@entityId,@details,@now,@CorrelationId)",
            new { actor.Id, action, entityId = id, details = JsonSerializer.Serialize(details), now = clock.GetUtcNow().UtcDateTime, actor.CorrelationId }, tx, cancellationToken: ct));
}

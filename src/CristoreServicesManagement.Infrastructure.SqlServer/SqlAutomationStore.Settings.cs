using System.Data;
using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M21 company letter, Require ID number, and system account numbers (K1, K2... never reused).</summary>
public sealed partial class SqlAutomationStore
{
    public const string PrefixLockedMessage = "The company letter cannot change after account numbers have been issued.";
    private const string CounterKind = "SysAccount";
    private sealed record State(string? AccountPrefix, bool RequireIdNo, int NextNumber, bool Issued, int CustomersWithoutNumber);

    /// <summary>Takes the SysAccount counter row lock on its own, before any other read, so every writer locks in the same order.</summary>
    private static Task LockCounter(SqlConnection c, DbTransaction tx, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("SELECT nextnumber FROM dbo.document_counter WITH (UPDLOCK, HOLDLOCK) WHERE kind=@kind",
            new { kind = Ansi(CounterKind, 12) }, tx, cancellationToken: ct));

    private static async Task<State?> Read(SqlConnection c, DbTransaction tx, CancellationToken ct, bool lockCounter = false)
    {
        if (lockCounter) await LockCounter(c, tx, ct);
        return await c.QuerySingleOrDefaultAsync<State>(new CommandDefinition($"""
            SELECT TOP (1) cd.AccountPrefix AS AccountPrefix, cd.RequireIdNo AS RequireIdNo,
                   (SELECT nextnumber FROM dbo.document_counter WHERE kind='{CounterKind}') AS NextNumber,
                   CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.customer WHERE SystemAccountNo IS NOT NULL) THEN 1 ELSE 0 END AS bit) AS Issued,
                   (SELECT COUNT(*) FROM dbo.customer WHERE SystemAccountNo IS NULL) AS CustomersWithoutNumber
            FROM dbo.company_details cd ORDER BY cd.idcompany
            """, transaction: tx, cancellationToken: ct));
    }

    private static AutomationSettingsView View(State s) =>
        new(s.AccountPrefix, s.NextNumber > 1 || s.Issued, s.RequireIdNo, s.NextNumber, s.CustomersWithoutNumber,
            Version(new { s.AccountPrefix, s.RequireIdNo }));

    public async Task<AutomationSettingsView> Settings(CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var state = await Read(c, tx, ct) ?? throw new ArgumentException("Save company settings first.");
        await tx.CommitAsync(ct);
        return View(state);
    }

    public async Task<AutomationSettingsView> SaveSettings(AutomationSettingsUpdate update, Actor actor, CancellationToken ct)
    {
        if (update?.Changes is null) throw new ArgumentException("Enter the automation settings.");
        var prefix = string.IsNullOrWhiteSpace(update.Changes.AccountPrefix) ? null : SystemAccountRules.NormalizePrefix(update.Changes.AccountPrefix);
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var before = await Read(c, tx, ct, lockCounter: true) ?? throw new ArgumentException("Save company settings first.");
        if (update.Version != View(before).Version) throw new ConcurrencyConflictException(Stale);
        if (View(before).PrefixLocked && prefix != before.AccountPrefix) throw new ArgumentException(PrefixLockedMessage);
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.company_details SET AccountPrefix=@prefix,RequireIdNo=@RequireIdNo",
            new { prefix = Ansi(prefix, 5), update.Changes.RequireIdNo }, tx, cancellationToken: ct));
        await Audit(c, tx, clock, actor, "AutomationSettingsUpdated", "AutomationSettings", 0,
            new { before = new { before.AccountPrefix, before.RequireIdNo }, after = new { AccountPrefix = prefix, update.Changes.RequireIdNo } }, ct);
        var after = await Read(c, tx, ct);
        await tx.CommitAsync(ct);
        return View(after!);
    }

    public async Task<AssignNumbersResult> AssignNumbers(Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // The counter row lock serializes assignment with other assignments and with new customers (Task 4 takes it first too).
        var state = await Read(c, tx, ct, lockCounter: true) ?? throw new ArgumentException("Save company settings first.");
        if (state.AccountPrefix is null) throw new ArgumentException("Set the company letter first.");
        var assigned = await c.ExecuteAsync(new CommandDefinition("""
            WITH n AS (SELECT SystemAccountNo, ROW_NUMBER() OVER (ORDER BY idcustomer) AS rn FROM dbo.customer WITH (UPDLOCK, HOLDLOCK) WHERE SystemAccountNo IS NULL)
            UPDATE n SET SystemAccountNo = @prefix + CAST(@next + rn - 1 AS varchar(12));
            """, new { prefix = Ansi(state.AccountPrefix, 5), next = state.NextNumber }, tx, cancellationToken: ct));
        string? first = null, last = null;
        if (assigned > 0)
        {
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.document_counter SET nextnumber=nextnumber+@assigned WHERE kind=@kind",
                new { assigned, kind = Ansi(CounterKind, 12) }, tx, cancellationToken: ct));
            first = SystemAccountRules.Format(state.AccountPrefix, state.NextNumber);
            last = SystemAccountRules.Format(state.AccountPrefix, state.NextNumber + assigned - 1);
        }
        var message = assigned == 0 ? "Every customer already has a system account number."
            : $"Assigned {first}–{last} ({assigned} customer{(assigned == 1 ? "" : "s")}).";
        await AutomationLogSql.Write(c, tx, new(AutomationKinds.Numbers, assigned == 0 ? "skipped" : "done", null, null, null, null, message, actor.Id), clock, ct);
        if (assigned > 0)
            await Audit(c, tx, clock, actor, "SystemAccountNumbersAssigned", "Customer", 0, new { assigned, first, last }, ct);
        var after = await Read(c, tx, ct);
        await tx.CommitAsync(ct);
        return new(assigned, first, last, View(after!));
    }

    /// <summary>The next system account number for a new customer, inside the caller's transaction; null when no company letter is set.</summary>
    internal static async Task<string?> NextSystemAccount(SqlConnection c, DbTransaction tx, CancellationToken ct)
    {
        // Lock first: the letter is read only after any settings save holding the counter has committed.
        await LockCounter(c, tx, ct);
        var prefix = await c.ExecuteScalarAsync<string?>(new CommandDefinition("SELECT TOP (1) AccountPrefix FROM dbo.company_details ORDER BY idcompany", transaction: tx, cancellationToken: ct));
        if (string.IsNullOrEmpty(prefix)) return null;
        return SystemAccountRules.Format(prefix, await NextNumber(c, tx, CounterKind, ct));
    }
}

using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using System.Data.Common;
using CristoreServicesManagement.Application;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M26 random scenarios (owner, 26 December 2026): picks random active customers billed this year and previews five payments,
/// one per case, each through <see cref="PreviewPayment"/> (its own transaction, always rolled back). Picking only reads.
/// </summary>
public sealed partial class SqlAutomationSimulator
{
    internal const string UnknownPayer = "SIM UNKNOWN PAYER";
    private const decimal NoDebtAmount = 1000m, Extra = 500m;

    private sealed record Pick(string Account, string Name, string? Phone, string? MpesaName, string? Typed, decimal Owed);

    private sealed record Planned(string Case, Pick? Who, SimulatedPaymentInput Input);

    public async Task<ScenarioRun> PreviewScenarios(ScenarioInput input, CancellationToken ct)
    {
        var mode = input?.Mode?.Trim().ToLowerInvariant();
        if (mode is not ("paybill" or "buygoods")) throw new ArgumentException("Mode: paybill or buygoods.");
        var (plan, note) = await Plan(mode == "paybill", input!.AsIfAutoMatch, input.AsIfReceipts, null, ct);
        var items = new List<PaymentScenario>();
        foreach (var p in plan)
            items.Add(new(p.Case, p.Who?.Account, p.Who?.Name, p.Who?.Owed, p.Input, await PreviewPayment(p.Input, ct)));
        return new(mode == "paybill", items, note);
    }

    /// <summary>
    /// Real random scenarios: the same five cases, built for the company's own Paybill / Buy Goods (the real matcher uses it) and queued
    /// in one transaction through the real path. The "as if" switches do not apply; every SMS goes to input.SmsTo.
    /// </summary>
    public async Task<ScenarioQueued> QueueScenarios(ScenarioInput input, Actor actor, CancellationToken ct)
    {
        var smsPhone = SmsNumber(input?.SmsTo);
        if (!options.Enabled) throw new UnauthorizedAccessException(RealRunOff);
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var paybill = await c.ExecuteScalarAsync<bool?>(new CommandDefinition("SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id", transaction: tx, cancellationToken: ct)) ?? true;
        var (plan, note) = await Plan(paybill, false, false, input!.SmsTo!.Trim(), ct);
        var items = new List<QueuedScenario>();
        foreach (var p in plan)
            items.Add(new(p.Case, p.Who?.Account, p.Who?.Name, p.Who?.Owed, p.Input, await QueueOne(c, tx, p.Input with { Mode = null }, smsPhone, p.Case, actor, ct)));
        await tx.CommitAsync(ct);
        return new(paybill, items, note);
    }

    private async Task<(List<Planned> Plan, string? Note)> Plan(bool paybill, bool asIfAutoMatch, bool asIfReceipts, string? smsTo, CancellationToken ct)
    {
        var mode = paybill ? "paybill" : "buygoods";
        var today = BusinessTime.Today(clock.GetUtcNow());
        var (picks, unknownPhone) = await PickCustomers(today, ct);
        if (picks.Count == 0) throw new ArgumentException($"No active customers with {today.Year} billing to pick from.");

        var unused = picks.ToList();
        Pick? Take(Func<Pick, bool> prefer)
        {
            var p = unused.FirstOrDefault(prefer) ?? unused.FirstOrDefault();
            if (p is not null) unused.Remove(p);
            return p;
        }
        static decimal Base(Pick p) => p.Owed > 0 ? p.Owed : NoDebtAmount;
        SimulatedPaymentInput Pay(decimal amount, string? phone, string? name, string? account) =>
            new(mode, amount, phone, name, account, null, asIfAutoMatch, asIfReceipts, smsTo);
        // Cases 1-3: Paybill types the system account number (ID number if none); Buy Goods sends the saved M-Pesa name and phone.
        SimulatedPaymentInput Normal(Pick p, decimal amount) =>
            paybill ? Pay(amount, p.Phone, p.Name, p.Typed) : Pay(amount, p.Phone, p.MpesaName ?? p.Name, null);

        var plan = new List<Planned>();
        bool Ready(Pick p) => paybill ? p.Typed is not null : p.Phone is not null;
        if (Take(p => Ready(p) && p.Owed > 0) is { } exact) plan.Add(new("Exact", exact, Normal(exact, Base(exact))));
        if (Take(p => Ready(p) && p.Owed > 0) is { } more) plan.Add(new("More", more, Normal(more, Base(more) + Extra)));
        if (Take(p => Ready(p) && p.Owed > 1) is { } less) plan.Add(new("Less", less, Normal(less, Math.Max(1m, Math.Floor(Base(less) / 2)))));
        // Another way: Paybill with no account typed (only the phone can match); Buy Goods with the phone and a name nobody saved.
        if (Take(p => p.Phone is not null && p.Owed > 0) is { } other)
            plan.Add(new("Another way", other, Pay(Base(other), other.Phone, paybill ? other.Name : UnknownPayer, null)));
        plan.Add(new("No match", null, Pay(NoDebtAmount, unknownPhone, UnknownPayer, paybill ? "SIMX" + Random.Shared.Next(100000, 999999) : null)));
        return (plan, plan.Count < 5 ? $"Only {picks.Count} customer{(picks.Count == 1 ? "" : "s")} with {today.Year} billing; some cases were left out." : null);
    }

    /// <summary>Up to 60 random active customers billed this year, those who owe first, and a phone number no customer has.</summary>
    private async Task<(List<Pick> Picks, string? UnknownPhone)> PickCustomers(DateTime today, CancellationToken ct)
    {
        await using var c = (SqlConnection)await connections.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var rows = (await c.QueryAsync<int>(new CommandDefinition("""
            SELECT TOP (60) MIN(b.idbalance) FROM dbo.balance b JOIN dbo.customer c ON c.account = b.account
            WHERE b.[year] = @year AND c.status = 'Active' GROUP BY b.account ORDER BY NEWID()
            """, new { year = today.Year }, tx, cancellationToken: ct))).ToArray();
        var owed = rows.Length == 0 ? [] : (await SqlBillingStore.ReminderSources(c, tx, rows, today, ct))
            .GroupBy(r => r.Account, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Balance, StringComparer.OrdinalIgnoreCase);
        var accounts = owed.Keys.Select(a => StoreSql.Ansi(a, 45)).ToList();
        var details = accounts.Count == 0 ? [] : (await c.QueryAsync<(string Account, string Name, string? Contact1, string? Contact2, string? MpesaName, string? SystemAccountNo, string? IdNo)>(
            new CommandDefinition("SELECT account, ISNULL(name,''), contact1, contact2, mpesaname, SystemAccountNo, IdNo FROM dbo.customer WHERE account IN @accounts",
                new { accounts }, tx, cancellationToken: ct))).ToList();
        var byAccount = details.GroupBy(d => d.Account, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        static string? Msisdn(string? contact) => PaymentIntakeRules.RealPhone(contact) is { } tel ? "254" + tel[1..] : null;
        var picks = owed.Keys.Where(byAccount.ContainsKey).Select(a =>
        {
            var d = byAccount[a];
            return new Pick(d.Account, d.Name, Msisdn(d.Contact1) ?? Msisdn(d.Contact2), Blank(d.MpesaName), Blank(d.SystemAccountNo) ?? Blank(d.IdNo), Math.Round(owed[a], 2));
        }).OrderByDescending(p => p.Owed > 0).ToList();   // stable: random order kept within each group

        string? unknown = null;
        for (var i = 0; i < 20 && unknown is null; i++)
        {
            var last9 = "7" + Random.Shared.Next(10000000, 99999999);
            var used = await c.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.customer WHERE RIGHT(LTRIM(RTRIM(contact1)),9) = @last9 OR RIGHT(LTRIM(RTRIM(contact2)),9) = @last9",
                new { last9 }, tx, cancellationToken: ct));
            if (used == 0) unknown = "254" + last9;
        }
        await tx.RollbackAsync(ct);
        return (picks, unknown);
    }
}

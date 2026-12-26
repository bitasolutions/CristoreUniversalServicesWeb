using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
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

    public async Task<ScenarioRun> PreviewScenarios(ScenarioInput input, CancellationToken ct)
    {
        var mode = input?.Mode?.Trim().ToLowerInvariant();
        if (mode is not ("paybill" or "buygoods")) throw new ArgumentException("Mode: paybill or buygoods.");
        var paybill = mode == "paybill";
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
            new(mode, amount, phone, name, account, null, input!.AsIfAutoMatch, input.AsIfReceipts);
        // Cases 1-3: Paybill types the system account number (ID number if none); Buy Goods sends the saved M-Pesa name and phone.
        SimulatedPaymentInput Normal(Pick p, decimal amount) =>
            paybill ? Pay(amount, p.Phone, p.Name, p.Typed) : Pay(amount, p.Phone, p.MpesaName ?? p.Name, null);

        var plan = new List<(string Case, Pick? Who, SimulatedPaymentInput Input)>();
        bool Ready(Pick p) => paybill ? p.Typed is not null : p.Phone is not null;
        if (Take(p => Ready(p) && p.Owed > 0) is { } exact) plan.Add(("Exact", exact, Normal(exact, Base(exact))));
        if (Take(p => Ready(p) && p.Owed > 0) is { } more) plan.Add(("More", more, Normal(more, Base(more) + Extra)));
        if (Take(p => Ready(p) && p.Owed > 1) is { } less) plan.Add(("Less", less, Normal(less, Math.Max(1m, Math.Floor(Base(less) / 2)))));
        // Another way: Paybill with no account typed (only the phone can match); Buy Goods with the phone and a name nobody saved.
        if (Take(p => p.Phone is not null && p.Owed > 0) is { } other)
            plan.Add(("Another way", other, Pay(Base(other), other.Phone, paybill ? other.Name : UnknownPayer, null)));
        plan.Add(("No match", null, Pay(NoDebtAmount, unknownPhone, UnknownPayer, paybill ? "SIMX" + Random.Shared.Next(100000, 999999) : null)));

        var items = new List<PaymentScenario>();
        foreach (var (name, who, payment) in plan)
            items.Add(new(name, who?.Account, who?.Name, who?.Owed, payment, await PreviewPayment(payment, ct)));
        var note = plan.Count < 5 ? $"Only {picks.Count} customer{(picks.Count == 1 ? "" : "s")} with {today.Year} billing; some cases were left out." : null;
        return new(paybill, items, note);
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

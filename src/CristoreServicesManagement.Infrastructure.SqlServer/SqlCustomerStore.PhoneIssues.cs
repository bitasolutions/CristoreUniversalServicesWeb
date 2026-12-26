using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M28 "Phone numbers to fix": numbers on more than one customer, the same number twice on one customer, and numbers not
/// saved as 0 + 9 digits; plus the admin action that converts readable numbers (e.g. 712345678) to 07 form.
/// </summary>
public sealed partial class SqlCustomerStore
{
    private sealed record PhoneCustomerRow(int Id, string Account, string Name, string? Contact1, string? Contact2);

    private static string Key(string number) => CustomerRules.PhoneKey(number) ?? number;

    public async Task<IReadOnlyList<PhoneIssue>> PhoneIssues(CancellationToken ct)
    {
        await using var c = await Open(ct);
        var rows = (await c.QueryAsync<PhoneCustomerRow>(new CommandDefinition(
            "SELECT idcustomer AS Id, account AS Account, ISNULL(name,'') AS Name, contact1 AS Contact1, contact2 AS Contact2 FROM dbo.customer ORDER BY idcustomer",
            cancellationToken: ct))).AsList();
        PhoneIssueCustomer View(PhoneCustomerRow r) => new(r.Id, r.Account, r.Name, r.Contact1, r.Contact2);
        var numbers = rows.SelectMany(r => new[] { r.Contact1, r.Contact2 }.Select(n => (n ?? "").Trim()).Where(n => n.Length > 0).Select(n => (Row: r, Number: n))).ToList();

        var shared = numbers.GroupBy(x => Key(x.Number)).Where(g => g.Select(x => x.Row.Id).Distinct().Count() > 1)
            .Select(g => new PhoneIssue(g.Key, "shared", g.Select(x => x.Row).DistinctBy(r => r.Id).Select(View).ToList()));
        var twice = rows.Where(r => (r.Contact2 ?? "").Trim().Length > 0 && Key((r.Contact1 ?? "").Trim()) == Key(r.Contact2!.Trim()))
            .Select(r => new PhoneIssue(Key(r.Contact1!.Trim()), "same-twice", [View(r)]));
        var format = numbers.Where(x => CustomerRules.PhoneKey(x.Number) != x.Number)
            .Select(x => new PhoneIssue(x.Number, "format", [View(x.Row)]));
        return shared.OrderBy(i => i.Number, StringComparer.Ordinal)
            .Concat(twice.OrderBy(i => i.Number, StringComparer.Ordinal))
            .Concat(format.DistinctBy(i => (i.Number, i.Customers[0].Id)).OrderBy(i => i.Number, StringComparer.Ordinal))
            .ToList();
    }

    public async Task<PhoneConvertResult> ConvertPhones(Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var candidates = (await c.QueryAsync<PhoneCustomerRow>(new CommandDefinition(
            "SELECT idcustomer AS Id, account AS Account, ISNULL(name,'') AS Name, contact1 AS Contact1, contact2 AS Contact2 FROM dbo.customer ORDER BY idcustomer",
            cancellationToken: ct))).Where(r => Convertible(r.Contact1) || Convertible(r.Contact2)).ToList();
        var converted = 0;
        var skipped = new List<PhoneConvertSkip>();
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            await using var tx = await c.BeginTransactionAsync(ct);
            var row = await c.QuerySingleOrDefaultAsync<PhoneCustomerRow>(new CommandDefinition(
                "SELECT idcustomer AS Id, account AS Account, ISNULL(name,'') AS Name, contact1 AS Contact1, contact2 AS Contact2 FROM dbo.customer WITH (UPDLOCK, HOLDLOCK) WHERE idcustomer=@Id",
                candidate, tx, cancellationToken: ct));
            if (row is null) { await tx.RollbackAsync(ct); continue; }
            var c1 = (row.Contact1 ?? "").Trim(); var c2 = (row.Contact2 ?? "").Trim();
            var (n1, n2) = (c1, c2);
            foreach (var slot in new[] { 1, 2 })
            {
                var stored = slot == 1 ? c1 : c2;
                if (!Convertible(stored)) continue;
                var key = CustomerRules.PhoneKey(stored)!;
                var other = slot == 1 ? n2 : n1;
                if (other.Length > 0 && Key(other) == key) { skipped.Add(new(row.Id, row.Account, stored, "Same as the other number")); continue; }
                if (await PhoneOwnerOf(c, tx, row.Id, key, ct, locked: true) is { } owner)
                { skipped.Add(new(row.Id, row.Account, stored, $"{key} is used by customer {owner.Account} ({owner.Name})")); continue; }
                if (slot == 1) n1 = key; else n2 = key;
            }
            if ((n1, n2) == (c1, c2)) { await tx.RollbackAsync(ct); continue; }
            try
            {
                await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.customer SET contact1=@n1, contact2=@n2 WHERE idcustomer=@Id",
                    new { n1 = Ansi(n1, 10), n2 = Ansi(n2, 10), row.Id }, tx, cancellationToken: ct));
                await Audit(c, tx, actor, "CustomerPhoneConverted", row.Id, new { before = new { contact1 = c1, contact2 = c2 }, after = new { contact1 = n1, contact2 = n2 } }, ct);
                await tx.CommitAsync(ct);
                converted++;
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                await tx.RollbackAsync(ct);
                skipped.Add(new(row.Id, row.Account, c1, "The 07 form is already used by another customer"));
            }
        }
        return new(converted, skipped);
    }

    /// <summary>A stored number that reads as a customer number but is not saved in 07 form (e.g. 712345678).</summary>
    private static bool Convertible(string? stored)
    {
        var s = (stored ?? "").Trim();
        return s.Length > 0 && CustomerRules.PhoneKey(s) is { } key && key != s;
    }
}

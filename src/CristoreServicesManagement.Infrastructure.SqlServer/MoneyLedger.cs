using System.Data.Common;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// The only writer of dbo.money_movement (M12). Cash and M-Pesa always use the seeded Petty cash and Mobile money accounts;
/// Bank transfer uses an active bank account the user chose. An account balance is its opening balance plus its movements.
/// </summary>
internal static class MoneyLedger
{
    public static async Task<(int Id, string Name)> AccountFor(SqlConnection c, DbTransaction tx, string mode, int? accountId, CancellationToken ct)
    {
        var kind = MoneyRules.KindFor(mode);
        if (kind == "Bank")
        {
            var bank = accountId is { } id
                ? await c.QuerySingleOrDefaultAsync<(int Id, string Name)?>(new CommandDefinition(
                    "SELECT id, name FROM dbo.money_account WITH (UPDLOCK, HOLDLOCK) WHERE id=@id AND kind='Bank' AND active=1", new { id }, tx, cancellationToken: ct))
                : null;
            return bank ?? throw new ArgumentException("Choose an active bank account.");
        }
        var fixedAccount = await c.QuerySingleOrDefaultAsync<(int Id, string Name)?>(new CommandDefinition(
            "SELECT id, name FROM dbo.money_account WITH (UPDLOCK, HOLDLOCK) WHERE kind=@kind AND active=1", new { kind = StoreSql.Ansi(kind, 12) }, tx, cancellationToken: ct));
        return fixedAccount ?? throw new ArgumentException(kind == "Cash" ? "The Petty cash account is missing." : "The Mobile money account is missing.");
    }

    /// <summary>amount: positive for money in, negative for money out. Returns the movement id.</summary>
    public static Task<int> Record(SqlConnection c, DbTransaction tx, int accountId, DateTime date, decimal amount, string sourceKind, int sourceId,
        string description, string username, DateTime nowUtc, CancellationToken ct) =>
        c.QuerySingleAsync<int>(new CommandDefinition("""
            INSERT dbo.money_movement(accountid,[date],amount,sourcekind,sourceid,description,username,recordedutc)
            OUTPUT inserted.id
            VALUES(@accountId,@date,@amount,@sourceKind,@sourceId,@description,@username,@nowUtc)
            """, new
        {
            accountId, date = date.Date, amount, sourceKind = StoreSql.Ansi(sourceKind, 20), sourceId,
            description = StoreSql.Ansi(description.Length > 150 ? description[..150] : description, 150), username = StoreSql.Ansi(username, 45), nowUtc
        }, tx, cancellationToken: ct));
}

using CristoreServicesManagement.Application;
using CristoreServicesManagement.Domain;
using Dapper;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlPaymentIntakeStore
{
    public async Task<EquityAccount?> FindEquityAccount(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return await c.QuerySingleOrDefaultAsync<EquityAccount>(new CommandDefinition(
            "SELECT TOP (1) username AS Username, passwordhash AS PasswordHash FROM dbo.equity_api_auth ORDER BY id", cancellationToken: ct));
    }

    public async Task SaveEquityToken(byte[] tokenHash, DateTime expiresUtc, CancellationToken ct)
    {
        await using var c = await Open(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.equity_api_auth SET tokenhash = @tokenHash, tokenexpiresutc = @expiresUtc WHERE id = (SELECT TOP (1) id FROM dbo.equity_api_auth ORDER BY id)",
            new { tokenHash, expiresUtc }, cancellationToken: ct));
    }

    public async Task<bool> EquityTokenValid(string token, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var row = await c.QuerySingleOrDefaultAsync<(byte[]? Hash, DateTime? Expires)>(new CommandDefinition(
            "SELECT TOP (1) tokenhash, tokenexpiresutc FROM dbo.equity_api_auth ORDER BY id", cancellationToken: ct));
        return row.Expires > clock.GetUtcNow().UtcDateTime && PaymentIntakeRules.Matches(row.Hash, token);
    }

    public async Task<string> EquityCustomerName(string? billNumber, CancellationToken ct)
    {
        var number = SystemAccountRules.Match(billNumber);
        if (number.Length == 0) return "";
        string? idNo;
        try { idNo = SystemAccountRules.NormalizeIdNo(billNumber); }
        catch (ArgumentException) { idNo = null; }
        await using var c = await Open(ct);
        return await c.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) name FROM dbo.customer
            WHERE SystemAccountNo = @number OR (@idNo IS NOT NULL AND IdNo = @idNo)
            ORDER BY CASE WHEN SystemAccountNo = @number THEN 0 ELSE 1 END, idcustomer
            """, new { number = Ansi(number.Length > 20 ? number[..20] : number, 20), idNo }, cancellationToken: ct)) ?? "";
    }
}

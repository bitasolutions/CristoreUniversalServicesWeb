using System.Data;
using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlPaymentIntakeStore : IPaymentLinkSettingsStore
{
    public const string NoMpesaApiMessage = "Save the M-Pesa API settings first.";
    private const string StaleLinks = "The payment link settings changed since you opened them. Close and open them again.";

    private sealed record LinkState(int? MpesaId, bool IsPaybill, string? TillNumber, bool PullEnabled, bool LinkSet,
        int? EquityId, string? EquityUsername, string? EquityBillerCode, bool AutoMatch);

    private static async Task<LinkState> ReadLinks(SqlConnection c, DbTransaction? tx, bool locked, CancellationToken ct)
    {
        var hint = locked ? "WITH (UPDLOCK, HOLDLOCK)" : "";
        return await c.QuerySingleAsync<LinkState>(new CommandDefinition($"""
            SELECT a.Id AS MpesaId, ISNULL(a.IsPaybill, 1) AS IsPaybill, a.TillNumber, ISNULL(a.PullEnabled, 0) AS PullEnabled,
                   CAST(CASE WHEN (SELECT TOP (1) PaymentLinkHash FROM dbo.company_details ORDER BY idcompany) IS NULL THEN 0 ELSE 1 END AS bit) AS LinkSet,
                   e.id AS EquityId, e.username AS EquityUsername, e.billercode AS EquityBillerCode,
                   ISNULL((SELECT TOP (1) AutoMatch FROM dbo.company_details ORDER BY idcompany), CAST(0 AS bit)) AS AutoMatch
            FROM (SELECT 1 AS one) x
            OUTER APPLY (SELECT TOP (1) Id, IsPaybill, TillNumber, PullEnabled FROM dbo.tblMpesaApiAuth {hint} ORDER BY Id) a
            OUTER APPLY (SELECT TOP (1) id, username, billercode FROM dbo.equity_api_auth {hint} ORDER BY id) e
            """, transaction: tx, cancellationToken: ct));
    }

    private static PaymentLinkSettingsView LinkView(LinkState s) =>
        new(s.IsPaybill, s.TillNumber, s.PullEnabled, s.LinkSet, s.EquityUsername, s.EquityId is not null, s.EquityBillerCode,
            Version(new { s.IsPaybill, s.TillNumber, s.PullEnabled, s.EquityUsername, s.EquityBillerCode, Equity = s.EquityId is not null, s.AutoMatch }), s.AutoMatch);

    public async Task<PaymentLinkSettingsView> PaymentLinkSettings(CancellationToken ct)
    {
        await using var c = await Open(ct);
        return LinkView(await ReadLinks(c, null, false, ct));
    }

    public async Task<PaymentLinkSettingsView> SavePaymentLinkSettings(PaymentLinkSettingsUpdate update, string? newEquityPasswordHash, Actor actor, CancellationToken ct)
    {
        if (update is null) throw new ArgumentException("Enter the payment link settings.");
        var till = Digits(update.TillNumber, 5, 10, "Till number: 5 to 10 digits.");
        var biller = Digits(update.EquityBillerCode, 1, 20, "Equity biller code: up to 20 digits.");
        var user = string.IsNullOrWhiteSpace(update.EquityUsername) ? null : update.EquityUsername.Trim();
        if (user is { Length: > 60 }) throw new ArgumentException("Equity username: up to 60 characters.");

        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var before = await ReadLinks(c, tx, true, ct);
        if (before.MpesaId is null) throw new ArgumentException(NoMpesaApiMessage);
        if (update.Version != LinkView(before).Version) throw new ConcurrencyConflictException(StaleLinks);
        if (user is not null && before.EquityId is null && newEquityPasswordHash is null) throw new ArgumentException("Enter the Equity password.");

        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.tblMpesaApiAuth SET IsPaybill = @IsPaybill, TillNumber = @till, PullEnabled = @PullEnabled WHERE Id = @MpesaId",
            new { update.IsPaybill, till = Ansi(till, 20), update.PullEnabled, before.MpesaId }, tx, cancellationToken: ct));
        if (update.AutoMatch is { } autoMatch && autoMatch != before.AutoMatch)
            await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.company_details SET AutoMatch = @autoMatch WHERE idcompany = (SELECT TOP (1) idcompany FROM dbo.company_details ORDER BY idcompany)",
                new { autoMatch }, tx, cancellationToken: ct));
        if (user is null)
            await c.ExecuteAsync(new CommandDefinition("DELETE dbo.equity_api_auth", transaction: tx, cancellationToken: ct));
        else if (before.EquityId is null)
            await c.ExecuteAsync(new CommandDefinition("INSERT dbo.equity_api_auth(username, passwordhash, billercode) VALUES(@user, @hash, @biller)",
                new { user, hash = newEquityPasswordHash, biller = Ansi(biller, 20) }, tx, cancellationToken: ct));
        else
            // A new password or username signs Equity out: its current token stops working.
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.equity_api_auth SET username = @user, billercode = @biller, passwordhash = ISNULL(@hash, passwordhash),
                    tokenhash = CASE WHEN @hash IS NULL AND username = @user THEN tokenhash END,
                    tokenexpiresutc = CASE WHEN @hash IS NULL AND username = @user THEN tokenexpiresutc END
                WHERE id = @EquityId
                """, new { user, biller = Ansi(biller, 20), hash = newEquityPasswordHash, before.EquityId }, tx, cancellationToken: ct));

        var after = await ReadLinks(c, tx, false, ct);
        await Audit(c, tx, clock, actor, "PaymentLinksSettingsUpdated", "PaymentLinks", 0, new
        {
            before = new { before.IsPaybill, before.TillNumber, before.PullEnabled, before.EquityUsername, before.EquityBillerCode, before.AutoMatch },
            after = new { after.IsPaybill, after.TillNumber, after.PullEnabled, after.EquityUsername, after.EquityBillerCode, after.AutoMatch },
            equityPasswordChanged = newEquityPasswordHash is not null
        }, ct);
        await tx.CommitAsync(ct);
        return LinkView(after);
    }

    public async Task<string> NewPaymentLink(Actor actor, CancellationToken ct)
    {
        var secret = PaymentIntakeRules.NewSecret();
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var updated = await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.company_details SET PaymentLinkHash = @hash WHERE idcompany = (SELECT TOP (1) idcompany FROM dbo.company_details ORDER BY idcompany)",
            new { hash = PaymentIntakeRules.Hash(secret) }, tx, cancellationToken: ct));
        if (updated == 0) throw new ArgumentException("Save company settings first.");
        await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.equity_api_auth SET tokenhash = NULL, tokenexpiresutc = NULL", transaction: tx, cancellationToken: ct));
        await Audit(c, tx, clock, actor, "PaymentLinksRegenerated", "PaymentLinks", 0, new { regenerated = true }, ct);
        await tx.CommitAsync(ct);
        return secret;
    }

    private static string? Digits(string? value, int min, int max, string message)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.Length < min || v.Length > max || !v.All(char.IsAsciiDigit)) throw new ArgumentException(message);
        return v;
    }
}

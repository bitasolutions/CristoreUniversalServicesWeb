using System.Data.Common;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

public sealed partial class SqlBillingStore
{
    private sealed record MpesaSource(string TransactionNumber, decimal? Amount, int? Status, DateTime? EntryDate);

    public async Task<IReadOnlyList<MpesaMatchCandidate>?> MpesaCandidates(int id, CancellationToken ct)
    {
        await using var c = await Open(ct);
        if (await c.ExecuteScalarAsync<int?>(new CommandDefinition("SELECT idvouchermpesa FROM dbo.mpesa_details WHERE idvouchermpesa=@id", new { id }, cancellationToken: ct)) is null)
            return null;
        // Desktop FindCustomer/FindContact comparisons, but never arbitrarily choose TOP 1 from ambiguous matches.
        return (await c.QueryAsync<MpesaMatchCandidate>(new CommandDefinition("""
            SELECT c.account AS Account,c.name AS Name,c.contact1 AS Contact,e.estate AS EstateName,ISNULL(c.gate_house_no,'') AS HouseNo,
                c.status AS Status,c.charges AS Charges,CAST(NULL AS int) AS [Year],CAST(NULL AS decimal(15,2)) AS Balance,
                CASE WHEN NULLIF(LTRIM(RTRIM(m.customer_name)),'') IS NOT NULL AND c.mpesaname=LTRIM(RTRIM(m.customer_name))
                    THEN 'Saved M-Pesa name' ELSE 'Phone number' END AS MatchReason
            FROM dbo.mpesa_details m
            JOIN dbo.customer c ON
                (NULLIF(LTRIM(RTRIM(m.customer_name)),'') IS NOT NULL AND c.mpesaname=LTRIM(RTRIM(m.customer_name))) OR
                (NULLIF(LTRIM(RTRIM(m.tel)),'') IS NOT NULL AND (c.contact1=LTRIM(RTRIM(m.tel)) OR c.contact2=LTRIM(RTRIM(m.tel))))
            LEFT JOIN dbo.estate e ON e.id=c.estateid
            WHERE m.idvouchermpesa=@id AND ISNULL(m.status,0)<>1
            ORDER BY c.name,c.account
            """, new { id }, cancellationToken: ct))).AsList();
    }

    /// <summary>
    /// Posts the whole M-Pesa amount to one month, links it (mpesa_billing_payment), marks the M-Pesa row matched and queues the
    /// receipt. Shared by manual matching and M24 automatic matching; the caller holds the billing lock and has checked the row.
    /// </summary>
    private async Task<RegularPaymentView> PostMatch(SqlConnection c, DbTransaction tx, int id, string transactionNumber, decimal amount, string account,
        DateTime date, int year, int month, Actor actor, bool automatic, CancellationToken ct)
    {
        var payment = await ReceivePaymentInTransaction(c, tx,
            new RegularPaymentInput(account, date, amount, "M-Pesa", null, transactionNumber, automatic ? "Matched automatically" : "Matched M-Pesa receipt", year, month),
            actor, ct, automatic);
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.mpesa_billing_payment(mpesaid,paymentid) VALUES(@id,@paymentId);
            UPDATE dbo.mpesa_details SET status=1 WHERE idvouchermpesa=@id;
            """, new { id, paymentId = payment.Id }, tx, cancellationToken: ct));
        return payment with { Receipt = await EnqueueReceipt(c, tx, id, payment, automatic, ct) };
    }

    public async Task<RegularPaymentView?> MatchMpesa(int id, MpesaMatchInput input, Actor actor, CancellationToken ct)
    {
        if (input is null) throw new ArgumentException("Matching details are required.");
        await using var c = await Open(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await BillingLock.Take(c, tx, ct);
        var source = await c.QuerySingleOrDefaultAsync<MpesaSource>(new CommandDefinition("""
            SELECT transaction_number AS TransactionNumber,amount AS Amount,status AS Status,entry_date AS EntryDate
            FROM dbo.mpesa_details WITH (UPDLOCK,HOLDLOCK) WHERE idvouchermpesa=@id
            """, new { id }, tx, cancellationToken: ct));
        if (source is null) return null;
        if (source.Status == 1) throw new ConcurrencyConflictException("This receipt has already been matched. Refresh the M-Pesa list.");
        if (source.Amount != input.ExpectedAmount || !string.Equals(source.TransactionNumber, input.ExpectedTransactionNumber, StringComparison.Ordinal))
            throw new ConcurrencyConflictException("This receipt changed since you opened it. Refresh the M-Pesa list.");
        if (source.Amount is null) throw new ArgumentException("This receipt has no amount. Ask an administrator to check the source message.");
        var revision = await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT ISNULL(MAX(paymentid),0) FROM dbo.mpesa_billing_payment WHERE mpesaid=@id", new { id }, tx, cancellationToken: ct));
        if (revision != input.ExpectedMatchRevision)
            throw new ConcurrencyConflictException("This receipt's matching history changed. Refresh the M-Pesa list before matching it again.");
        if (await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.mpesa_billing_payment m
            WHERE m.mpesaid=@id AND NOT EXISTS (SELECT 1 FROM dbo.regular_payment_reversal r WHERE r.paymentid=m.paymentid)
            """, new { id }, tx, cancellationToken: ct)) > 0)
            throw new ConcurrencyConflictException("This receipt already has a billing payment. Refresh and check its history.");
        var payment = await PostMatch(c, tx, id, source.TransactionNumber, source.Amount.Value, input.Account, input.Date, input.Year, input.Month, actor, false, ct);
        await Audit(c, tx, clock, actor, "MpesaPaymentMatched", "MpesaPayment", id,
            new { paymentId = payment.Id, payment.Number, payment.Account, payment.Year, payment.Month, payment.Date, payment.Amount, source.TransactionNumber, source.EntryDate }, ct);
        await tx.CommitAsync(ct);
        return payment;
    }
}

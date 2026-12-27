using System.Data.Common;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// M24: queues payment receipts and Buy Goods thank-yous in dbo.payment_receipt_queue, inside the caller's transaction, so a
/// rolled-back match queues nothing. One row per M-Pesa payment (unique mpesaid): a payment never gets two messages.
/// The message is rendered when queued (balance after the payment); ReceiptQueue sends it in the background.
/// </summary>
internal static class ReceiptSql
{
    private sealed record Company(bool SendPaymentReceipt, bool ManualMatchReceipt, bool AutoMatch, string Name, string Tel);
    private sealed record Payment(string TransactionNumber, string? Tel, string? Name, decimal? Amount);
    private sealed record Payer(int Id, string Account, string Name, string? Contact1, bool SmsAllowed, string? SystemAccountNo);

    private static Task<Company?> ReadCompany(SqlConnection c, DbTransaction tx, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<Company>(new CommandDefinition("""
            SELECT TOP (1) ISNULL(SendPaymentReceipt,0) AS SendPaymentReceipt, ManualMatchReceipt, AutoMatch, ISNULL(name,'') AS Name, ISNULL(contact,'') AS Tel
            FROM dbo.company_details ORDER BY idcompany
            """, transaction: tx, cancellationToken: ct));

    private static async Task<bool> IsPaybill(SqlConnection c, DbTransaction tx, CancellationToken ct) =>
        await c.ExecuteScalarAsync<bool?>(new CommandDefinition("SELECT TOP (1) IsPaybill FROM dbo.tblMpesaApiAuth ORDER BY Id", transaction: tx, cancellationToken: ct)) ?? true;

    private static Task<Payment?> ReadPayment(SqlConnection c, DbTransaction tx, int mpesaId, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<Payment>(new CommandDefinition("""
            SELECT transaction_number AS TransactionNumber, NULLIF(LTRIM(RTRIM(tel)),'') AS Tel, NULLIF(LTRIM(RTRIM(customer_name)),'') AS Name, amount AS Amount
            FROM dbo.mpesa_details WHERE idvouchermpesa = @mpesaId
            """, new { mpesaId }, tx, cancellationToken: ct));

    /// <summary>Settings refusal when a receipt switch is turned on without the template.</summary>
    public static readonly string MissingTemplate = $"Create an SMS template titled {MessageTemplateRules.PaymentReceiptTitle} in Messages › Message templates first.";

    /// <summary>True when the PAYMENT RECEIPT SMS template exists and has text (required to turn either receipt switch on).</summary>
    public static async Task<bool> HasReceiptTemplate(SqlConnection c, DbTransaction tx, CancellationToken ct) =>
        !string.IsNullOrWhiteSpace(await Template(c, tx, MessageTemplateRules.PaymentReceiptTitle, ct));

    private static Task<string?> Template(SqlConnection c, DbTransaction tx, string title, CancellationToken ct) =>
        c.QueryFirstOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT TOP (1) template FROM dbo.TblSms WHERE templatetype='Sms' AND UPPER(LTRIM(RTRIM(messagetitle)))=@title ORDER BY id",
            new { title = StoreSql.Ansi(title, 55) }, tx, cancellationToken: ct));

    /// <summary>The 2547… form the SMS API takes, or null when the number is not a Kenyan mobile.</summary>
    private static string? Mobile(string? tel)
    {
        try { return string.IsNullOrWhiteSpace(tel) ? null : SettingsRules.KenyanMobile(tel); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// Receipt for a matched payment when its switch is on: "Send receipts for automatic matches" (SendPaymentReceipt) for automatic
    /// matching, "Send receipts when matching by hand" (ManualMatchReceipt) for a manual match or Match several. Paybill: the matched
    /// customer's tel number. Buy Goods: the paying number when it is a real mobile, else the customer's. Refusals (SMS not allowed, no
    /// template, no mobile) are queued as skipped and logged. Returns what happened, for the screen; null when the switch is off.
    /// </summary>
    public static async Task<ReceiptNotice?> EnqueueReceipt(SqlConnection c, DbTransaction tx, TimeProvider clock, int mpesaId, RegularPaymentView paid,
        bool automatic, CancellationToken ct)
    {
        var company = await ReadCompany(c, tx, ct);
        if (company is null || !(automatic ? company.SendPaymentReceipt : company.ManualMatchReceipt)) return null;
        var payment = await ReadPayment(c, tx, mpesaId, ct);
        var customer = await c.QuerySingleOrDefaultAsync<Payer>(new CommandDefinition("""
            SELECT idcustomer AS Id, account AS Account, ISNULL(name,'') AS Name, contact1 AS Contact1, ISNULL(smsallowed,0) AS SmsAllowed, SystemAccountNo
            FROM dbo.customer WHERE account = @account
            """, new { account = StoreSql.Ansi(paid.Account, 45) }, tx, cancellationToken: ct));
        if (payment is null || customer is null) return null;

        // A simulated payment saved for real (M26) sends its receipt to the number the tester entered, never to the customer.
        var mobile = await SimulatedSmsTo(c, tx, payment.TransactionNumber, ct)
            ?? (await IsPaybill(c, tx, ct) ? null : Mobile(PaymentIntakeRules.RealPhone(payment.Tel))) ?? Mobile(customer.Contact1);
        string? skip = null, message = "";
        if (!customer.SmsAllowed) skip = "SMS is not allowed for this customer.";
        else if (await Template(c, tx, MessageTemplateRules.PaymentReceiptTitle, ct) is not { } template || string.IsNullOrWhiteSpace(template))
            skip = $"Create an SMS template titled {MessageTemplateRules.PaymentReceiptTitle}.";
        else if (mobile is null) skip = "No valid mobile number.";
        else
        {
            var today = BusinessTime.Today(clock.GetUtcNow());
            var rowId = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT TOP (1) idbalance FROM dbo.balance WHERE account = @account AND [year] = @year ORDER BY idbalance",
                new { account = StoreSql.Ansi(customer.Account, 45), year = today.Year }, tx, cancellationToken: ct));
            decimal? balance = rowId is { } id ? (await SqlBillingStore.ReminderSources(c, tx, [id], today, ct)).FirstOrDefault()?.Balance : null;
            message = SmsReminderRules.Render(template, customer.Name, balance, company.Name, company.Tel, paid.Amount, new DateTime(paid.Year, paid.Month, 1),
                customer.SystemAccountNo, await StoreSql.Paybill(c, tx, ct), payment.TransactionNumber);
            skip = SmsReminderRules.Measure(message).Error;
        }

        if (!await Insert(c, tx, clock, mpesaId, payment.TransactionNumber, customer.Account, customer.Id, mobile, message, "receipt", skip is null ? "pending" : "skipped", skip, ct))
            return new(false, null, "A receipt was already sent for this payment.");
        if (skip is not null)
        {
            await AutomationLogSql.Write(c, tx, new(AutomationKinds.Receipt, "skipped", customer.Id, customer.Account, mobile ?? customer.Contact1, payment.TransactionNumber, skip, null), clock, ct);
            return new(false, null, skip);
        }
        return new(true, PaymentIntakeRules.RealPhone(mobile) ?? mobile, null);
    }

    /// <summary>
    /// Thank-you for a Buy Goods payment left unmatched, to the paying number, when "Send payment receipt" is on and a PAYMENT RECEIVED
    /// template exists (otherwise nothing). <paramref name="onlyWhenAutoMatchOff"/>: intake calls it only for payments auto matching will not try.
    /// </summary>
    public static async Task EnqueueThanks(SqlConnection c, DbTransaction tx, TimeProvider clock, int mpesaId, bool onlyWhenAutoMatchOff, CancellationToken ct)
    {
        var company = await ReadCompany(c, tx, ct);
        if (company is not { SendPaymentReceipt: true } || (onlyWhenAutoMatchOff && company.AutoMatch) || await IsPaybill(c, tx, ct)) return;
        if (await ReadPayment(c, tx, mpesaId, ct) is not { } payment) return;
        if ((await SimulatedSmsTo(c, tx, payment.TransactionNumber, ct) ?? Mobile(PaymentIntakeRules.RealPhone(payment.Tel))) is not { } mobile) return;
        if (await Template(c, tx, MessageTemplateRules.PaymentReceivedTitle, ct) is not { } template || string.IsNullOrWhiteSpace(template)) return;
        var message = SmsReminderRules.Render(template, payment.Name ?? "", null, company.Name, company.Tel, payment.Amount, BusinessTime.Today(clock.GetUtcNow()),
            null, await StoreSql.Paybill(c, tx, ct), payment.TransactionNumber);
        if (SmsReminderRules.Measure(message).Error is { } error)
        {
            if (await Insert(c, tx, clock, mpesaId, payment.TransactionNumber, null, null, mobile, message, "thanks", "skipped", error, ct))
                await AutomationLogSql.Write(c, tx, new(AutomationKinds.Receipt, "skipped", null, null, mobile, payment.TransactionNumber, error, null), clock, ct);
            return;
        }
        await Insert(c, tx, clock, mpesaId, payment.TransactionNumber, null, null, mobile, message, "thanks", "pending", null, ct);
    }

    /// <summary>The tester's number for a simulated payment saved for real (dbo.simulated_payment), else null.</summary>
    private static Task<string?> SimulatedSmsTo(SqlConnection c, DbTransaction tx, string? code, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(code) || !code.Trim().StartsWith("SIM", StringComparison.Ordinal) ? Task.FromResult<string?>(null)
            : c.ExecuteScalarAsync<string?>(new CommandDefinition("SELECT smsphone FROM dbo.simulated_payment WHERE transactionid = @code",
                new { code = StoreSql.Ansi(code.Trim(), 30) }, tx, cancellationToken: ct));

    private static async Task<bool> Insert(SqlConnection c, DbTransaction tx, TimeProvider clock, int mpesaId, string code, string? account, int? customerId,
        string? phone, string message, string kind, string status, string? error, CancellationToken ct) =>
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.payment_receipt_queue(mpesaid, transactionid, account, customerid, phone, message, kind, status, createdutc, error)
            SELECT @mpesaId, @code, @account, @customerId, @phone, @message, @kind, @status, @now, @error
            WHERE NOT EXISTS (SELECT 1 FROM dbo.payment_receipt_queue WITH (UPDLOCK, HOLDLOCK) WHERE mpesaid = @mpesaId)
            """, new
        {
            mpesaId, code = StoreSql.Ansi(code.Length > 50 ? code[..50] : code, 50), account = StoreSql.Ansi(account, 45), customerId,
            phone = StoreSql.Ansi(phone, 15), message = message.Length > 320 ? message[..320] : message, kind = StoreSql.Ansi(kind, 10),
            status = StoreSql.Ansi(status, 10), now = clock.GetUtcNow().UtcDateTime, error = error is { Length: > 400 } ? error[..400] : error
        }, tx, cancellationToken: ct)) == 1;
}

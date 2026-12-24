using CristoreServicesManagement.Application;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Domain;
using Dapper;
using static CristoreServicesManagement.Infrastructure.SqlServer.StoreSql;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>M21 "Send account number": one customer, the ACCOUNT NUMBER template, the configured SMS API. Every outcome is logged.</summary>
public sealed partial class SqlAutomationStore
{
    private sealed record SmsCustomer(int Id, string Account, string Name, string? Contact, bool SmsAllowed, string? SystemAccountNo);
    private sealed record SmsCompany(string Name, string Tel, bool AppMode);

    public async Task<AccountNumberSmsResult?> SendAccountNumber(int customerId, Actor actor, CancellationToken ct)
    {
        await using var c = await Open(ct);
        var customer = await c.QuerySingleOrDefaultAsync<SmsCustomer>(new CommandDefinition("""
            SELECT idcustomer AS Id,account AS Account,ISNULL(name,'') AS Name,contact1 AS Contact,ISNULL(smsallowed,0) AS SmsAllowed,SystemAccountNo
            FROM dbo.customer WHERE idcustomer=@customerId
            """, new { customerId }, cancellationToken: ct));
        if (customer is null) return null;
        string? mobile = null;
        try { mobile = SettingsRules.KenyanMobile(customer.Contact); } catch (ArgumentException) { }

        async Task Refuse(string reason)
        {
            await AutomationLogSql.Write(c, null, new(AutomationKinds.AccountSms, "skipped", customer.Id, customer.Account, mobile ?? customer.Contact,
                MessageTemplateRules.AccountNumberTitle, reason, actor.Id), clock, ct);
            throw new ArgumentException(reason);
        }

        if (string.IsNullOrEmpty(customer.SystemAccountNo)) await Refuse("Assign system account numbers first.");
        if (!customer.SmsAllowed) await Refuse("SMS is not allowed for this customer.");
        if (mobile is null) await Refuse("The customer's tel number is not a valid Kenyan mobile.");
        var template = await c.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
            "SELECT TOP (1) template FROM dbo.TblSms WHERE templatetype='Sms' AND UPPER(LTRIM(RTRIM(messagetitle)))=@title ORDER BY id",
            new { title = Ansi(MessageTemplateRules.AccountNumberTitle, 55) }, cancellationToken: ct));
        if (string.IsNullOrWhiteSpace(template)) await Refuse($"Create an SMS template titled {MessageTemplateRules.AccountNumberTitle}.");
        var company = await c.QuerySingleOrDefaultAsync<SmsCompany>(new CommandDefinition(
            "SELECT TOP (1) ISNULL(name,'') AS Name,ISNULL(contact,'') AS Tel,UseSmsGatewayApp AS AppMode FROM dbo.company_details ORDER BY idcompany",
            cancellationToken: ct));
        if (company is null) await Refuse("Save company settings first.");
        if (company!.AppMode) await Refuse("Company settings select the mobile-app gateway. Account-number SMS uses the configured SMS API only.");
        var message = SmsReminderRules.Render(template!, customer.Name, null, company.Name, company.Tel, null, BusinessTime.Today(clock.GetUtcNow()),
            customer.SystemAccountNo, await Paybill(c, null, ct));
        if (SmsReminderRules.Measure(message).Error is { } error) await Refuse(error);
        var config = await sender.Configuration(ct);
        if (config.Error is not null) await Refuse(config.Error);

        SmsApiResult result;
        try { result = await sender.Send(mobile!, message, config.Version, ct); }
        catch (ArgumentException e)
        {
            await AutomationLogSql.Write(c, null, new(AutomationKinds.AccountSms, "failed", customer.Id, customer.Account, mobile,
                MessageTemplateRules.AccountNumberTitle, e.Message, actor.Id), clock, ct);
            throw;
        }
        var sent = result.State == "Accepted";
        var description = sent ? "Accepted by the SMS API; delivery is not confirmed."
            : result.State == "Unknown" ? $"Delivery unknown: {result.Description} The SMS may have been sent; check before sending again."
            : $"Not sent ({result.State}): {result.Description}";
        await AutomationLogSql.Write(c, null, new(AutomationKinds.AccountSms, sent ? "done" : "failed", customer.Id, customer.Account, mobile,
            MessageTemplateRules.AccountNumberTitle, $"{customer.SystemAccountNo}: {description}", actor.Id), clock, ct);
        return new(sent, mobile, message, description);
    }
}

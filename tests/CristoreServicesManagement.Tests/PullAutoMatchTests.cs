using System.Net.Http.Json;
using CristoreServicesManagement.Api.Payments;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace CristoreServicesManagement.Tests;

// Pull with auto matching on: pull is there to catch payments the callback missed. A payment already applied (by the callback's
// auto match or by hand) must never be applied again when pull returns it, and pulled numbers are saved in 07 form.
[Collection("Internal tenant SQL")]
public sealed class PullAutoMatchTests(IsolatedTenantDatabases databases)
{
    private static string Item(string code, string msisdn, string bill, string amount = "1500") =>
        $$"""{"transactionId":"{{code}}","trxDate":"2032-03-15T09:30:00","msisdn":"{{msisdn}}","sender":"MPESA","transactiontype":"c2b-pay-bill-debit","billreference":"{{bill}}","amount":"{{amount}}","organizationname":"X"}""";

    private async Task<(AutoMatchTests.S S, PaymentPullTests.Safaricom Gateway)> Start()
    {
        var gateway = new PaymentPullTests.Safaricom();
        var s = await AutoMatchTests.Start(databases, mpesa: gateway);
        var protector = new DesktopSecretProtector(TenantApiHost.SyntheticCipherKey, TenantApiHost.SyntheticCipherIv);
        await using var db = new SqlConnection(s.Tenant);
        await db.ExecuteAsync("UPDATE dbo.tblMpesaApiAuth SET [Key]=@key, Secret=@secret, PullEnabled=1",
            new { key = protector.Protect("synthetic-consumer-key"), secret = protector.Protect("synthetic-consumer-secret") });
        return (s, gateway);
    }

    private static Task<int> Pull(AutoMatchTests.S s) => s.Host.Services.GetRequiredService<PaymentPull>().RunTenant(s.TenantId, CancellationToken.None);

    private sealed record Applied(int MpesaRows, int Links, int Payments, string? Tel);

    private static async Task<Applied> Count(string tenant, string code)
    {
        await using var db = new SqlConnection(tenant);
        return await db.QuerySingleAsync<Applied>("""
            SELECT (SELECT COUNT(*) FROM dbo.mpesa_details WHERE transaction_number=@code) AS MpesaRows,
                   (SELECT COUNT(*) FROM dbo.mpesa_billing_payment b JOIN dbo.mpesa_details m ON m.idvouchermpesa=b.mpesaid WHERE m.transaction_number=@code) AS Links,
                   (SELECT COUNT(*) FROM dbo.paidtoday WHERE transactionno=@code) AS Payments,
                   (SELECT TOP (1) tel FROM dbo.mpesa_details WHERE transaction_number=@code) AS Tel
            """, new { code });
    }

    [InternalSqlFact]
    public async Task PaymentAutoMatchedFromTheCallbackIsNotAppliedAgainByPull()
    {
        var (s, gateway) = await Start();
        await using var _ = s;
        var code = AutoMatchTests.Code();
        await s.Pay(AutoMatchTests.Body(code, s.SysNo, AutoMatchTests.Msisdn(s.Phone), time: "20320315093000"));
        await s.Drain();
        Assert.Equal(new Applied(1, 1, 1, s.Phone), await Count(s.Tenant, code));

        gateway.Items = Item(code, "+254" + s.Phone[1..], s.SysNo);
        Assert.Equal(1, await Pull(s));
        await s.Drain();

        Assert.Equal(new Applied(1, 1, 1, s.Phone), await Count(s.Tenant, code));
        await using var db = new SqlConnection(s.Tenant);
        Assert.Equal("duplicate", await db.ExecuteScalarAsync<string>("SELECT status FROM dbo.payment_inbox WHERE source='pull' AND transactionid=@code", new { code }));
    }

    [InternalSqlFact]
    public async Task PullCatchesAMissedPaymentAndAppliesItOnce()
    {
        var (s, gateway) = await Start();
        await using var _ = s;
        var code = AutoMatchTests.Code();
        gateway.Items = Item(code, "+254" + s.Phone[1..], s.SysNo);

        Assert.Equal(1, await Pull(s));
        await s.Drain();
        Assert.Equal(new Applied(1, 1, 1, s.Phone), await Count(s.Tenant, code));
        Assert.Equal(2, (await AutoMatchTests.Result(s.Tenant, code)).Month);

        // The next pull window still contains it, and a late callback copy arrives too.
        Assert.Equal(0, await Pull(s));
        await s.Pay(AutoMatchTests.Body(code, s.SysNo, AutoMatchTests.Msisdn(s.Phone), time: "20320315093000"));
        await s.Drain();
        Assert.Equal(new Applied(1, 1, 1, s.Phone), await Count(s.Tenant, code));
    }

    [InternalSqlFact]
    public async Task PaymentRecordedByHandIsNotAppliedAgainByPull()
    {
        var (s, gateway) = await Start();
        await using var _ = s;
        var code = AutoMatchTests.Code();
        await M12.Read<RegularPaymentView>(await s.Client.PostAsJsonAsync("/api/billing/payments",
            new RegularPaymentInput(s.Account, new DateTime(2032, 3, 15), 1500, "M-Pesa", null, code, null, 2032, 2)), System.Net.HttpStatusCode.Created);

        gateway.Items = Item(code, "254" + s.Phone[1..], s.SysNo);
        Assert.Equal(1, await Pull(s));
        await s.Drain();

        Assert.Equal(new Applied(1, 0, 1, s.Phone), await Count(s.Tenant, code));
        Assert.Equal(("skipped", "This transaction number is already recorded."), await AutoMatchTests.LastLog(s.Tenant));
    }
}

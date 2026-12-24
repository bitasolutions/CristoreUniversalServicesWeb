using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M24: API payments that belong to exactly one customer are posted to the first unpaid month of the current year.
[Collection("Internal tenant SQL")]
public sealed class AutoMatchTests(IsolatedTenantDatabases databases)
{
    [InternalSqlFact]
    public async Task MigrationAddsAutoMatchObjects()
    {
        await using var db = new SqlConnection(databases.TenantA);
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.company_details','AutoMatch')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.payment_inbox','matchstate')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.payment_inbox','matchedutc')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT OBJECT_ID('dbo.payment_receipt_queue','U')"));
    }

    [InternalSqlFact]
    public async Task AutoMatchSettingRoundTrips()
    {
        await M22.Clear(databases.TenantA);
        await using (var db = new SqlConnection(databases.TenantA))
            await db.ExecuteAsync("DELETE dbo.tblMpesaApiAuth; INSERT dbo.tblMpesaApiAuth(Shortcode, HoCode) VALUES('600100', '500100'); UPDATE dbo.company_details SET AutoMatch=0;");
        var (host, client) = await M12.SignIn(databases);
        await using (host) using (client)
        {
            var before = await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"));
            Assert.False(before.AutoMatch);
            var on = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links",
                new PaymentLinkSettingsUpdate(before.Version, true, null, false, null, null, null, AutoMatch: true)));
            Assert.True(on.AutoMatch);
            Assert.NotEqual(before.Version, on.Version);
            Assert.True((await M12.Read<PaymentLinkSettingsView>(await client.GetAsync("/api/settings/payment-links"))).AutoMatch);
            // An older browser copy without the field keeps the stored value.
            var kept = await M12.Read<PaymentLinkSettingsView>(await client.PutAsJsonAsync("/api/settings/payment-links",
                new PaymentLinkSettingsUpdate(on.Version, true, null, false, null, null, null)));
            Assert.True(kept.AutoMatch);
        }
    }
}

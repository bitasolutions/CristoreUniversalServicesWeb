using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M09: desktop ProcessedMpesa / MpesaFullMessages port; server filters and paging, Excel export, delete of unmatched payments only (owner).
[Collection("Internal tenant SQL")]
public sealed class MpesaTests(IsolatedTenantDatabases databases)
{
    private static int paymentDaySequence;
    private async Task<(TenantApiHost Host, HttpClient Client, InternalUser User)> Login(string role)
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed(role);
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client, user);
    }

    /// <summary>Synthetic payments on a far-future day of their own, so tests do not see each other's rows.</summary>
    private static async Task<(DateTime Day, string Prefix)> SeedPayments(SqlConnection db)
    {
        // Each call owns two days. Random days occasionally overlapped another test's next-day receipt (+99).
        var day = new DateTime(2031, 1, 1).AddDays(Interlocked.Increment(ref paymentDaySequence) * 3);
        var prefix = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await db.ExecuteAsync("""
            INSERT dbo.mpesa_details(transaction_number,customer_name,entry_date,amount,transaction_date,transaction_time,full_message,status,tel)
            VALUES(@a,'JANE SYNTHETIC',@day,1500.00,' 1/1/31','7:35 AM','synthetic message A',1,'0711000001'),
                  (@b,'JOHN SYNTHETIC',@day,250.50,' 1/1/31','8:00 AM','synthetic message B',0,'0711000002'),
                  (@c,'MARY SYNTHETIC',@next,99.00,' 2/1/31','9:10 AM','synthetic message C',0,'0711000003')
            """, new { a = prefix + "A", b = prefix + "B", c = prefix + "C", day, next = day.AddDays(1) });
        return (day, prefix);
    }

    [InternalSqlFact]
    public async Task PaymentsAreFilteredPagedTotalledAndExported()
    {
        var (host, client, _) = await Login("admin"); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var (day, prefix) = await SeedPayments(db);
        string Q(DateTime from, DateTime to, string extra = "") => $"from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}{extra}";

        var page = (await client.GetFromJsonAsync<MpesaPaymentPage>($"/api/mpesa/payments?{Q(day, day)}"))!;
        Assert.Equal((2, 1750.50m), (page.Total, page.TotalAmount));
        Assert.Equal([prefix + "B", prefix + "A"], page.Items.Select(i => i.TransactionNumber)); // newest id first within the day
        Assert.True(page.Items.Single(i => i.TransactionNumber == prefix + "A").Matched);

        page = (await client.GetFromJsonAsync<MpesaPaymentPage>($"/api/mpesa/payments?{Q(day, day.AddDays(1), "&unmatched=true")}"))!;
        Assert.Equal([prefix + "C", prefix + "B"], page.Items.Select(i => i.TransactionNumber));
        page = (await client.GetFromJsonAsync<MpesaPaymentPage>($"/api/mpesa/payments?{Q(day, day.AddDays(1), "&search=mary")}"))!;
        Assert.Equal(prefix + "C", page.Items.Single().TransactionNumber);
        page = (await client.GetFromJsonAsync<MpesaPaymentPage>($"/api/mpesa/payments?{Q(day, day.AddDays(1), "&skip=1&take=1")}"))!;
        Assert.Equal((3, 1), (page.Total, page.Items.Count));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/mpesa/payments?{Q(day.AddDays(1), day)}")).StatusCode);

        var export = await client.GetAsync($"/api/mpesa/payments/export?{Q(day, day.AddDays(1))}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType!.MediaType);
        using var zip = new ZipArchive(await export.Content.ReadAsStreamAsync());
        using var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = await sheet.ReadToEndAsync();
        foreach (var expected in new[] { prefix + "A", prefix + "B", prefix + "C", "Unmatched", "Matched", ">1500.00<", "Account typed", "Source", ">SMS<" }) Assert.Contains(expected, xml);
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
    }

    [InternalSqlFact]
    public async Task OnlyUnmatchedPaymentsCanBeDeletedWithAReason()
    {
        var (host, client, user) = await Login("admin"); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var (_, prefix) = await SeedPayments(db);
        var ids = (await db.QueryAsync<(int Id, string Trx)>("SELECT idvouchermpesa, transaction_number FROM dbo.mpesa_details WHERE transaction_number LIKE @p", new { p = prefix + "%" }))
            .ToDictionary(r => r.Trx[^1], r => r.Id);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/mpesa/payments/{ids['B']}/delete", new MpesaDeleteRequest("  "))).StatusCode);
        var matched = await client.PostAsJsonAsync($"/api/mpesa/payments/{ids['A']}/delete", new MpesaDeleteRequest("wrong customer"));
        Assert.Equal(HttpStatusCode.BadRequest, matched.StatusCode);
        Assert.Contains("matched", await matched.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/mpesa/payments/999999999/delete", new MpesaDeleteRequest("x"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/api/mpesa/payments/{ids['B']}/delete", new MpesaDeleteRequest(" Duplicate SMS "))).StatusCode);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.mpesa_details WHERE idvouchermpesa=@id", new { id = ids['B'] }));
        var moved = await db.QuerySingleAsync<(string Trx, decimal Amount, string Message, string By, int OldId, int Status)>(
            "SELECT transaction_number, amount, CONVERT(varchar(max),full_message), DeletedBy, DeletedIdvoucherMpesa, status FROM dbo.mpesa_details_deleted WHERE transaction_number=@t", new { t = prefix + "B" });
        Assert.Equal((prefix + "B", 250.50m, "synthetic message B", user.Username, ids['B'], 0), moved);
        var audit = await db.QuerySingleAsync<string>("SELECT Details FROM app.AuditEvents WHERE Action=N'MpesaPaymentDeleted' AND EntityId=@id", new { id = ids['B'] });
        Assert.Contains("Duplicate SMS", audit);

        // A transaction already recorded as deleted (unique in mpesa_details_deleted) is refused, not half-moved.
        await db.ExecuteAsync("INSERT dbo.mpesa_details_deleted(transaction_number) VALUES(@t)", new { t = prefix + "C" });
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/mpesa/payments/{ids['C']}/delete", new MpesaDeleteRequest("again"))).StatusCode);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.mpesa_details WHERE idvouchermpesa=@id", new { id = ids['C'] }));
    }

    [InternalSqlFact]
    public async Task RawMessagesFilterByDayAndText()
    {
        var (host, client, _) = await Login("admin"); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        var day = new DateTime(2032, 1, 1).AddDays(Random.Shared.Next(0, 3000));
        var tag = Guid.NewGuid().ToString("N")[..10];
        await db.ExecuteAsync("INSERT dbo.mpesa_message([date],message,used) VALUES(@a,@m1,1),(@b,@m2,0),(@c,@m3,4294967296)",
            new { a = day.AddHours(8), b = day.AddHours(23).AddMinutes(59), c = day.AddDays(1), m1 = $"{tag} Confirmed Ksh1,500", m2 = $"{tag} second", m3 = $"{tag} next day" });
        var page = (await client.GetFromJsonAsync<MpesaMessagePage>($"/api/mpesa/messages?day={day:yyyy-MM-dd}"))!;
        Assert.Equal(2, page.Total); Assert.Equal($"{tag} second", page.Items[0].Message);
        page = (await client.GetFromJsonAsync<MpesaMessagePage>($"/api/mpesa/messages?search={tag}"))!;
        Assert.Equal(3, page.Total);
        Assert.Equal(4294967296L, page.Items.Single(m => m.Message == $"{tag} next day").Used);
        page = (await client.GetFromJsonAsync<MpesaMessagePage>($"/api/mpesa/messages?search={tag}%20confirmed&day={day:yyyy-MM-dd}"))!;
        Assert.Equal(1L, page.Items.Single().Used);
    }

    [InternalSqlFact]
    public async Task RawMessagesSupportLegacyIntFlagsAndUnicodeTextWithoutSchemaUpgrades()
    {
        // Reproduce KijaniWaste's observed column types in a fresh disposable fixture, never in the deployed database.
        await using var variant = new IsolatedTenantDatabases();
        await variant.InitializeAsync();
        await using var db = new SqlConnection(variant.TenantA);
        await db.ExecuteAsync("""
            ALTER TABLE dbo.mpesa_message ALTER COLUMN [date] datetime NULL;
            ALTER TABLE dbo.mpesa_message ALTER COLUMN message nvarchar(max) NULL;
            ALTER TABLE dbo.mpesa_message ALTER COLUMN used int NULL;
            INSERT dbo.mpesa_message([date],message,used) VALUES
              ('20260829 08:00:00',N'SYNTHETIC Ж message',1),
              ('20260829 09:00:00',N'SYNTHETIC null flag',NULL),
              ('20260830 10:00:00',N'SYNTHETIC next day',2147483647);
            """);
        var (host, client) = await M12.SignIn(variant, "mpesa.read"); await using var _h = host; using var _c = client;
        var page = await M12.Read<MpesaMessagePage>(await client.GetAsync("/api/mpesa/messages?day=2026-08-29&take=1"));
        Assert.Equal((2, 1), (page.Total, page.Items.Count));
        Assert.Null(page.Items.Single().Used);
        page = await M12.Read<MpesaMessagePage>(await client.GetAsync("/api/mpesa/messages?day=2026-08-29&skip=1&take=1"));
        Assert.Equal(("SYNTHETIC Ж message", 1L), (page.Items.Single().Message, page.Items.Single().Used));
        page = await M12.Read<MpesaMessagePage>(await client.GetAsync("/api/mpesa/messages?search=" + Uri.EscapeDataString("Ж")));
        Assert.Equal("SYNTHETIC Ж message", page.Items.Single().Message);
        page = await M12.Read<MpesaMessagePage>(await client.GetAsync("/api/mpesa/messages?day=2026-08-30"));
        Assert.Equal(2147483647L, page.Items.Single().Used);
        Assert.Equal("int", await db.ExecuteScalarAsync<string>("SELECT TYPE_NAME(system_type_id) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.mpesa_message') AND name='used'"));
    }

    [InternalSqlFact]
    public async Task ReadersCannotDeleteAndRuntimeCannotChangeReceiptAmounts()
    {
        var (host, client, user) = await Login(IsolatedTenantDatabases.NoPermissionRole); await using var _h = host; using var _c = client;
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/mpesa/payments")).StatusCode);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'mpesa.read')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/mpesa/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/mpesa/payments/1/delete", new MpesaDeleteRequest("x"))).StatusCode);

        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreMpesaProbe') IS NULL BEGIN CREATE USER CristoreMpesaProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreMpesaProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreMpesaProbe'");
        try
        {
            await db.ExecuteAsync("UPDATE dbo.mpesa_details SET status=status WHERE 1=0");
            Assert.Equal(230, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE dbo.mpesa_details SET amount=amount WHERE 1=0"))).Number);
            foreach (var sql in new[] { "DELETE dbo.mpesa_details_deleted WHERE 1=0", "DELETE dbo.mpesa_message WHERE 1=0", "UPDATE dbo.mpesa_billing_payment SET mpesaid=mpesaid WHERE 1=0", "DELETE dbo.mpesa_billing_payment WHERE 1=0" })
                Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql))).Number);
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }
}

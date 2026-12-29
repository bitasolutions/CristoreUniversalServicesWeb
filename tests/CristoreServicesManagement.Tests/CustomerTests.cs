using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CristoreServicesManagement.Application;
using CristoreServicesManagement.Application.Tenancy;
using CristoreServicesManagement.Contracts;
using CristoreServicesManagement.Infrastructure.SqlServer;
using CristoreServicesManagement.Infrastructure.SqlServer.Tenancy;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M04 customers: canonical dbo.customer port of desktop Customer/CustomerList/CustomerService, with create parity.
[Collection("Internal tenant SQL")]
public sealed class CustomerTests(IsolatedTenantDatabases databases)
{
    private static readonly int Year = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Nairobi")).Year;
    private static string Phone() => "07" + Random.Shared.Next(0, 100_000_000).ToString("D8");
    private static string Code() => Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();

    private static CustomerInput Input(int? estateId, string contact, string name = "jane doe", string category = "Cash", int period = 1,
        string month = "April", decimal opening = 0, DateTime? accountDate = null) =>
        new(name, "Jane M", contact, "", "Active", accountDate ?? new DateTime(Year, 6, 1), category, estateId, "b4", "Kiambu Rd", period, 300,
            new DateTime(Year, 6, 1), opening, true, false, month);

    private static CustomerInput AsInput(CustomerView v) => new(v.Name, v.MpesaName ?? "", v.Contact1, v.Contact2, v.Status, v.AccountDate, v.Category,
        v.EstateId, v.HouseNo, v.Road, v.PaymentPeriod ?? 0, v.Charges, v.PreviousPayDate, v.CurrentBalance, v.SmsAllowed, v.WhatsAppAllowed, v.FirstPaymentMonth);

    private async Task<(int Id, string Code)> Estate(int startNo = 18)
    {
        var code = Code();
        await using var db = new SqlConnection(databases.TenantA);
        var id = await db.QuerySingleAsync<int>("INSERT dbo.estate(estate_no,estate,start_no,charges) VALUES(@code,@name,@startNo,300); SELECT CONVERT(int,SCOPE_IDENTITY());",
            new { code, name = "CUSTOMER ESTATE " + code, startNo });
        return (id, code);
    }

    private async Task<(TenantApiHost Host, HttpClient Client)> Admin()
    {
        var host = new TenantApiHost(databases);
        var user = await host.Seed("admin");
        var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        return (host, client);
    }

    private static async Task<string> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("detail", out var d) ? d.GetString() ?? "" : "";

    [InternalSqlFact]
    public async Task CashMonthlyCreateWritesCustomerNumberingOpeningLineAndBalanceRowLikeDesktop()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate(18);
        await using var db = new SqlConnection(databases.TenantA);
        var nextBefore = await db.QuerySingleAsync<long>("SELECT customer_acc FROM dbo.system_code");
        var defaults = (await client.GetFromJsonAsync<CustomerDefaults>("/api/customers/defaults"))!;
        Assert.Equal("CA" + nextBefore, defaults.NextAccount);

        // M33: April is before the June account date, so this year is chosen explicitly (the default would be next year).
        var response = await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone(), name: "  jane doe ", opening: 1500.50m) with { FirstPaymentYear = Year });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var customer = (await response.Content.ReadFromJsonAsync<CustomerView>())!;
        Assert.Equal("CA" + nextBefore, customer.Account);
        Assert.Equal("JANE DOE", customer.Name); Assert.Equal("B4", customer.HouseNo);
        Assert.Equal(estate.Code + "18", customer.HouseCode);
        Assert.Equal(1500.50m, customer.CurrentBalance); Assert.Equal("April", customer.FirstPaymentMonth);

        Assert.Equal(nextBefore + 1, await db.QuerySingleAsync<long>("SELECT customer_acc FROM dbo.system_code"));
        Assert.Equal(19, await db.QuerySingleAsync<int>("SELECT start_no FROM dbo.estate WHERE id=@Id", new { estate.Id }));
        var line = await db.QuerySingleAsync<(string Invoice, decimal Amount, decimal Paid, string Memo, string Comment, int BillYear, bool Opening)>(
            "SELECT invoice_no,amount,paid,memo,statementcomment,billyear,IsOpeningAcc FROM dbo.customer_statement WHERE cust_acc=@Account", customer);
        Assert.Equal(("OB/" + customer.Account, 1500.50m, 0m, "Opening Balance:FP April", Year, true), (line.Invoice, line.Amount, line.Paid, line.Memo, line.BillYear, line.Opening));
        Assert.StartsWith($"Account Opening: {Year}-06-01 ", line.Comment);
        // MonthlyBilling: FP April → March = charges × 3 (months before first payment settled); opening fields 0 as in the desktop.
        var balance = await db.QuerySingleAsync<(int Year, decimal Feb, decimal Mar, decimal Apr, decimal Opening, decimal Bf, decimal CBalance, decimal Charges, int EstateId)>(
            "SELECT [year],february,march,april,openingbalance,bf,cbalance,charges,estateid FROM dbo.balance WHERE account=@Account", customer);
        Assert.Equal((Year, 0m, 900m, 0m, 0m, 0m, 0m, 300m, estate.Id), balance);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Customer' AND EntityId=@Id AND Action=N'CustomerCreated'", customer));
    }

    [InternalSqlFact]
    public async Task CreditOrNonMonthlyCustomersGetOpeningLineButNoBalanceRow()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        await using var db = new SqlConnection(databases.TenantA);
        foreach (var input in new[] { Input(estate.Id, Phone(), category: "Credit"), Input(estate.Id, Phone(), period: 6), Input(estate.Id, Phone(), accountDate: new DateTime(Year, 1, 15)) })
        {
            var customer = (await (await client.PostAsJsonAsync("/api/customers", input)).Content.ReadFromJsonAsync<CustomerView>())!;
            Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@Account AND amount=0 AND IsOpeningAcc=1", customer));
            var expectedBalanceRows = input.Category == "Cash" && input.PaymentPeriod == 1 ? 1 : 0;
            Assert.Equal(expectedBalanceRows, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE account=@Account", customer));
            if (expectedBalanceRows == 1) // January account date: no prepaid month entered.
                Assert.Equal(0m, await db.QuerySingleAsync<decimal>("SELECT january+february+march+april+may+june+july+august+september+october+november+december FROM dbo.balance WHERE account=@Account", customer));
        }
    }

    [InternalSqlFact]
    public async Task ValidationFollowsDesktopOrderAndColumnLimits()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var taken = Phone();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, taken))).StatusCode);
        var ok = Input(estate.Id, Phone());
        var cases = new (CustomerInput Input, string Message)[]
        {
            (ok with { Name = " ", MpesaName = "" }, "Name is required."),
            (ok with { MpesaName = " " }, "M-Pesa name is required."),
            (ok with { Contact1 = "" }, "Tel number is required."),
            (ok with { PaymentPeriod = 2 }, "Payment type is not selected."),
            (ok with { Status = "Closed" }, "Customer status is not selected."),
            (ok with { Category = "Invoice" }, "Customer type is not selected."),
            (ok with { FirstPaymentMonth = "Smarch" }, "first payment month is not selected."),
            (ok with { Contact1 = "07123456789" }, "Tel number must be 10 digits starting with 0, for example 0712345678."),
            (ok with { Contact1 = taken }, $"Tel number {taken} is already used"),
            (ok with { EstateId = null }, "Select an estate."),
            (ok with { EstateId = 2147483000 }, "selected estate is not available"),
            (ok with { Charges = -1 }, "Charges must be more than zero"),
            (ok with { Charges = 0 }, "Charges must be more than zero"),
            (ok with { OpeningBalance = 1.234m }, "Opening balance must have at most two decimal places."),
        };
        foreach (var (input, message) in cases)
        {
            var response = await client.PostAsJsonAsync("/api/customers", input);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(message, await Detail(response));
        }
    }

    [InternalSqlFact]
    public async Task EditKeepsHouseCodeAndOpeningBalanceMovesEstateNumberingAndRejectsStaleData()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var first = await Estate(5); var second = await Estate(240);
        var customer = (await (await client.PostAsJsonAsync("/api/customers", Input(first.Id, Phone(), opening: 75))).Content.ReadFromJsonAsync<CustomerView>())!;
        Assert.Equal(first.Code + "5", customer.HouseCode);

        // Desktop defect: every edit replaced the house code with the bare estate code and reset the first payment month.
        var original = AsInput(customer);
        var changes = original with { Name = "jane updated", Charges = 350, FirstPaymentMonth = "July", OpeningBalance = 99999 };
        var updated = (await (await client.PutAsJsonAsync($"/api/customers/{customer.Id}", new CustomerUpdate(original, changes))).Content.ReadFromJsonAsync<CustomerView>())!;
        Assert.Equal((customer.HouseCode, "JANE UPDATED", 350m, "July", 75m, customer.Account), (updated.HouseCode, updated.Name, updated.Charges, updated.FirstPaymentMonth, updated.CurrentBalance, updated.Account));

        // Moving estate assigns the new estate's next number (owner decision) and advances it.
        var moved = await client.PutAsJsonAsync($"/api/customers/{customer.Id}", new CustomerUpdate(AsInput(updated), AsInput(updated) with { EstateId = second.Id }));
        Assert.Equal(second.Code + "240", (await moved.Content.ReadFromJsonAsync<CustomerView>())!.HouseCode);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal((6, 241), await db.QuerySingleAsync<(int, int)>("SELECT (SELECT start_no FROM dbo.estate WHERE id=@a),(SELECT start_no FROM dbo.estate WHERE id=@b)", new { a = first.Id, b = second.Id }));

        var stale = await client.PutAsJsonAsync($"/api/customers/{customer.Id}", new CustomerUpdate(original, original with { Name = "stale" }));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("JANE UPDATED", await db.QuerySingleAsync<string>("SELECT name FROM dbo.customer WHERE idcustomer=@Id", customer));
        Assert.Equal(2, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM app.AuditEvents WHERE EntityType=N'Customer' AND EntityId=@Id AND Action=N'CustomerUpdated'", customer));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/customers/2147483000", new CustomerUpdate(original, original))).StatusCode);
    }

    [InternalSqlFact]
    public async Task LegacyRowsWithOldCategoryAndNullsCanBeEditedWithoutChangingThem()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        await using var db = new SqlConnection(databases.TenantA);
        var contact = Phone();
        var id = await db.QuerySingleAsync<int>("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,previouspaydate,mpesaname,estateid)
            VALUES(@account,'LEGACY',@contact,'','Active','2022-03-01','Invoice',@house,'',NULL,300,NULL,NULL,@estate); SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { account = "LG" + Code(), contact, house = estate.Code, estate = estate.Id });
        var legacy = (await client.GetFromJsonAsync<CustomerView>($"/api/customers/{id}"))!;
        Assert.Null(legacy.MpesaName); Assert.Null(legacy.PaymentPeriod); Assert.Equal("Invoice", legacy.Category);
        var original = AsInput(legacy);
        // Desktop also required an M-Pesa name and a payment type when saving.
        var response = await client.PutAsJsonAsync($"/api/customers/{id}", new CustomerUpdate(original, original with { MpesaName = "LEGACY M", PaymentPeriod = 1 }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<CustomerView>())!;
        Assert.Equal(("Invoice", estate.Code), (saved.Category, saved.HouseCode));
    }

    [InternalSqlFact]
    public async Task ListSearchesServerSideWithPagingStatusAndLiteralWildcards()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var marker = "zq" + Code().ToLowerInvariant();
        var ids = new List<int>();
        foreach (var status in new[] { "Active", "Active", "InActive" })
            ids.Add((await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone(), name: marker + " person") with { Status = status })).Content.ReadFromJsonAsync<CustomerView>())!.Id);
        var page = (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker.ToUpperInvariant()}&take=2"))!;
        Assert.Equal(3, page.Total); Assert.Equal(ids.Order().Take(2), page.Items.Select(i => i.Id)); // same estate and house no.: house code order
        Assert.Equal(new[] { ids.Max() }, (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker}&skip=2&take=2"))!.Items.Select(i => i.Id));
        Assert.Equal(1, (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker}&status=InActive"))!.Total);
        Assert.Equal(0, (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker[..2]}%25{marker[3..]}"))!.Total);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/customers?status=Closed")).StatusCode);
    }

    [InternalSqlFact]
    public async Task ListFiltersByEstateAndHouseNoAndSortsByHouseNoWithinEstate()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var first = await Estate(); var second = await Estate();
        async Task<int> Add(int estateId, string houseNo) =>
            (await (await client.PostAsJsonAsync("/api/customers", Input(estateId, Phone()) with { HouseNo = houseNo })).Content.ReadFromJsonAsync<CustomerView>())!.Id;
        var c = await Add(first.Id, "C7"); var blank = await Add(first.Id, ""); var a = await Add(first.Id, "A1"); var other = await Add(second.Id, "A1");
        var page = (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?estateId={first.Id}"))!;
        Assert.Equal(new[] { a, c, blank }, page.Items.Select(i => i.Id)); // house no. order, blanks last
        var house = (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?estateId={first.Id}&houseNo=a"))!;
        Assert.Equal(new[] { a }, house.Items.Select(i => i.Id)); // prefix match, other estate excluded
        Assert.DoesNotContain(other, house.Items.Select(i => i.Id));
    }

    [InternalSqlFact]
    public async Task GridSortingPagesTheWholeListAndEstateGroupingKeepsEstatesTogether()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var first = await Estate(); var second = await Estate();
        var marker = "sort" + Code();
        async Task<CustomerView> Add(int estateId, decimal charges, string suffix) =>
            (await (await client.PostAsJsonAsync("/api/customers", Input(estateId, Phone(), name: marker + suffix) with { Charges = charges })).Content.ReadFromJsonAsync<CustomerView>())!;
        var a = await Add(first.Id, 300, " C");
        var b = await Add(second.Id, 100, " A");
        var c = await Add(first.Id, 200, " B");
        var url = $"/api/customers?search={marker}&sort=charges&take=2";
        var page = (await client.GetFromJsonAsync<CustomerPage>(url))!;
        Assert.Equal(3, page.Total);
        Assert.Equal(new[] { b.Id, c.Id }, page.Items.Select(x => x.Id));
        Assert.Equal(new[] { a.Id }, (await client.GetFromJsonAsync<CustomerPage>(url + "&skip=2"))!.Items.Select(x => x.Id));
        Assert.Equal(new[] { a.Id, c.Id }, (await client.GetFromJsonAsync<CustomerPage>(url + "&descending=true"))!.Items.Select(x => x.Id));
        var grouped = (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker}&sort=charges&descending=true&groupByEstate=true&take=10"))!;
        Assert.Equal(3, (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker}&groupByEstate=true"))!.Total);
        var expected = new[] { a, b, c }.OrderBy(x => x.EstateName, StringComparer.OrdinalIgnoreCase).ThenByDescending(x => x.Charges).Select(x => x.Id);
        Assert.Equal(expected, grouped.Items.Select(x => x.Id));
        Assert.Equal(new[] { b.Id, c.Id, a.Id }, (await client.GetFromJsonAsync<CustomerPage>($"/api/customers?search={marker}&sort=name&take=10"))!.Items.Select(x => x.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/customers?sort={Uri.EscapeDataString("name; SELECT 1")}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/customers?sort=unknown")).StatusCode);
    }

    [InternalSqlFact]
    public async Task NewAccountDateMustBeInCurrentYearAndNotInFuture()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Nairobi")).Date;
        foreach (var (date, message) in new[] { (new DateTime(Year - 1, 12, 31), "earlier year"), (today.AddDays(1), "future") })
        {
            var response = await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone(), accountDate: date));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(message, await response.Content.ReadAsStringAsync());
        }
        var created = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone(), accountDate: new DateTime(Year, 1, 1)))).Content.ReadFromJsonAsync<CustomerView>())!;

        // A legacy account date stays editable while unchanged; changing it applies the rule.
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.customer SET account_date=@date WHERE idcustomer=@Id", new { date = new DateTime(Year - 3, 4, 12), created.Id });
        var legacy = (await client.GetFromJsonAsync<CustomerView>($"/api/customers/{created.Id}"))!;
        var ok = await client.PutAsJsonAsync($"/api/customers/{created.Id}", new CustomerUpdate(AsInput(legacy), AsInput(legacy) with { Road = "Thika Rd" }));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var edited = (await ok.Content.ReadFromJsonAsync<CustomerView>())!;
        var refused = await client.PutAsJsonAsync($"/api/customers/{created.Id}", new CustomerUpdate(AsInput(edited), AsInput(edited) with { AccountDate = new DateTime(Year - 1, 6, 1) }));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [InternalSqlFact]
    public async Task TelNumbersCannotBeSharedAsTelOrSecondTel()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var (p1, p2, p3) = (Phone(), Phone(), Phone());
        var owner = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, p1) with { Contact2 = p2 })).Content.ReadFromJsonAsync<CustomerView>())!;
        foreach (var (input, message) in new[]
        {
            (Input(estate.Id, p2), $"Tel number {p2} is already used by customer {owner.Account}"),
            (Input(estate.Id, Phone()) with { Contact2 = p1 }, $"Second tel number {p1} is already used by customer {owner.Account}"),
            (Input(estate.Id, p3) with { Contact2 = p3 }, "Second tel number must differ"),
        })
        {
            var response = await client.PostAsJsonAsync("/api/customers", input);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(message, await response.Content.ReadAsStringAsync());
        }
        var check = (await client.GetFromJsonAsync<PhoneCheck>($"/api/customers/phone-check?number={p2}"))!;
        Assert.Equal((true, owner.Account), (check.InUse, check.Account));
        Assert.False((await client.GetFromJsonAsync<PhoneCheck>($"/api/customers/phone-check?number={p2}&exceptId={owner.Id}"))!.InUse);

        // A legacy shared second tel does not block unrelated edits of either customer.
        var other = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()))).Content.ReadFromJsonAsync<CustomerView>())!;
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("UPDATE dbo.customer SET contact2=@p2 WHERE idcustomer=@Id", new { p2, other.Id });
        var legacy = (await client.GetFromJsonAsync<CustomerView>($"/api/customers/{other.Id}"))!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/customers/{other.Id}", new CustomerUpdate(AsInput(legacy), AsInput(legacy) with { Road = "Thika Rd" }))).StatusCode);
    }

    private static string Nine() => "7" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    private async Task<int> SeedRaw(int estateId, string estateCode, string contact1, string contact2 = "")
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<int>("""
            INSERT dbo.customer(account,name,contact1,contact2,status,account_date,category,estate_no,gate_house_no,paymentperiod,charges,mpesaname,estateid)
            VALUES(@account,'RAW PHONE',@contact1,@contact2,'Active','2022-03-01','Cash',@house,'',1,300,'RAW PHONE',@estateId); SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { account = "PH" + Code(), contact1, contact2, house = estateCode, estateId });
    }

    private async Task<(string, string)> Stored(int id)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<(string, string)>("SELECT contact1, ISNULL(contact2,'') FROM dbo.customer WHERE idcustomer=@id", new { id });
    }

    [InternalSqlFact]
    public async Task CreateSavesNumbersIn07Form()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var (a, b) = (Nine(), "1" + Random.Shared.Next(0, 100_000_000).ToString("D8"));
        var created = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, "+254" + a) with { Contact2 = "254" + b })).Content.ReadFromJsonAsync<CustomerView>())!;
        Assert.Equal(("0" + a, "0" + b), await Stored(created.Id));
    }

    [InternalSqlFact]
    public async Task CreateRefusesANumberStoredByAnotherCustomerWithoutTheLeading0()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var n = Nine();
        await SeedRaw(estate.Id, estate.Code, n);
        var response = await client.PostAsJsonAsync("/api/customers", Input(estate.Id, "0" + n));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("already used by customer", await Detail(response));
        Assert.True((await client.GetFromJsonAsync<PhoneCheck>($"/api/customers/phone-check?number=0{n}"))!.InUse);
        Assert.True((await client.GetFromJsonAsync<PhoneCheck>($"/api/customers/phone-check?number=%2B254{n}"))!.InUse);
    }

    [InternalSqlFact]
    public async Task CreateRefusesBadFormat()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var response = await client.PostAsJsonAsync("/api/customers", Input(estate.Id, "12345"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Tel number must be 10 digits starting with 0, for example 0712345678.", await Detail(response));
    }

    [InternalSqlFact]
    public async Task EditKeepsUnchangedLegacyNumber()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var legacyNumber = Random.Shared.Next(10_000_000, 99_999_999).ToString();
        var id = await SeedRaw(estate.Id, estate.Code, legacyNumber, Nine());
        var view = (await client.GetFromJsonAsync<CustomerView>($"/api/customers/{id}"))!;
        var response = await client.PutAsJsonAsync($"/api/customers/{id}", new CustomerUpdate(AsInput(view), AsInput(view) with { Name = "RENAMED" }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((view.Contact1, view.Contact2 ?? ""), await Stored(id));
    }

    [InternalSqlFact]
    public async Task EditNormalizesAChangedNumber()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var created = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()))).Content.ReadFromJsonAsync<CustomerView>())!;
        var n = Nine();
        var response = await client.PutAsJsonAsync($"/api/customers/{created.Id}", new CustomerUpdate(AsInput(created), AsInput(created) with { Contact1 = "254" + n }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("0" + n, (await Stored(created.Id)).Item1);
    }

    // Phone saves wait in line on one lock, not on other customers' rows: someone part-way through saving customer B
    // (holding B's row) must not block, or deadlock with, a phone change on customer A.
    [InternalSqlFact]
    public async Task PhoneChangeIsNotBlockedByAnotherCustomerBeingSaved()
    {
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var a = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()))).Content.ReadFromJsonAsync<CustomerView>())!;
        var b = (await (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()))).Content.ReadFromJsonAsync<CustomerView>())!;

        await using var other = new SqlConnection(databases.TenantA);
        await other.OpenAsync();
        await using var held = await other.BeginTransactionAsync();
        await other.ExecuteAsync("SELECT idcustomer FROM dbo.customer WITH (UPDLOCK, ROWLOCK) WHERE idcustomer=@Id", new { b.Id }, held);

        var n = Nine();
        var save = client.PutAsJsonAsync($"/api/customers/{a.Id}", new CustomerUpdate(AsInput(a), AsInput(a) with { Contact1 = "0" + n }));
        var finished = await Task.WhenAny(save, Task.Delay(TimeSpan.FromSeconds(10))) == save;
        await held.RollbackAsync();
        Assert.True(finished, "The phone save waited on another customer's row.");
        Assert.Equal(HttpStatusCode.OK, (await save).StatusCode);
        Assert.Equal("0" + n, (await Stored(a.Id)).Item1);
    }

    [InternalSqlFact]
    public async Task OrdinaryUsersNeedGrantsAndRuntimeRoleCannotDelete()
    {
        await using var host = new TenantApiHost(databases);
        var user = await host.Seed(IsolatedTenantDatabases.NoPermissionRole);
        using var client = host.Client(); await host.Login(client, user); await TestHost.Csrf(client);
        var estate = await Estate();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/customers")).StatusCode);
        await using var db = new SqlConnection(databases.TenantA);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'customers.read')", user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/customers/defaults")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/customers/estate-options")).StatusCode); // list estate filter
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/customers/phone-check?number=0700000000")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()))).StatusCode);
        await db.ExecuteAsync("INSERT app.UserPermissions(UserId,Permission) VALUES(@Id,N'customers.write')", user);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()))).StatusCode);

        Assert.Contains((await client.GetFromJsonAsync<EstateView[]>("/api/customers/estate-options"))!, e => e.Id == estate.Id); // without estates.read

        // Migration 005: the runtime role can never delete customers, statement history or balances.
        await db.OpenAsync();
        await db.ExecuteAsync("IF DATABASE_PRINCIPAL_ID(N'CristoreCustomerProbe') IS NULL BEGIN CREATE USER CristoreCustomerProbe WITHOUT LOGIN; ALTER ROLE app_runtime ADD MEMBER CristoreCustomerProbe; END");
        await db.ExecuteAsync("EXECUTE AS USER=N'CristoreCustomerProbe'");
        try
        {
            Assert.True(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer") > 0);
            foreach (var sql in new[] { "DELETE dbo.customer WHERE 1=0", "DELETE dbo.customer_statement WHERE 1=0", "DELETE dbo.balance WHERE 1=0", "UPDATE dbo.customer_statement SET paid=paid WHERE 1=0" })
                // 229 = object permission denied; 230 = column permission denied (006 grants UPDATE on the amount column only).
                Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(sql))).Number, new[] { 229, 230 });
        }
        finally { await db.ExecuteAsync("REVERT"); }
    }

    [InternalSqlFact]
    public async Task FailedCreateRollsBackCustomerNumberingAndFinancialRows()
    {
        var estate = await Estate(30);
        var settings = new TenantConnectionSettings(name => name switch { "Master" => databases.Master, "TenantOne" => databases.TenantA, "TenantTwo" => databases.TenantB, _ => null });
        var registry = new SqlTenantRegistry(settings); var accessor = new TenantContextAccessor();
        await new TenantContextResolver(registry, accessor).ResolveByCodeAsync("tenant-a", default);
        var store = new SqlCustomerStore(new SqlTenantConnectionFactory(registry, accessor, settings), TimeProvider.System);
        await using var db = new SqlConnection(databases.TenantA);
        var actor = await db.QuerySingleAsync<long>("SELECT TOP (1) Id FROM app.Users");
        var next = await db.QuerySingleAsync<long>("SELECT customer_acc FROM dbo.system_code");
        var contact = Phone();
        // The audit insert (last step) fails: correlation id longer than its column.
        await Assert.ThrowsAsync<SqlException>(() => store.Create(Input(estate.Id, contact, opening: 10), new Actor(actor, new string('x', 101)), default));
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE contact1=@contact", new { contact }));
        Assert.Equal(next, await db.QuerySingleAsync<long>("SELECT customer_acc FROM dbo.system_code"));
        Assert.Equal(30, await db.QuerySingleAsync<int>("SELECT start_no FROM dbo.estate WHERE id=@Id", new { estate.Id }));
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer_statement WHERE cust_acc=@a", new { a = "CA" + next }));
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE account=@a", new { a = "CA" + next }));
    }

    // M21: system account number given on create (when a company letter is set) and the customer ID number.
    [InternalSqlFact]
    public async Task NewCustomerGetsTheNextSystemAccountNumberOnlyWhenACompanyLetterIsSet()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        try
        {
            var plain = await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone())), HttpStatusCode.Created);
            Assert.Null(plain.SystemAccountNo);
            await M21.Save(client, "K");
            var first = await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone())), HttpStatusCode.Created);
            var second = await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone())), HttpStatusCode.Created);
            Assert.Equal("K1", first.SystemAccountNo); Assert.Equal("K2", second.SystemAccountNo);
            var found = await M12.Read<CustomerPage>(await client.GetAsync("/api/customers?search=k2&take=100"));
            Assert.Contains(found.Items, x => x.Id == second.Id);
            var sorted = await M12.Read<CustomerPage>(await client.GetAsync("/api/customers?sort=systemAccountNo&descending=true&take=1"));
            Assert.NotNull(Assert.Single(sorted.Items).SystemAccountNo);
        }
        finally { await M21.Reset(databases.TenantA); }
    }

    [InternalSqlFact]
    public async Task IdNumberIsNormalizedUniqueBlankAllowedAndRequiredWhenTheSettingIsOn()
    {
        await M21.Reset(databases.TenantA);
        var (host, client) = await Admin(); await using var _h = host; using var _c = client;
        var estate = await Estate();
        var id = "ab" + Random.Shared.Next(100000, 999999);
        try
        {
            var a = await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()) with { IdNo = $" {id[..3]} {id[3..]} " }), HttpStatusCode.Created);
            Assert.Equal(id.ToUpperInvariant(), a.IdNo);
            var dup = await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()) with { IdNo = id });
            Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
            Assert.Contains($"is already used by customer {a.Account}", await Detail(dup));
            var b = await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()) with { IdNo = "  " }), HttpStatusCode.Created);
            var c = await M12.Read<CustomerView>(await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone())), HttpStatusCode.Created);
            Assert.Null(b.IdNo); Assert.Null(c.IdNo);
            var found = await M12.Read<CustomerPage>(await client.GetAsync($"/api/customers?search={id}"));
            Assert.Equal(a.Id, Assert.Single(found.Items).Id);

            // An older browser copy has no IdNo: stored null equals it, and the stored ID number is kept.
            var renamed = await M12.Read<CustomerView>(await client.PutAsJsonAsync($"/api/customers/{b.Id}", new CustomerUpdate(AsInput(b), AsInput(b) with { Name = "renamed" })));
            Assert.Equal("RENAMED", renamed.Name);
            var kept = await M12.Read<CustomerView>(await client.PutAsJsonAsync($"/api/customers/{a.Id}", new CustomerUpdate(AsInput(a) with { IdNo = a.IdNo }, AsInput(a) with { Name = "kept id" })));
            Assert.Equal(a.IdNo, kept.IdNo);
            var taken = await client.PutAsJsonAsync($"/api/customers/{b.Id}", new CustomerUpdate(AsInput(renamed), AsInput(renamed) with { IdNo = id }));
            Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
            var cleared = await M12.Read<CustomerView>(await client.PutAsJsonAsync($"/api/customers/{a.Id}", new CustomerUpdate(AsInput(kept) with { IdNo = kept.IdNo }, AsInput(kept) with { IdNo = "" })));
            Assert.Null(cleared.IdNo);

            await M21.Save(client, null, requireIdNo: true);
            var missing = await client.PostAsJsonAsync("/api/customers", Input(estate.Id, Phone()));
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            Assert.Equal("ID number is required.", await Detail(missing));
            var blankEdit = await client.PutAsJsonAsync($"/api/customers/{c.Id}", new CustomerUpdate(AsInput(c), AsInput(c) with { Name = "still blank" }));
            Assert.Equal(HttpStatusCode.BadRequest, blankEdit.StatusCode);
        }
        finally { await M21.Reset(databases.TenantA); }
    }
}

using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using CristoreServicesManagement.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

// M34: new-company onboarding from Excel. Check never writes; save writes the whole file only when no row has an error.
[Collection("Internal tenant SQL")]
public sealed class ImportTests(IsolatedTenantDatabases databases)
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..3].ToUpperInvariant();

    /// <summary>A workbook with one sheet; null cells stay empty. Rows are written from row 1 (the header).</summary>
    internal static ImportFile Book(string sheet, params object?[][] rows)
    {
        using var book = new XLWorkbook();
        var ws = book.AddWorksheet(sheet);
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is { } v) ws.Cell(r + 1, c + 1).Value = XLCellValue.FromObject(v);
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return new("import.xlsx", Convert.ToBase64String(stream.ToArray()));
    }

    private static readonly object?[] EstateHeader = ["Code", "Name", "Start no", "Charges"];

    private async Task<int> EstateCount(params string[] codes)
    {
        await using var db = new SqlConnection(databases.TenantA);
        return await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.estate WHERE estate_no IN @codes", new { codes });
    }

    [InternalSqlFact]
    public async Task EstatesTemplateHasHeaders()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var response = await client.GetAsync("/api/imports/estates/template");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var book = new XLWorkbook(await response.Content.ReadAsStreamAsync());
        var ws = book.Worksheet("Estates");
        Assert.Equal(["Code", "Name", "Start no", "Charges"], Enumerable.Range(1, 4).Select(c => ws.Cell(1, c).GetString()));
    }

    [InternalSqlFact]
    public async Task EstatesCheckReportsRowsAndSavesNothing()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var s = Suffix();
        var file = Book("Estates", EstateHeader, ["A" + s, "IMPORT A " + s, 1, 300], ["B" + s, "IMPORT B " + s, 1, 0], ["A" + s, "IMPORT C " + s, 1, 200]);
        var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/estates/check", file));
        Assert.Equal(3, result.Rows);
        Assert.Equal([3, 4], result.Errors.Select(e => e.Row));
        Assert.Contains("not unique", result.Errors[1].Message);
        Assert.Equal(0, result.Saved);
        Assert.Equal(0, await EstateCount("A" + s, "B" + s));
    }

    [InternalSqlFact]
    public async Task EstatesSaveAllOrNothing()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var s = Suffix();
        var bad = Book("Estates", EstateHeader, ["D" + s, "IMPORT D " + s, 1, 300], ["E" + s, "IMPORT E " + s, 1, 0]);
        var refused = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/estates/save", bad));
        Assert.Equal(0, refused.Saved); Assert.Single(refused.Errors);
        Assert.Equal(0, await EstateCount("D" + s, "E" + s));

        // Blank Start no means 1; a trailing empty row is skipped.
        var good = Book("Estates", EstateHeader, ["F" + s, "IMPORT F " + s, null, 300], ["G" + s, "IMPORT G " + s, 4, 250.5], [null, null, null, null]);
        var saved = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/estates/save", good));
        Assert.Empty(saved.Errors); Assert.Equal(2, saved.Saved);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT start_no FROM dbo.estate WHERE estate_no=@c", new { c = "F" + s }));
        Assert.Equal(2, await EstateCount("F" + s, "G" + s));
    }

    [InternalSqlFact]
    public async Task EstatesImportNeedsEstatesWrite()
    {
        var (host, client) = await M12.SignIn(databases, "estates.read"); await using var _h = host; using var _c = client;
        var file = Book("Estates", EstateHeader, ["H" + Suffix(), "IMPORT H", 1, 300]);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/imports/estates/check", file)).StatusCode);
    }

    [InternalSqlFact]
    public async Task BadFileIs400()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/imports/estates/check", new ImportFile("x.xlsx", "not base64!"))).StatusCode);
        var noSheet = await client.PostAsJsonAsync("/api/imports/estates/check", Book("Other", EstateHeader));
        Assert.Equal(HttpStatusCode.BadRequest, noSheet.StatusCode);
        Assert.Contains("Estates", await noSheet.Content.ReadAsStringAsync());
    }

    private static readonly object?[] CustomerHeader = ["Name", "M-Pesa name", "Tel", "Second tel", "ID number", "Type", "Estate", "House no.", "Road",
        "Payment period", "Charges", "Account date", "First payment month", "First payment year", "Opening balance", "Last pay date", "SMS allowed",
        "WhatsApp allowed", "Pickup day"];

    private static string Tel() => "07" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    /// <summary>A customer row: name, tel, type, estate; the rest blank unless given.</summary>
    private static object?[] Customer(string name, object tel, string type, string estate, string? accountDate = null, decimal? opening = null, string? pickup = null) =>
        [name, name.ToUpperInvariant(), tel, null, null, type, estate, "H1", null, null, null, accountDate, null, null, opening, null, null, null, pickup];

    private async Task<(int Id, string Code)> NewEstate()
    {
        var id = await M13.Estate(databases.TenantA);
        await using var db = new SqlConnection(databases.TenantA);
        return (id, await db.QuerySingleAsync<string>("SELECT estate_no FROM dbo.estate WHERE id=@id", new { id }));
    }

    [InternalSqlFact]
    public async Task CustomersTemplateHasHeadersAndEstateList()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var (_, code) = await NewEstate();
        var response = await client.GetAsync("/api/imports/customers/template");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var book = new XLWorkbook(await response.Content.ReadAsStreamAsync());
        var ws = book.Worksheet("Customers");
        Assert.Equal(CustomerHeader.Cast<string>(), Enumerable.Range(1, CustomerHeader.Length).Select(c => ws.Cell(1, c).GetString()));
        Assert.Contains(book.Worksheet("Lists").CellsUsed(), c => c.GetString() == code);
        Assert.True(book.TryGetWorksheet("Instructions", out _));
    }

    [InternalSqlFact]
    public async Task CustomersCheckFindsRowErrors()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var (_, code) = await NewEstate();
        var tel = Tel();
        var file = Book("Customers", CustomerHeader,
            Customer("import ok", tel, "Cash", code),
            Customer("import no estate", Tel(), "Cash", "NOPE9"),
            Customer("import bad type", Tel(), "Monthly", code),
            Customer("import same tel", tel, "Cash", code),
            Customer("import bad date", Tel(), "Cash", code, accountDate: "31/31/2026"));
        var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/customers/check", file));
        Assert.Equal(5, result.Rows);
        Assert.Equal([3, 4, 5, 6], result.Errors.Select(e => e.Row));
        Assert.Equal(["Estate", "Type", "", "Account date"], result.Errors.Select(e => e.Column));
        Assert.Contains("already used", result.Errors[2].Message);
        Assert.Equal(0, result.Saved);
        await using var db = new SqlConnection(databases.TenantA);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE contact1=@tel", new { tel }));
    }

    [InternalSqlFact]
    public async Task CustomersSaveLikeNewCustomer()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var (estateId, code) = await NewEstate();
        var digits = Random.Shared.Next(10_000_000, 100_000_000); // typed as a number: Excel drops the leading 0
        var credit = Tel();
        var file = Book("Customers", CustomerHeader,
            Customer("import cash", 700_000_000L + digits, "Cash", code.ToLowerInvariant(), opening: 500, pickup: "monday"),
            Customer("import credit", credit, "Invoice", code));
        var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/customers/save", file));
        Assert.Empty(result.Errors); Assert.Equal(2, result.Saved);

        await using var db = new SqlConnection(databases.TenantA);
        var cash = await db.QuerySingleAsync<(string Account, string Category, decimal Charges, string PickupDay, int EstateId)>(
            "SELECT account, category, charges, PickupDay, estateid FROM dbo.customer WHERE contact1=@tel", new { tel = "07" + digits });
        Assert.Equal(("Cash", 100m, "Monday", estateId), (cash.Category, cash.Charges, cash.PickupDay, cash.EstateId));
        Assert.Equal(500m, await db.QuerySingleAsync<decimal>("SELECT amount FROM dbo.customer_statement WHERE invoice_no=@i", new { i = "OB/" + cash.Account }));
        Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE account=@a", new { a = cash.Account }));
        var creditRow = await db.QuerySingleAsync<(string Account, string Category)>("SELECT account, category FROM dbo.customer WHERE contact1=@credit", new { credit });
        Assert.Equal("Credit", creditRow.Category);
        Assert.Equal(0, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.balance WHERE account=@a", new { a = creditRow.Account }));
    }

    [InternalSqlFact]
    public async Task CustomersImportNeedsCustomersWrite()
    {
        var (host, client) = await M12.SignIn(databases, "customers.read"); await using var _h = host; using var _c = client;
        var file = Book("Customers", CustomerHeader, Customer("import x", Tel(), "Cash", "X"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/imports/customers/check", file)).StatusCode);
    }

    [InternalSqlFact]
    public async Task MissingRequiredHeaderIsOneError()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var file = Book("Customers", ["Name", "M-Pesa name", "Type", "Estate"], ["import y", "IMPORT Y", "Cash", "X"]);
        var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/customers/check", file));
        var error = Assert.Single(result.Errors);
        Assert.Equal((1, "Tel"), (error.Row, error.Column));
    }

    [InternalSqlFact]
    public async Task HeadersInAnyOrderOrCaseAndRealExcelDates()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var (_, code) = await NewEstate();
        var today = DateTime.Today;
        var file = Book("Customers", ["estate", "TYPE", " tel ", "m-pesa NAME", "Name*", "Account Date"],
            [code, "cash", Tel(), "IMPORT Z", "import z", new DateTime(today.Year, 1, 1)]);
        var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/customers/check", file));
        Assert.Empty(result.Errors); Assert.Equal(1, result.Rows);
    }

    [InternalSqlFact]
    public async Task TemplateExampleRowIsSkippedWhenKept()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        foreach (var (kind, sheet) in new[] { ("estates", "Estates"), ("customers", "Customers") })
        {
            using var template = new XLWorkbook(await (await client.GetAsync($"/api/imports/{kind}/template")).Content.ReadAsStreamAsync());
            var ws = template.Worksheet(sheet);
            Assert.Contains("(ignored on import)", ws.Cell(2, sheet == "Estates" ? 2 : 1).GetString(), StringComparison.OrdinalIgnoreCase);
            // Kept as downloaded (example row only): nothing to import, no errors.
            using var stream = new MemoryStream(); template.SaveAs(stream);
            var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync($"/api/imports/{kind}/check", new ImportFile("t.xlsx", Convert.ToBase64String(stream.ToArray()))));
            Assert.Equal((0, 0), (result.Rows, result.Errors.Count));
        }

        // The example row kept above a real row: only the real row is read.
        var (_, code) = await NewEstate();
        using var book = new XLWorkbook(await (await client.GetAsync("/api/imports/customers/template")).Content.ReadAsStreamAsync());
        var sheet3 = book.Worksheet("Customers");
        var row = Customer("import after example", Tel(), "Cash", code);
        for (var c = 0; c < row.Length; c++) if (row[c] is { } v) sheet3.Cell(3, c + 1).Value = XLCellValue.FromObject(v);
        using var s2 = new MemoryStream(); book.SaveAs(s2);
        var mixed = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/customers/check", new ImportFile("t.xlsx", Convert.ToBase64String(s2.ToArray()))));
        Assert.Equal((1, 0), (mixed.Rows, mixed.Errors.Count));
    }

    [InternalSqlFact]
    public async Task TelInEveryKenyanFormIsSavedAs07()
    {
        var (host, client) = await M12.SignIn(databases); await using var _h = host; using var _c = client;
        var (_, code) = await NewEstate();
        string Eight() => Random.Shared.Next(10_000_000, 100_000_000).ToString();
        var (a, b, c, d) = (Eight(), Eight(), Eight(), Eight());
        var file = Book("Customers", CustomerHeader,
            Customer("import plus", "+2547" + a, "Cash", code),
            Customer("import 254 text", "2547" + b, "Cash", code),
            Customer("import 254 number", 254_700_000_000L + long.Parse(c), "Cash", code),
            Customer("import nine", "7" + d, "Cash", code));
        var result = await M12.Read<ImportResult>(await client.PostAsJsonAsync("/api/imports/customers/save", file));
        Assert.Empty(result.Errors); Assert.Equal(4, result.Saved);
        await using var db = new SqlConnection(databases.TenantA);
        foreach (var x in new[] { a, b, c, d })
            Assert.Equal(1, await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE contact1=@t", new { t = "07" + x }));
    }
}

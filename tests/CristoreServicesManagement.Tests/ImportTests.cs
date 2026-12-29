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
}

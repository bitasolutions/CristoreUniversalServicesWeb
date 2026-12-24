using CristoreServicesManagement.Domain;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CristoreServicesManagement.Tests;

public sealed class SystemAccountRulesTests
{
    [Fact]
    public void PrefixIsOneToFiveUpperCaseLetters()
    {
        Assert.Equal("K", SystemAccountRules.NormalizePrefix(" k "));
        Assert.Equal("ABCDE", SystemAccountRules.NormalizePrefix("abcde"));
        Assert.Throws<ArgumentException>(() => SystemAccountRules.NormalizePrefix("KW1"));
        Assert.Throws<ArgumentException>(() => SystemAccountRules.NormalizePrefix(""));
        Assert.Throws<ArgumentException>(() => SystemAccountRules.NormalizePrefix(null));
        Assert.Throws<ArgumentException>(() => SystemAccountRules.NormalizePrefix("ABCDEF"));
    }

    [Fact]
    public void NumbersFormatAndMatchIgnoringCaseSpacesAndHyphens()
    {
        Assert.Equal("K12", SystemAccountRules.Format("K", 12));
        Assert.Equal("K12", SystemAccountRules.Match("k 1-2"));
        Assert.Equal("", SystemAccountRules.Match(null));
    }

    [Fact]
    public void IdNumberIsTrimmedUpperCasedAndBlankBecomesNull()
    {
        Assert.Equal("12345", SystemAccountRules.NormalizeIdNo(" 12 345 "));
        Assert.Equal("AB/12-3", SystemAccountRules.NormalizeIdNo("ab/12-3"));
        Assert.Null(SystemAccountRules.NormalizeIdNo("  "));
        Assert.Null(SystemAccountRules.NormalizeIdNo(null));
        Assert.Throws<ArgumentException>(() => SystemAccountRules.NormalizeIdNo(new string('1', 31)));
        Assert.Throws<ArgumentException>(() => SystemAccountRules.NormalizeIdNo("12#4"));
    }
}

[Collection("Internal tenant SQL")]
public sealed class SystemAccountTests(IsolatedTenantDatabases databases)
{
    [InternalSqlFact]
    public async Task Migration022_AddsColumnsCounterAndLog()
    {
        await using var db = new SqlConnection(databases.TenantA);
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.customer','SystemAccountNo')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.customer','IdNo')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.company_details','AccountPrefix')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.company_details','RequireIdNo')"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT nextnumber FROM dbo.document_counter WHERE kind='SysAccount'"));
        Assert.NotNull(await db.ExecuteScalarAsync<int?>("SELECT OBJECT_ID('dbo.automation_log')"));

        var estate = await M13.Estate(databases.TenantA);
        var a = await M13.Customer(databases.TenantA, estate, 100);
        var b = await M13.Customer(databases.TenantA, estate, 100);
        var c = await M13.Customer(databases.TenantA, estate, 100);
        var id = "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        await db.ExecuteAsync("UPDATE dbo.customer SET IdNo=@id WHERE account=@a", new { id, a });
        await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE dbo.customer SET IdNo=@id WHERE account=@b", new { id, b }));
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.customer WHERE account IN(@b,@c) AND IdNo IS NULL", new { b, c }));
    }
}

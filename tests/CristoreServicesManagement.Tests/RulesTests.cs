using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Tests;

public class RulesTests
{
    [Theory]
    [InlineData(0)] [InlineData(125.50)] [InlineData(-75.25)]
    public void OpeningFixturesAllowDebitZeroAndCredit(decimal amount) => Rules.Amount(amount);
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(0.001)]
    public void EstateChargeMustBePositiveAndTwoDecimals(decimal amount) => Assert.Throws<ArgumentException>(() => Rules.Amount(amount, true));
    [Fact]
    public void FutureOpeningIsRejected() => Assert.Throws<ArgumentException>(() => Rules.BusinessDate(new(2026, 12, 19), new(2026, 12, 18)));
    [Fact]
    public void BillingStartCanCrossYearBoundary() => Rules.BusinessDate(new(2027, 1, 1), new(2026, 12, 18), true);
    [Theory]
    [InlineData("")] [InlineData("   ")]
    public void BlankNamesAreRejected(string value) => Assert.Throws<ArgumentException>(() => Rules.Text(value, "Name", 150));

    // M12 money modes and invoices.
    [Fact]
    public void MoneyModesMapToAccountKinds()
    {
        Assert.Equal("M-Pesa", MoneyRules.Mode(" m-pesa "));
        Assert.Equal("MobileMoney", MoneyRules.KindFor("M-Pesa"));
        Assert.Equal("Cash", MoneyRules.KindFor("Cash"));
        Assert.Equal("Bank", MoneyRules.KindFor(MoneyRules.Mode("bank transfer")));
        Assert.Throws<ArgumentException>(() => MoneyRules.Mode("Cheque"));
        Assert.Throws<ArgumentException>(() => MoneyRules.Reference("M-Pesa", "  "));
        Assert.Throws<ArgumentException>(() => MoneyRules.Reference("Bank transfer", null));
        Assert.Equal("QK12AB", MoneyRules.Reference("M-Pesa", " qk12ab "));
        Assert.Null(MoneyRules.Reference("Cash", ""));
    }

    [Fact]
    public void InvoiceStatusAndNumbers()
    {
        var today = new DateTime(2026, 12, 19);
        Assert.Equal("INV-000042", InvoiceRules.Number("INV", 42));
        Assert.Equal("Cancelled", InvoiceRules.Status(true, 100, 0, today.AddDays(-5), today));
        Assert.Equal("Paid", InvoiceRules.Status(false, 100, 100, today.AddDays(-5), today));
        Assert.Equal("Overdue", InvoiceRules.Status(false, 100, 0, today.AddDays(-1), today));
        Assert.Equal("Part paid", InvoiceRules.Status(false, 100, 40, today.AddDays(1), today));
        Assert.Equal("Unpaid", InvoiceRules.Status(false, 100, 0, today, today));
    }

    [Fact]
    public void AllocateFillsOldestFirst()
    {
        Assert.Equal([(1, 100m), (2, 50m)], InvoiceRules.Allocate(150, [(1, 100m), (2, 100m)]));
        Assert.Equal([(2, 30m)], InvoiceRules.Allocate(30, [(1, 0m), (2, 100m)]));
        Assert.Throws<ArgumentException>(() => InvoiceRules.Allocate(201, [(1, 100m), (2, 100m)]));
    }

    [Fact]
    public void LineRejectsBadQuantities()
    {
        Assert.Throws<ArgumentException>(() => InvoiceRules.Line(0, 10));
        Assert.Throws<ArgumentException>(() => InvoiceRules.Line(1.005m, 10));
        Assert.Throws<ArgumentException>(() => InvoiceRules.Line(1, -1));
        Assert.Equal(249.98m, InvoiceRules.Line(2.5m, 99.99m));
    }
}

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

    [Fact]
    public void BusinessTimeIsEastAfricaTimeWhateverTheServerZone()
    {
        // 22:30 UTC on 31 Dec is 01:30 EAT on 1 Jan: the business day and billing year are already the new ones.
        var utc = new DateTimeOffset(2026, 12, 31, 22, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateTime(2027, 1, 1, 1, 30, 0), BusinessTime.Now(utc));
        Assert.Equal(new DateTime(2027, 1, 1), BusinessTime.Today(utc));
        Assert.Equal(new DateTime(2027, 1, 1), BusinessTime.Today(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.FromHours(-5)).AddHours(-4)));
    }

    [Fact]
    public void BillingRulesMatchTheDesktop()
    {
        Assert.Equal("Jan/2027", BillingRules.BillLabel(2027, 1));
        Assert.Equal("Dec/2027", BillingRules.BillLabel(2027, 12));
        Assert.Equal("august/2026", BillingRules.PaidMonth(new DateTime(2026, 8, 29)));
        Assert.Equal("september", BillingRules.MonthColumn(9));
        Assert.Throws<ArgumentOutOfRangeException>(() => BillingRules.MonthColumn(13));
        Assert.Equal(1200m, BillingRules.NewBf(1, 500, 200, 5000));
        Assert.Equal(-1000m, BillingRules.NewBf(1, 500, 0, 7000));
        Assert.Equal(4500m, BillingRules.NewBf(4, 500, 0, 0));
        Assert.Equal(4, BillingRules.StartingMonth(2027, new DateTime(2027, 4, 10)));
        Assert.Equal(1, BillingRules.StartingMonth(2027, new DateTime(2025, 4, 10)));
        Assert.Equal(["New customer"], BillingRules.Flags(false, 0, 0, false));
        Assert.Equal(["Credit carried"], BillingRules.Flags(true, -50, 700, false));
        Assert.Equal(["Paid nothing"], BillingRules.Flags(true, 6000, 0, false));
        Assert.Equal(["Missing bills"], BillingRules.Flags(true, 10, 10, true));
        Assert.Equal(2027, BillingRules.DefaultYear(new DateTime(2026, 12, 19)));
        Assert.Equal(2026, BillingRules.DefaultYear(new DateTime(2026, 11, 30)));
        Assert.Equal(500m, BillingRules.Amount(500));
        Assert.Throws<ArgumentException>(() => BillingRules.Amount(500.5m));
        Assert.Throws<ArgumentException>(() => BillingRules.Amount(0));
        Assert.Equal("Mpesa", BillingRules.DesktopPaidMode("M-Pesa"));
        Assert.Equal("CASH", BillingRules.DesktopPaidMode("Cash"));
        Assert.Equal("Bank", BillingRules.DesktopPaidMode("Bank transfer"));
    }

    [Theory]
    [InlineData("+254712345678", "0712345678")] [InlineData("254712345678", "0712345678")] [InlineData("712345678", "0712345678")]
    [InlineData("0712 345 678", "0712345678")] [InlineData("0712-345-678", "0712345678")] [InlineData("0112345678", "0112345678")]
    [InlineData("0201234567", "0201234567")] [InlineData("+254112345678", "0112345678")]
    [InlineData("12345", null)] [InlineData("07123456789", null)] [InlineData("abc", null)] [InlineData("", null)] [InlineData(null, null)]
    public void PhoneKeyReadsCustomerNumbersIn07Form(string? value, string? expected) => Assert.Equal(expected, CustomerRules.PhoneKey(value));

    [Fact]
    public void NormalizePhoneConvertsRefusesAndKeepsUnchangedLegacy()
    {
        Assert.Equal("0712345678", CustomerRules.NormalizePhone("254712345678", "Tel number"));
        Assert.Equal("Second tel number must be 10 digits starting with 0, for example 0712345678.",
            Assert.Throws<ArgumentException>(() => CustomerRules.NormalizePhone("12345", "Second tel number")).Message);
        Assert.Equal("12345", CustomerRules.NormalizePhone("12345", "Tel number", "12345"));
        Assert.Equal("", CustomerRules.NormalizePhone("", "Second tel number"));
        Assert.Equal("", CustomerRules.NormalizePhone(null, "Second tel number"));
    }

    [Fact]
    public void PhonesComparesNormalizedNumbers() =>
        Assert.Equal("Second tel number must differ from the tel number.",
            Assert.Throws<ArgumentException>(() => CustomerRules.Phones("0712345678", "254712345678")).Message);
}

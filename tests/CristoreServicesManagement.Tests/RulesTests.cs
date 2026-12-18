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
}

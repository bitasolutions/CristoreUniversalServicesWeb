using CristoreServicesManagement.Domain;

namespace CristoreServicesManagement.Tests;

// M22: one IncomingPayment from every payload shape; masked numbers are no number; link secrets compared by hash.
public sealed class PaymentIntakeRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0);

    private const string C2b = """
        {"TransactionType":"Pay Bill","TransID":"TST1A2B3C4","TransTime":"20261224093015","TransAmount":"1500.00",
         "BusinessShortCode":"600100","BillRefNumber":" k12 ","MSISDN":"254712345678","FirstName":"JANE","MiddleName":"","LastName":"DOE"}
        """;

    [Fact]
    public void C2bPayloadBecomesOnePayment()
    {
        var p = PaymentIntakeRules.FromC2b(C2b, PaymentSources.C2b, Now);
        Assert.Equal(new IncomingPayment("c2b", "TST1A2B3C4", "600100", 1500m, new DateTime(2026, 12, 24, 9, 30, 15), "JANE DOE", "0712345678", "k12"), p);
        Assert.Equal("family", PaymentIntakeRules.FromC2b(C2b.Replace("TransID", "transid"), PaymentSources.Family, Now).Source);
    }

    [Fact]
    public void UnreadableTimeFallsBackToNow() =>
        Assert.Equal(Now, PaymentIntakeRules.FromC2b(C2b.Replace("20261224093015", "yesterday"), PaymentSources.C2b, Now).PaidAtEat);

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"TransID":"","TransAmount":"10"}""")]
    [InlineData("""{"TransID":"X1","TransAmount":"abc"}""")]
    [InlineData("""{"TransID":"X1","TransAmount":"0"}""")]
    [InlineData("""{"TransID":"X1","TransAmount":"-5"}""")]
    [InlineData("""{"TransID":"X123456789012345678901234567890123456789012","TransAmount":"5"}""")]
    public void BadC2bPayloadIsRejected(string json) =>
        Assert.Throws<ArgumentException>(() => PaymentIntakeRules.FromC2b(json, PaymentSources.C2b, Now));

    [Theory]
    [InlineData("254712345678", "0712345678")]
    [InlineData("0112345678", "0112345678")]
    [InlineData("+254 712 345 678", "0712345678")]
    [InlineData("2547****678", null)]
    [InlineData("a3f9c2d1e4b5a6978877665544332211a3f9c2d1e4b5a6978877665544332211", null)]
    [InlineData("12345", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyRealKenyanMobilesAreKept(string? msisdn, string? expected) => Assert.Equal(expected, PaymentIntakeRules.RealPhone(msisdn));

    [Fact]
    public void EquityNotificationMapsBankFields()
    {
        const string json = """
            {"billNumber":"K12","billAmount":"2500","CustomerRefNumber":"","bankreference":"EQ12345678","paymentMode":"EAZZYPAY",
             "transactionDate":"2026-12-24 10:15:00","phonenumber":"254712345678","debitaccount":"","debitcustname":"JOHN  DOE","tranParticular":"","billerCode":"777001"}
            """;
        Assert.Equal(new IncomingPayment("equity", "EQ12345678", "777001", 2500m, new DateTime(2026, 12, 24, 10, 15, 0), "JOHN DOE", "0712345678", "K12"),
            PaymentIntakeRules.FromEquity(json, Now));
    }

    [Fact]
    public void PullItemHasNoName()
    {
        var p = PaymentIntakeRules.FromPull("PUL1", new DateTime(2026, 12, 24, 8, 0, 0), "2547****678", "U3", "300", "600100");
        Assert.Equal(new IncomingPayment("pull", "PUL1", "600100", 300m, new DateTime(2026, 12, 24, 8, 0, 0), null, null, "U3"), p);
    }

    [Fact]
    public void LinkSecretsAreComparedByHash()
    {
        var s = PaymentIntakeRules.NewSecret();
        Assert.Equal(43, s.Length);
        Assert.NotEqual(s, PaymentIntakeRules.NewSecret());
        Assert.True(PaymentIntakeRules.Matches(PaymentIntakeRules.Hash(s), s));
        Assert.False(PaymentIntakeRules.Matches(PaymentIntakeRules.Hash(s), s + "x"));
        Assert.False(PaymentIntakeRules.Matches(null, s));
        Assert.False(PaymentIntakeRules.Matches(PaymentIntakeRules.Hash(s), ""));
    }
}

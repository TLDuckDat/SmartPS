using SmartPS.Services.Currency;
using Xunit;

namespace SmartPS.Web.Tests.Currency;

public sealed class ExchangeRateClientTests
{
    private const string Vietcombank = """
        <ExrateList><DateTime>12/23/2026 10:06:24 PM</DateTime>
        <Exrate CurrencyCode="JPY" Transfer="156.70"/><Exrate CurrencyCode="USD" Transfer="25,870.00"/></ExrateList>
        """;

    [Fact]
    public void ReadsVietcombankTransferRateAndPublishTime()
    {
        var rate = ExchangeRateClient.ParseVietcombank(Vietcombank);

        Assert.NotNull(rate);
        Assert.Equal((25_870m, 156.70m), (rate.VndPerUsd, rate.VndPerJpy));
        Assert.Equal(new DateTime(2026, 12, 23, 15, 6, 24), rate.PublishedAt.UtcDateTime);
    }

    [Theory]
    [InlineData("25,870.00", "-")]
    [InlineData("156.70", "0")]
    public void RejectsMissingOrUnreasonableRates(string from, string to)
        => Assert.Null(ExchangeRateClient.ParseVietcombank(Vietcombank.Replace(from, to, StringComparison.Ordinal)));

    [Fact]
    public void DerivesYenRateFromFallbackSource()
    {
        var rate = ExchangeRateClient.ParseErApi("""{"time_last_update_unix":1798000000,"rates":{"VND":26000,"JPY":160}}""");

        Assert.Equal(162.5m, rate?.VndPerJpy);
    }
}

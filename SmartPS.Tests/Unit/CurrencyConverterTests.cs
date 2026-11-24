using System.Globalization;
using SmartPS.Converters;

namespace SmartPS.Tests.Unit;

public class CurrencyConverterTests
{
    private static readonly CurrencyConverter Converter = new();

    [Theory]
    [InlineData("0", 0)]
    [InlineData("500", 500)]
    [InlineData("1.000", 1000)]
    [InlineData("25.000", 25000)]
    [InlineData("1.234.567", 1234567)]
    public void Convert_formats_decimal_with_dot_thousands_separator(string expected, int value)
    {
        var text = Converter.Convert((decimal)value, typeof(string), null!, CultureInfo.GetCultureInfo("vi-VN"));
        Assert.Equal(expected, text);
    }

    [Fact]
    public void Convert_is_independent_of_the_ui_culture()
    {
        var us = Converter.Convert(12000m, typeof(string), null!, CultureInfo.GetCultureInfo("en-US"));
        var vi = Converter.Convert(12000m, typeof(string), null!, CultureInfo.GetCultureInfo("vi-VN"));
        Assert.Equal("12.000", us);
        Assert.Equal(us, vi);
    }

    [Fact]
    public void Convert_rounds_fraction_to_whole_amount()
    {
        Assert.Equal("1.001", Converter.Convert(1000.6m, typeof(string), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Convert_keeps_sign_of_negative_amounts()
    {
        Assert.Equal("-5.000", Converter.Convert(-5000m, typeof(string), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Convert_returns_non_decimal_values_unchanged()
    {
        Assert.Equal("abc", Converter.Convert("abc", typeof(string), null!, CultureInfo.InvariantCulture));
        Assert.Equal(5, Converter.Convert(5, typeof(string), null!, CultureInfo.InvariantCulture));
        Assert.Null(Converter.Convert(null!, typeof(string), null!, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("25.000", 25000)]
    [InlineData("25,000", 25000)]
    [InlineData("1.234.567", 1234567)]
    [InlineData("500", 500)]
    [InlineData("0", 0)]
    public void ConvertBack_strips_separators(string text, int expected)
    {
        var value = Converter.ConvertBack(text, typeof(decimal), null!, CultureInfo.InvariantCulture);
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12abc")]
    [InlineData(null)]
    public void ConvertBack_returns_zero_for_bad_input(string? text)
    {
        Assert.Equal(0m, Converter.ConvertBack(text!, typeof(decimal), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ConvertBack_returns_zero_for_non_string_value()
    {
        Assert.Equal(0m, Converter.ConvertBack(123m, typeof(decimal), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Round_trip_preserves_whole_amounts()
    {
        foreach (var amount in new[] { 0m, 1m, 999m, 1000m, 15000m, 2500000m })
        {
            var text = (string)Converter.Convert(amount, typeof(string), null!, CultureInfo.InvariantCulture);
            Assert.Equal(amount, Converter.ConvertBack(text, typeof(decimal), null!, CultureInfo.InvariantCulture));
        }
    }
}

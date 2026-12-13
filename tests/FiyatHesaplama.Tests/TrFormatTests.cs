using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.Tests;

public class TrFormatTests
{
    [Theory]
    [InlineData(1495.9, "1.495,90")]
    [InlineData(-231.144, "(231,14)")]
    [InlineData(0.005, "0,01")]       // Excel ROUND: .5 yukarı (bankacı değil)
    [InlineData(1234567.891, "1.234.567,89")]
    public void Para(decimal value, string expected) => Assert.Equal(expected, TrFormat.Money(value));

    [Theory]
    [InlineData(0.0715, "%7,2")]
    [InlineData(0.8, "%80,0")]
    [InlineData(-0.05, "(%5,0)")]
    public void Yuzde(decimal value, string expected) => Assert.Equal(expected, TrFormat.Percent(value));

    [Fact]
    public void Kur() => Assert.Equal("51,097", TrFormat.Rate(51.097m));

    [Theory]
    [InlineData("1.500,25", 1500.25)]
    [InlineData("1500,25", 1500.25)]
    [InlineData("%20", 0.20)]
    [InlineData("7,15%", 0.0715)]
    [InlineData("(231,14)", -231.14)]
    public void Ayristirma(string text, decimal expected)
    {
        Assert.True(TrFormat.TryParseDecimal(text, out var v));
        Assert.Equal(expected, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void Ayristirma_Gecersiz(string? text) => Assert.False(TrFormat.TryParseDecimal(text, out _));
}

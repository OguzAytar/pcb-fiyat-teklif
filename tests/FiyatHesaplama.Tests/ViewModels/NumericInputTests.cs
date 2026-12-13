using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.Tests.ViewModels;

public class NumericInputTests
{
    [Theory]
    [InlineData("80", 0.80)]
    [InlineData("%7,2", 0.072)]
    [InlineData("12,5", 0.125)]
    public void Yuzde_YazilanSayiYuzdeOlarakOkunur(string text, double expected)
    {
        var input = new NumericInput(NumericKind.Percent) { Text = text };
        Assert.Null(input.Error);
        Assert.Equal((decimal)expected, input.Value);
    }

    [Fact]
    public void Para_BinlikAyraciKabulEdilir_OdaktanCikincaBicimlenir()
    {
        var input = new NumericInput(NumericKind.Money) { Text = "1.500,5" };
        Assert.Equal(1500.5m, input.Value);
        Assert.Equal("1.500,5", input.Text);   // yazarken metin değişmez
        input.Normalize();
        Assert.Equal("1.500,50", input.Text);
    }

    [Fact]
    public void Kur_NoktaHataVerir_VirgulKabulEdilir()
    {
        // "51.097" tr-TR'de 51097 diye okunurdu: sessiz 1000 kat hata yerine açık uyarı.
        var input = new NumericInput(NumericKind.Rate, 51.097m) { Text = "51.097" };
        Assert.NotNull(input.Error);
        Assert.Equal(51.097m, input.Value);      // son geçerli değer korunur

        input.Text = "52,5";
        Assert.Null(input.Error);
        Assert.Equal(52.5m, input.Value);
    }

    [Fact]
    public void TamSayi_KesirliDegerHata()
    {
        var input = new NumericInput(NumericKind.Integer, 20) { Text = "2,5" };
        Assert.Equal("Tam sayı olmalı.", input.Error);
        Assert.False(input.IsValid);
    }

    [Fact]
    public void Bos_YalnizcaIzinliyseGecerli()
    {
        var optional = new NumericInput(NumericKind.Money, 150m, allowEmpty: true) { Text = "" };
        Assert.True(optional.IsValid);
        Assert.Null(optional.Value);

        var required = new NumericInput(NumericKind.Money, 150m) { Text = " " };
        Assert.False(required.IsValid);
    }

    [Fact]
    public void Show_EditedTetiklemez_KullaniciYazinca_Tetikler()
    {
        var input = new NumericInput(NumericKind.Money);
        var count = 0;
        input.Edited += (_, _) => count++;

        input.Show(10m);
        Assert.Equal(0, count);
        Assert.Equal("10,00", input.Text);

        input.Text = "11";
        Assert.Equal(1, count);
    }

    [Fact]
    public void AlanHatasi_AyristirmaHatasindanSonraGelir()
    {
        var input = new NumericInput(NumericKind.Integer, 0);
        input.SetDomainError("Adet 0'dan büyük olmalı.");
        Assert.Equal("Adet 0'dan büyük olmalı.", input.Error);
        input.Text = "x";
        Assert.Equal("Geçerli bir sayı değil.", input.Error);   // ayrıştırma hatası öncelikli
        input.SetDomainError(null);
        Assert.True(input.HasError);
    }
}

public class PriceBreakTextTests
{
    [Fact]
    public void OkuVeYaz_Sirali()
    {
        Assert.True(PriceBreakText.TryParse("10:0,40; 1:0,85 ;100:0,25", out var breaks, out var error));
        Assert.Null(error);
        Assert.Equal([new PriceBreak(1, 0.85m), new PriceBreak(10, 0.40m), new PriceBreak(100, 0.25m)], breaks);
        Assert.Equal("1:0,85; 10:0,4; 100:0,25", PriceBreakText.Format(breaks));
    }

    [Theory]
    [InlineData("10-0,4")]
    [InlineData("0:1")]
    [InlineData("1:abc")]
    [InlineData("1:1; 1:2")]
    public void Gecersiz_HataMesaji(string text)
    {
        Assert.False(PriceBreakText.TryParse(text, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Bos_KademeYok() => Assert.True(PriceBreakText.TryParse("  ", out var b, out _) && b.Count == 0);
}

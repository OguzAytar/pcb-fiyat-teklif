using FiyatHesaplama.Core.Pricing;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>İskonto (bölüm 6, 8), sepet satırları (bölüm 11) ve efektif marj (bölüm 16).</summary>
public class DiscountAndMarginTests
{
    private static decimal KartOkuyucuPriceInclVat =>
        CostCalculator.Calculate(KartOkuyucu, KartOkuyucuBom, Defaults).PriceInclVat;

    [Fact]
    public void Bolum8_IskontoluFiyat3000()
    {
        var d = DiscountCalculator.Calculate(KartOkuyucuPriceInclVat, DiscountMode.TargetPrice, 3000m);
        Assert.Equal(231.14m, R2(d.Amount));
        Assert.Equal(7.15m, R2(d.Percent * 100));
        Assert.Equal(3000m, d.DiscountedPrice);
    }

    [Fact]
    public void Bolum8_IskontoTutari_IskontoluFiyat3000Verir()
    {
        var d = DiscountCalculator.Calculate(KartOkuyucuPriceInclVat, DiscountMode.Amount, 231.144108m);
        Assert.Equal(3000.00m, R2(d.DiscountedPrice));
    }

    /// <summary>Üç mod karşılıklı tutarlı: bir modun sonucu diğer moda girilince aynı sonuç çıkar.</summary>
    [Fact]
    public void UcMod_KarsilikliTutarli()
    {
        var price = KartOkuyucuPriceInclVat;
        var byTarget = DiscountCalculator.Calculate(price, DiscountMode.TargetPrice, 3000m);
        var byAmount = DiscountCalculator.Calculate(price, DiscountMode.Amount, byTarget.Amount);
        var byPercent = DiscountCalculator.Calculate(price, DiscountMode.Percent, byTarget.Percent);

        Assert.Equal(byTarget, byAmount);
        Assert.Equal(byTarget.DiscountedPrice, decimal.Round(byPercent.DiscountedPrice, 20));
        Assert.Equal(byTarget.Amount, decimal.Round(byPercent.Amount, 20));
    }

    [Fact]
    public void FiyatSifir_YuzdeSifir()
    {
        var d = DiscountCalculator.Calculate(0m, DiscountMode.Amount, 10m);
        Assert.Equal(0m, d.Percent);
        Assert.Equal(-10m, d.DiscountedPrice);
    }

    /// <summary>Bölüm 11 sepet örneğinin satırları: P10 × 5 (%10 iskonto), YÜKLEYİCİ × 10.</summary>
    [Fact]
    public void Bolum11_SepetSatirlari()
    {
        var p10 = CostCalculator.Calculate(P10, P10Bom, Defaults, quantityOverride: 5);
        var p10Disc = DiscountCalculator.Calculate(p10.PriceInclVat, DiscountMode.Percent, 0.10m);
        Assert.Equal(1617.99m, R2(p10.TotalCost));
        Assert.Equal(3494.86m, R2(p10.PriceInclVat));
        Assert.Equal(3145.37m, R2(p10Disc.DiscountedPrice));
        Assert.Equal(15726.85m, R2(p10Disc.DiscountedPrice * 5));

        var yuk = CostCalculator.Calculate(Yukleyici, YukleyiciBom, Defaults, quantityOverride: 10);
        Assert.Equal(1154.52m, R2(yuk.TotalCost));
        Assert.Equal(3047.92m, R2(yuk.PriceInclVat));
        Assert.Equal(30479.23m, R2(yuk.PriceInclVat * 10));

        // Sepet ara toplamı ve hedef genel toplam (sepet geneli iskonto aynı sınıfla)
        var subtotal = p10Disc.DiscountedPrice * 5 + yuk.PriceInclVat * 10;
        Assert.Equal(46206.08m, R2(subtotal));
        var basket = DiscountCalculator.Calculate(subtotal, DiscountMode.TargetPrice, 45000m);
        Assert.Equal(1206.08m, R2(basket.Amount));
        Assert.Equal(2.61m, R2(basket.Percent * 100));

        var netExclVat = basket.DiscountedPrice / (1 + Defaults.VatRate);
        var cost = p10.TotalCost * 5 + yuk.TotalCost * 10;
        Assert.Equal(37500.00m, R2(netExclVat));
        Assert.Equal(19635.11m, R2(cost));
        Assert.Equal(17864.89m, R2(netExclVat - cost));
    }

    /// <summary>Bölüm 16: Kart Okuyucu, iskontolu fiyat 3.000.</summary>
    [Fact]
    public void Bolum16_EfektifMarj()
    {
        var cost = CostCalculator.Calculate(KartOkuyucu, KartOkuyucuBom, Defaults);
        var m = MarginAnalysis.Analyze(cost.TotalCost, 3000m, cost.Quantity, Defaults);

        Assert.Equal(2500.00m, R2(m.EffectivePriceExclVat));
        Assert.Equal(0.671235m, decimal.Round(m.EffectiveMargin!.Value, 6));
        Assert.Equal(1004.10m, R2(m.UnitProfit));
        Assert.Equal(20082.00m, R2(m.OrderProfit));
        Assert.Equal(1795.08m, R2(m.BreakEvenPriceInclVat));
        Assert.Equal(MarginLevel.Ok, m.Level);
    }

    [Fact]
    public void Bolum16_ZararVeMinimumAlti()
    {
        var cost = CostCalculator.Calculate(KartOkuyucu, KartOkuyucuBom, Defaults);
        Assert.Equal(MarginLevel.Loss,
            MarginAnalysis.Analyze(cost.TotalCost, 1700m, 20, Defaults).Level);   // taban 1.795,08 altı
        Assert.Equal(MarginLevel.BelowMinimum,
            MarginAnalysis.Analyze(cost.TotalCost, 2000m, 20, Defaults).Level);   // marj ≈ %11 < %25
    }
}

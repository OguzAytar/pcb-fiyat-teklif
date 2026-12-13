using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>prompt.md bölüm 6 formülleri ve bölüm 8 referans sonuçları.</summary>
public class CostCalculatorTests
{
    public static TheoryData<string, decimal, decimal, decimal> ReferenceProducts => new()
    {
        // ürün,           Toplam maliyet, Satış KDV hariç, Satış KDV dahil
        { "KartOkuyucu",   1495.90m,       2692.62m,        3231.14m },
        { "P10",           1524.24m,       2743.63m,        3292.36m },
        { "Yukleyici",     1123.27m,       2471.19m,        2965.42m },
        { "Plc",           3392.53m,       6106.56m,        7327.87m }, // KDV hariç: bkz. Plc_KdvHaric_ReferansSapmasi
    };

    private static (ProductInputs, decimal) Get(string name) => name switch
    {
        "KartOkuyucu" => (KartOkuyucu, KartOkuyucuBom),
        "P10" => (P10, P10Bom),
        "Yukleyici" => (Yukleyici, YukleyiciBom),
        "Plc" => (Plc, PlcBom),
        _ => throw new ArgumentException(name),
    };

    [Theory]
    [MemberData(nameof(ReferenceProducts))]
    public void Bolum8_ReferansSonuclar(string product, decimal totalCost, decimal priceExcl, decimal priceIncl)
    {
        var (inputs, bom) = Get(product);
        var r = CostCalculator.Calculate(inputs, bom, Defaults);

        Assert.Equal(totalCost, R2(r.TotalCost));
        Assert.Equal(priceExcl, R2(r.PriceExclVat));
        Assert.Equal(priceIncl, R2(r.PriceInclVat));
    }

    /// <summary>
    /// prompt.md bölüm 8'de PLC satış KDV hariç 6.106,55 yazıyor; verilen girdilerle doğru sonuç 6.106,5554 → 6.106,56.
    /// Sebep: BOM tutarı (1.180,468) 3 ondalığa yuvarlanmış verilmiş; Excel'deki tam değerle 6.106,55 çıkıyor olmalı.
    /// Excel'den tam BOM değeri alınınca bu test ve yukarıdaki satır 6.106,55'e güncellenecek.
    /// </summary>
    [Fact]
    public void Plc_KdvHaric_ReferansSapmasi()
    {
        var r = CostCalculator.Calculate(Plc, PlcBom, Defaults);
        Assert.Equal(6106.55535m, decimal.Round(r.PriceExclVat, 5));
        Assert.InRange(r.PriceExclVat - 6106.55m, 0m, 0.01m); // referanstan en fazla 1 kuruş fark
    }

    [Fact]
    public void KartOkuyucu_AraAdimlar_ExcelSatirlariylaAyni()
    {
        var r = CostCalculator.Calculate(KartOkuyucu, KartOkuyucuBom, Defaults);

        Assert.Equal(102.194m, r.PcbUnitPriceTry);                  // B9
        Assert.Equal(722.026m, r.MaterialTotal);                    // B20
        Assert.Equal(17328.624m, r.MaterialOrderInclVat);           // B21
        Assert.Equal(150m, r.MaterialShipping);                     // B22 (elle)
        Assert.Equal(0m, r.MaterialShippingCalculated);             // eşik üstü: kural 0 derdi
        Assert.True(r.MaterialShippingIsManual);
        Assert.Equal(25m, r.CostPcbFixedAndShippingSpread);         // B27
        Assert.Equal(7.5m, r.CostMaterialShippingSpread);           // B28
        Assert.Equal(1196.72m, r.DirectCost);                       // B32
        Assert.Equal(299.18m, r.HiddenCost);                        // B33
        Assert.Equal(1495.90m, r.TotalCost);                        // B34 (tam, yuvarlamasız)
        Assert.Equal(29918m, r.TotalOrderCost);                     // B35
        Assert.Equal(2692.62m, r.PriceExclVat);                     // B37
        Assert.Equal(3231.144m, r.PriceInclVat);                    // B39
        Assert.Equal(53852.4m, r.SalesTotalExclVat);                // B43
        Assert.Equal(64622.88m, r.SalesTotalInclVat);               // B44
    }

    [Fact]
    public void ElleKargoYoksa_EsikUstundeKargoSifir()
    {
        var r = CostCalculator.Calculate(KartOkuyucu with { MaterialShippingManual = null }, KartOkuyucuBom, Defaults);
        Assert.Equal(0m, r.MaterialShipping);
        Assert.Equal(1486.53m, R2(r.TotalCost));
    }

    [Fact]
    public void ElleKargoSifir_GecerliDegerdir()
    {
        // Eşik altında kalan bir sipariş: kural 150 der, elle 0 girilmiş → 0 kullanılır.
        var cheap = P10 with { Quantity = 1, MaterialShippingManual = 0m };
        var r = CostCalculator.Calculate(cheap, 100m, Defaults);
        Assert.Equal(0m, r.MaterialShipping);
        Assert.Equal(150m, r.MaterialShippingCalculated);
    }

    [Theory]
    [InlineData(1250, 0)]     // 1250 × 1 × 1,2 = 1500 → eşik dahil (>=) → kargo yok
    [InlineData(1249.99, 150)] // 1499,988 → eşik altı → 150
    public void KargoEsigi_BuyukEsitKullanir(decimal material, decimal expectedShipping)
    {
        var r = CostCalculator.Calculate(P10 with { Quantity = 1 }, material, Defaults);
        Assert.Equal(expectedShipping, r.MaterialShipping);
    }

    [Fact]
    public void SatisUzerindenMarj_MaliyetBolu1EksiMarj()
    {
        var a = Defaults with { MarginMethod = MarginMethod.OnPrice };
        var r = CostCalculator.Calculate(P10 with { Margin = 0.40m }, P10Bom, a);
        Assert.Equal(r.TotalCost / 0.60m, r.PriceExclVat);
    }

    [Fact]
    public void SatisUzerindenMarj_YuzdeYuzVeUstu_Hata()
    {
        var a = Defaults with { MarginMethod = MarginMethod.OnPrice };
        var ex = Assert.Throws<PricingValidationException>(() =>
            CostCalculator.Calculate(P10 with { Margin = 1m }, P10Bom, a));
        Assert.Contains(ex.Issues, i => i.Field == nameof(ProductInputs.Margin));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void AdetSifirVeyaNegatif_Hata(int qty)
    {
        Assert.Throws<PricingValidationException>(() =>
            CostCalculator.Calculate(P10 with { Quantity = qty }, P10Bom, Defaults));
    }

    [Fact]
    public void KurSifir_Hata()
    {
        Assert.Throws<PricingValidationException>(() =>
            CostCalculator.Calculate(P10, P10Bom, Defaults with { UsdTry = 0m }));
    }

    [Fact]
    public void MarjSifir_UyariAmaHesaplanir()
    {
        var issues = CostCalculator.Validate(P10 with { Margin = 0m }, Defaults);
        Assert.All(issues, i => Assert.Equal(IssueSeverity.Warning, i.Severity));
        var r = CostCalculator.Calculate(P10 with { Margin = 0m }, P10Bom, Defaults);
        Assert.Equal(r.TotalCost, r.PriceExclVat);
    }

    /// <summary>Bölüm 11 tutarlılık testi: adet override = 20, ürünün kendi sonucuyla aynı olmalı.</summary>
    [Fact]
    public void AdetOverride20_UrununKendiSonucuylaAyni()
    {
        var own = CostCalculator.Calculate(P10, P10Bom, Defaults);
        var overridden = CostCalculator.Calculate(P10 with { Quantity = 999 }, P10Bom, Defaults, quantityOverride: 20);
        Assert.Equal(own, overridden);
    }

    /// <summary>Bölüm 15 adet–fiyat tablosu (P10, kademeli parça fiyatı yok).</summary>
    [Theory]
    [InlineData(5, 1617.99, 3494.86)]
    [InlineData(10, 1555.49, 3359.86)]
    [InlineData(20, 1524.24, 3292.36)]
    [InlineData(50, 1505.49, 3251.86)]
    [InlineData(100, 1499.24, 3238.36)]
    public void Bolum15_AdetFiyatTablosu_P10(int qty, decimal unitCost, decimal priceIncl)
    {
        var r = CostCalculator.Calculate(P10, P10Bom, Defaults, quantityOverride: qty);
        Assert.Equal(unitCost, R2(r.TotalCost));
        Assert.Equal(priceIncl, R2(r.PriceInclVat));
    }
}

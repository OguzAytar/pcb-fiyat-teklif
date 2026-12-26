using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.Tests;

/// <summary>BOM eşleştirme (bölüm 7), MOQ (bölüm 13–14) ve kademeli fiyat (bölüm 17).</summary>
public class BomTests
{
    [Theory]
    [InlineData("C_0805_2012Metric", "C_0805")]
    [InlineData("SOIC-8_3.9x4.9mm_P1.27mm", "SOIC-8_3.9x4.9mm")]
    [InlineData("R_0603", "R_0603")]
    [InlineData("TestPoint", "TestPoint")]
    [InlineData("Capacitor_SMD:C_0805_2012Metric", "C_0805")]                 // KiCad şema BOM: Kütüphane:AyakIzi
    [InlineData("Package_TO_SOT_SMD:SOT-23-6", "SOT-23-6")]
    [InlineData("Diode_SMD:D_SMA", "D_SMA")]
    [InlineData("LED_SMD:LED_0805_2012Metric", "LED_0805")]
    [InlineData(" Capacitor_THT:CP_Radial_D10.0mm_P5.00mm ", "CP_Radial")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Kilif_AyakIzininIlkIkiParcasi(string? footprint, string expected) =>
        Assert.Equal(expected, PartKey.PackageFromFootprint(footprint));

    [Fact]
    public void Anahtar_ValueTrimlenir() =>
        Assert.Equal("10uF|C_0805", PartKey.Create("  10uF ", "C_0805"));

    /// <summary>Excel MATCH büyük/küçük harf duyarsızdır: PLC BOM'undaki "10k" parça veritabanındaki "10K" ile eşleşir.</summary>
    [Fact]
    public void Eslesme_BuyukKucukHarfDuyarsiz_ExcelGibi()
    {
        var catalog = new PartCatalog([new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.1m }]);
        var r = BomMatcher.Match([new BomLine { Value = "10k", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 }],
            catalog, 1, 0.2m);
        Assert.Equal(PartMatchType.Exact, r.Lines[0].Status);
        Assert.Equal(1, PartUsage.CountByKey([new FiyatHesaplama.Core.Domain.Product { Bom = [new BomLine { Value = "10k", Footprint = "R_0805_x" }] }])["10K|R_0805"]);
    }

    /// <summary>Kılıfı ikiden çok parçalı kayda ("LED_Panel_320x160") ilk iki parça kuralı ulaşamaz; tam ayak izi adıyla bağlanır.</summary>
    [Theory]
    [InlineData("LED_Panel_320x160")]
    [InlineData("led_panel_320X160")]
    [InlineData("Display:LED_Panel_320x160")]
    public void Eslesme_KilifiTamAyakIziOlanKayit(string footprint)
    {
        var part = new Part { Value = "P10", Package = "LED_Panel_320x160", UnitPrice = 309.95m };
        var catalog = new PartCatalog([part]);
        var line = new BomLine { Value = "P10", Footprint = footprint, QuantityPerBoard = 2 };

        var r = BomMatcher.Match([line], catalog, 1, 0.2m);

        Assert.Equal(PartMatchType.Exact, r.Lines[0].Status);
        Assert.Equal("LED_Panel_320x160", r.Lines[0].Package, ignoreCase: true);
        Assert.Equal(619.90m, r.Summary.PricedTotal);
        Assert.Equal(1, PartUsage.CountByPart([new FiyatHesaplama.Core.Domain.Product { Bom = [line] }], catalog)[part.Id]);
        // Başka ölçü aynı parça değildir: kısaltılmış kılıf üzerinden yanlış fiyat gelmesin.
        Assert.Null(catalog.Resolve(line with { Footprint = "LED_Panel_160x160" }).Primary);
    }

    /// <summary>Şartname kuralı (ilk iki parça) önceliklidir: bugün eşleşen satır, tam adlı ikinci bir kayıt yüzünden fiyat değiştirmez.</summary>
    [Fact]
    public void Eslesme_IlkIkiParcaKuraliTamAyakIzindenOnce()
    {
        var standard = new Part { Value = "100nF", Package = "C_0805", UnitPrice = 1m };
        var catalog = new PartCatalog([new Part { Value = "100nF", Package = "C_0805_2012Metric", UnitPrice = 9m }, standard]);
        var resolved = catalog.Resolve(new BomLine { Value = "100nF", Footprint = "C_0805_2012Metric" });
        Assert.Equal(standard.Id, resolved.Primary!.Id);
        Assert.Equal("C_0805", resolved.Package);
    }

    /// <summary>Excel: eşleşme türü boş olan parça fiyatlı olsa bile satır "Yok" sayılır ve toplama girmez.</summary>
    [Fact]
    public void EslesmeTuruBelirtilmemis_SatirYok()
    {
        var catalog = new PartCatalog([new Part { Value = "X", UnitPrice = 5m, MatchType = PartMatchType.None }]);
        var r = BomMatcher.Match([new BomLine { Value = "X", QuantityPerBoard = 1 }], catalog, 1, 0.2m);
        Assert.Equal(PartMatchType.None, r.Lines[0].Status);
        Assert.Equal(0m, r.Summary.PricedTotal);
        Assert.Equal(1, r.Summary.UnpricedCount);
    }

    private static readonly PartCatalog Catalog = new([
        new Part { Value = "10uF", Package = "C_0805", UnitPrice = 1.50m, MatchType = PartMatchType.Exact, OzdisanCode = "OZ-1" },
        new Part { Value = "MAX485ED-HTC", Package = "SOIC-8_3.9x4.9mm", UnitPrice = 12.00m, MatchType = PartMatchType.Approximate },
        new Part { Value = "LED", Package = "LED_0603", UnitPrice = 0.80m, MatchType = PartMatchType.Estimated },
        new Part { Value = "Fiyatsız", Package = "X_1", UnitPrice = null },
    ]);

    [Fact]
    public void Eslesme_TurlerVeOzetler()
    {
        BomLine[] lines =
        [
            new() { Ref = "C1, C2", Value = "10uF", Footprint = "C_0805_2012Metric", QuantityPerBoard = 2 },
            new() { Ref = "U1", Value = "MAX485ED-HTC", Footprint = "SOIC-8_3.9x4.9mm_P1.27mm", QuantityPerBoard = 1 },
            new() { Ref = "D1", Value = "LED", Footprint = "LED_0603_1608Metric", QuantityPerBoard = 3 },
            new() { Ref = "X1", Value = "Fiyatsız", Footprint = "X_1_abc", QuantityPerBoard = 1 },   // kayıt var, fiyat yok
            new() { Ref = "J1", Value = "Conn", Footprint = "Conn_01x04", QuantityPerBoard = 1 },  // kayıt yok
        ];

        var r = BomMatcher.Match(lines, Catalog, boardQuantity: 20, vatRate: 0.20m);

        Assert.Equal([PartMatchType.Exact, PartMatchType.Approximate, PartMatchType.Estimated, PartMatchType.None, PartMatchType.None],
            r.Lines.Select(l => l.Status));
        Assert.Equal(3.00m, r.Lines[0].LineTotalExclVat);
        Assert.Equal(3.60m, r.Lines[0].LineTotalInclVat);
        Assert.NotNull(r.Lines[3].Part);   // kayıt bulundu ama fiyatsız → yine "Yok"

        Assert.Equal(3.00m, r.Summary.ExactTotal);
        Assert.Equal(12.00m, r.Summary.ApproximateTotal);
        Assert.Equal(2.40m, r.Summary.EstimatedTotal);
        Assert.Equal(17.40m, r.Summary.PricedTotal);       // Tam + Yaklaşık + Tahmini
        Assert.Equal(2, r.Summary.UnpricedCount);
    }

    [Fact]
    public void Katalog_TekrarEdenAnahtar_IlkKayitKullanilirVeRaporlanir()
    {
        var c = new PartCatalog([
            new Part { Value = "1k", Package = "R_0603", UnitPrice = 1m },
            new Part { Value = "1k ", Package = "R_0603", UnitPrice = 2m },
        ]);
        Assert.Equal(1m, c.Find("1k|R_0603")!.UnitPrice);
        Assert.Equal(["1k|R_0603"], c.DuplicateKeys);
    }

    /// <summary>Bölüm 14 ihtiyaç örneğindeki "Alınacak" sütunu.</summary>
    [Theory]
    [InlineData(30, 1, 100, 100)]  // A
    [InlineData(12, 5, 5, 15)]     // B
    [InlineData(3, 1, 1, 3)]       // C
    [InlineData(0, 1, 1, 0)]       // D
    [InlineData(3, 10, 4, 12)]     // E
    [InlineData(-5, 10, 4, 0)]
    public void Bolum13_AlinacakAdet(int net, int moq, int multiple, int expected) =>
        Assert.Equal(expected, OrderQuantity.RoundUp(net, moq, multiple));

    private static Part TieredPart(int moq = 1) => new()
    {
        Value = "R",
        Package = "R_0603",
        MinimumOrderQuantity = moq,
        PriceBreaks = [new(10, 0.40m), new(1, 0.85m), new(100, 0.12m)], // sırasız da verilebilir
    };

    /// <summary>Bölüm 17 doğrulama: kartta 2 adet.</summary>
    [Theory]
    [InlineData(1, 3, 6, 0.85)]
    [InlineData(1, 20, 40, 0.40)]
    [InlineData(1, 50, 100, 0.12)]
    [InlineData(10, 3, 10, 0.40)]   // MOQ 10 → miktar 10 → 10+ kademesi
    public void Bolum17_KademeSecimi(int moq, int boards, int tierQty, decimal price)
    {
        var s = PartPricing.ForProduct(TieredPart(moq), quantityPerBoard: 2, boardQuantity: boards);
        Assert.Equal(tierQty, s.TierQuantity);
        Assert.Equal(price, s.UnitPrice);
        Assert.False(s.BelowSmallestTier);
    }

    [Fact]
    public void Bolum17_HicbirKademeUymazsa_EnKucukVeUyari()
    {
        var part = new Part { Value = "U", PriceBreaks = [new(10, 5m), new(100, 3m)] };
        var s = PartPricing.ForPurchase(part, 4);
        Assert.Equal(5m, s.UnitPrice);
        Assert.True(s.BelowSmallestTier);
    }

    [Fact]
    public void Bolum17_KademeYoksa_BirimFiyat_EskiDavranis()
    {
        var s = PartPricing.ForProduct(new Part { Value = "U", UnitPrice = 7m }, 1, 3);
        Assert.Equal(7m, s.UnitPrice);
        Assert.Null(s.Tier);
    }

    [Fact]
    public void Bolum17_BomAdedeGoreFiyatlanir()
    {
        var catalog = new PartCatalog([TieredPart()]);
        BomLine[] lines = [new() { Value = "R", Footprint = "R_0603_1608Metric", QuantityPerBoard = 2 }];

        Assert.Equal(1.70m, BomMatcher.Match(lines, catalog, 3, 0.2m).Summary.PricedTotal);   // 2 × 0,85
        Assert.Equal(0.24m, BomMatcher.Match(lines, catalog, 50, 0.2m).Summary.PricedTotal);  // 2 × 0,12
    }
}

using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>prompt.md bölüm 11: teklif / sepet hesabı, durum akışı ve fiyat dondurma.</summary>
public class QuoteTests
{
    // Bölüm 8 ürünleri, BOM malzemesi tek bir satırla (birim fiyat = bölüm 8'deki BOM toplamı) kurulur.
    private static readonly Product P10Product = WithBom(P10, "P10BOM");
    private static readonly Product YukleyiciProduct = WithBom(Yukleyici, "YUKBOM");

    private static readonly PartCatalog Catalog = new([
        new Part { Value = "P10BOM", Package = "PKG_A", UnitPrice = P10Bom },
        new Part { Value = "YUKBOM", Package = "PKG_A", UnitPrice = YukleyiciBom },
    ]);

    private static Product WithBom(ProductInputs inputs, string value) => new()
    {
        Inputs = inputs,
        Bom = [new BomLine { Value = value, Footprint = "PKG_A_1", QuantityPerBoard = 1 }],
    };

    private static Product? Find(Guid id) =>
        new[] { P10Product, YukleyiciProduct }.FirstOrDefault(p => p.Id == id);

    /// <summary>Bölüm 11 örneği: 5 × P10 (%10 satır iskontosu) + 10 × YÜKLEYİCİ, hedef genel toplam 45.000.</summary>
    private static Quote ExampleQuote() => new()
    {
        Number = "TKL-2026-0001",
        Date = new DateOnly(2026, 12, 13),
        Lines =
        [
            new QuoteLine { ProductId = P10Product.Id, Quantity = 5, Discount = new DiscountSetting(DiscountMode.Percent, 0.10m) },
            new QuoteLine { ProductId = YukleyiciProduct.Id, Quantity = 10 },
        ],
        BasketDiscount = new DiscountSetting(DiscountMode.TargetPrice, 45000m),
    };

    private static QuotePricing PriceExample() => QuotePricingService.Price(ExampleQuote(), Find, Catalog, Defaults);

    [Fact]
    public void Satirlar_SatirAdediyleBastanHesaplanir()
    {
        var lines = PriceExample().Lines;

        var p10 = lines[0].Values!;
        Assert.Equal(1617.99m, R2(p10.UnitCost));
        Assert.Equal(3494.86m, R2(p10.UnitPriceInclVat));
        Assert.Equal(3145.37m, R2(p10.DiscountedUnitPrice));
        Assert.Equal(15726.85m, R2(p10.LineTotalInclVat));

        var yuk = lines[1].Values!;
        Assert.Equal(1154.52m, R2(yuk.UnitCost));
        Assert.Equal(3047.92m, R2(yuk.UnitPriceInclVat));
        Assert.Equal(3047.92m, R2(yuk.DiscountedUnitPrice));
        Assert.Equal(30479.23m, R2(yuk.LineTotalInclVat));
    }

    [Fact]
    public void SepetToplamlari_Bolum11Ornegi()
    {
        var t = PriceExample().Totals;

        Assert.Equal(46206.08m, R2(t.SubtotalInclVat));
        Assert.Equal(1206.08m, R2(t.BasketDiscount.Amount));
        Assert.Equal(0.0261m, Math.Round(t.BasketDiscount.Percent, 4));
        Assert.Equal(45000.00m, R2(t.GrandTotalInclVat));
        Assert.Equal(37500.00m, R2(t.GrandTotalExclVat));
        Assert.Equal(7500.00m, R2(t.Vat));
        Assert.Equal(19635.11m, R2(t.TotalCost));
        Assert.Equal(17864.89m, R2(t.Profit));
        Assert.True(t.IsComplete);
    }

    [Fact]
    public void TekSatir20Adet_UrunSonucuylaAyni()
    {
        var quote = new Quote { Lines = [new QuoteLine { ProductId = P10Product.Id, Quantity = 20 }] };
        var line = QuotePricingService.Price(quote, Find, Catalog, Defaults).Lines[0];
        var product = ProductPricingService.Price(P10Product, Catalog, Defaults);

        Assert.Equal(product.Cost!.TotalCost, line.Values!.UnitCost);
        Assert.Equal(product.Cost.PriceInclVat, line.Values.UnitPriceInclVat);
        Assert.Equal(product.Cost.SalesTotalInclVat, line.Values.LineTotalInclVat);
        Assert.False(line.QuantityDiffersFromProduct);
    }

    [Fact]
    public void AdetFarkliysa_UrununKendiFiyatiBilgiOlarakVerilir()
    {
        var line = PriceExample().Lines[0];
        Assert.True(line.QuantityDiffersFromProduct);
        Assert.Equal(20, line.ProductQuantity);
        Assert.Equal(3292.36m, R2(line.ProductUnitPriceInclVat!.Value));   // "20 adette 3.292,36 → 5 adette 3.494,86"
    }

    [Fact]
    public void SilinmisUrun_SatirHataVerir_ToplamEksik()
    {
        var quote = ExampleQuote() with { Lines = [.. ExampleQuote().Lines, new QuoteLine { ProductId = Guid.NewGuid() }] };
        var pricing = QuotePricingService.Price(quote, Find, Catalog, Defaults);

        Assert.NotNull(pricing.Lines[2].Error);
        Assert.False(pricing.Totals.IsComplete);
        Assert.Equal(46206.08m, R2(pricing.Totals.SubtotalInclVat));   // hesaplanabilen satırlar toplanır
    }

    [Fact]
    public void SepetIskontosu_EnDusukSatirMarjininAltinaInerse_Kritik()
    {
        // Bölüm 11 örneği: sepet kâr oranı %91, en düşük satır (P10, %10 iskontolu) %62 → uyarı yok.
        Assert.False(PriceExample().Totals.BelowLowestLineMargin);

        // Hedef 30.000: kâr hâlâ pozitif ama oran (%27) P10 satırının altına iner.
        var deep = ExampleQuote() with { BasketDiscount = new DiscountSetting(DiscountMode.TargetPrice, 30000m) };
        var t = QuotePricingService.Price(deep, Find, Catalog, Defaults).Totals;
        Assert.True(t.Profit > 0);
        Assert.True(t.BelowLowestLineMargin);
        Assert.True(t.IsCritical);

        var noBasket = QuotePricingService.Price(ExampleQuote() with { BasketDiscount = DiscountSetting.None }, Find, Catalog, Defaults);
        Assert.False(noBasket.Totals.BelowLowestLineMargin);
    }

    [Fact]
    public void Zarar_KarNegatifseLoss()
    {
        var quote = ExampleQuote() with { BasketDiscount = new DiscountSetting(DiscountMode.TargetPrice, 10000m) };
        var t = QuotePricingService.Price(quote, Find, Catalog, Defaults).Totals;
        Assert.Equal(MarginLevel.Loss, t.Level);
        Assert.True(t.Profit < 0);
    }

    // ------------------------------------------------------------ durum akışı ve dondurma

    private static readonly DateTime Now = new(2026, 12, 13, 10, 0, 0);

    [Fact]
    public void Gonderildi_FiyatlarDondurulur_SonrakiDegisiklikEtkilemez()
    {
        var sent = QuoteWorkflow.Transition(ExampleQuote(), QuoteStatus.Sent, Find, Catalog, Defaults, Now);
        Assert.True(sent.IsFrozen);
        Assert.False(sent.IsEditable);

        // Kur ve KDV değişti, ürünler silindi: gönderilmiş teklif aynı kalmalı.
        var changed = Defaults with { UsdTry = 60m, VatRate = 0.10m };
        var later = QuotePricingService.Price(sent, _ => null, new PartCatalog([]), changed);

        Assert.Equal(45000.00m, R2(later.Totals.GrandTotalInclVat));
        Assert.Equal(37500.00m, R2(later.Totals.GrandTotalExclVat));   // snapshot KDV'si (%20) kullanılır
        Assert.Equal(3494.86m, R2(later.Lines[0].Values!.UnitPriceInclVat));
        Assert.Equal(Defaults, later.Assumptions);
    }

    [Fact]
    public void Taslak_Canlidir()
    {
        var draft = ExampleQuote() with { BasketDiscount = DiscountSetting.None };
        var before = QuotePricingService.Price(draft, Find, Catalog, Defaults).Totals.SubtotalInclVat;
        var after = QuotePricingService.Price(draft, Find, Catalog, Defaults with { UsdTry = 60m }).Totals.SubtotalInclVat;
        Assert.True(after > before);
    }

    [Theory]
    [InlineData(QuoteStatus.Draft, QuoteStatus.Sent, true)]
    [InlineData(QuoteStatus.Sent, QuoteStatus.Approved, true)]
    [InlineData(QuoteStatus.Approved, QuoteStatus.Produced, true)]
    [InlineData(QuoteStatus.Draft, QuoteStatus.Approved, false)]
    [InlineData(QuoteStatus.Sent, QuoteStatus.Draft, false)]
    [InlineData(QuoteStatus.Produced, QuoteStatus.Cancelled, true)]
    [InlineData(QuoteStatus.Cancelled, QuoteStatus.Cancelled, false)]
    public void IzinliGecisler(QuoteStatus from, QuoteStatus to, bool allowed) =>
        Assert.Equal(allowed, QuoteWorkflow.CanTransition(from, to));

    [Fact]
    public void HesaplanamayanSatirVarsa_GonderilemezAmaIptalEdilebilir()
    {
        var quote = ExampleQuote() with { Lines = [new QuoteLine { ProductId = Guid.NewGuid() }] };
        Assert.Throws<InvalidOperationException>(() =>
            QuoteWorkflow.Transition(quote, QuoteStatus.Sent, Find, Catalog, Defaults, Now));

        var cancelled = QuoteWorkflow.Transition(quote, QuoteStatus.Cancelled, Find, Catalog, Defaults, Now);
        Assert.Equal(QuoteStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.IsFrozen);
    }

    [Fact]
    public void BosTeklif_Gonderilemez() =>
        Assert.Throws<InvalidOperationException>(() =>
            QuoteWorkflow.Transition(new Quote(), QuoteStatus.Sent, Find, Catalog, Defaults, Now));

    [Fact]
    public void KopyalaYeniTaslak_GuncelFiyatlarlaAcilir()
    {
        var sent = QuoteWorkflow.Transition(ExampleQuote() with { ValidUntil = new DateOnly(2026, 12, 23) },
            QuoteStatus.Sent, Find, Catalog, Defaults, Now);
        var copy = QuoteWorkflow.CopyAsDraft(sent, "TKL-2027-0001", new DateOnly(2027, 1, 5));

        Assert.Equal(QuoteStatus.Draft, copy.Status);
        Assert.Null(copy.Snapshot);
        Assert.NotEqual(sent.Id, copy.Id);
        Assert.NotEqual(sent.Lines[0].Id, copy.Lines[0].Id);
        Assert.Equal(new DateOnly(2027, 1, 15), copy.ValidUntil);   // 10 günlük geçerlilik korunur
        Assert.Equal(sent.BasketDiscount, copy.BasketDiscount);
    }

    [Fact]
    public void TeklifNumarasi_YilBazindaArtar()
    {
        string[] existing = ["TKL-2026-0001", "TKL-2026-0007", "TKL-2025-0042", "elle-yazilmis"];
        Assert.Equal("TKL-2026-0008", QuoteNumbering.Next(existing, 2026));
        Assert.Equal("TKL-2027-0001", QuoteNumbering.Next(existing, 2027));
    }
}

using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Pricing;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

public class ProductPricingServiceTests
{
    private static readonly PartCatalog Catalog = new([
        new Part { Value = "R", Package = "R_0603", PriceBreaks = [new(1, 0.85m), new(10, 0.40m), new(100, 0.12m)] },
    ]);

    private static Product WithBom(int quantity) => new()
    {
        Inputs = P10 with { Quantity = quantity },
        Bom = [new BomLine { Value = "R", Footprint = "R_0603_1608Metric", QuantityPerBoard = 2 }],
    };

    [Fact]
    public void BomToplami_MaliyeteGirer()
    {
        var p = ProductPricingService.Price(WithBom(20), Catalog, Defaults);
        Assert.Equal(0.80m, p.Bom.Summary.PricedTotal);               // 40 adet → 10+ kademesi
        Assert.Equal(0.80m, p.Cost!.BomMaterial);
    }

    [Fact]
    public void AdetOverride_KademeyiDeDegistirir()
    {
        var p = ProductPricingService.Price(WithBom(20), Catalog, Defaults, quantityOverride: 50);
        Assert.Equal(0.24m, p.Bom.Summary.PricedTotal);               // 100 adet → 100+ kademesi
        Assert.Equal(50, p.Cost!.Quantity);
    }

    [Fact]
    public void Iskonto_VeMarj_Hesaplanir()
    {
        var product = new Product { Inputs = KartOkuyucu, Discount = new DiscountSetting(DiscountMode.TargetPrice, 3000m) };
        var withBom = ProductPricingService.Price(product, new PartCatalog([]), Defaults);
        Assert.NotNull(withBom.Margin);
        Assert.Equal(3000m * withBom.Quantity, withBom.DiscountedTotal);
    }

    /// <summary>Dolar karşılığı nihai (iskontolu) fiyattan ve hesaptaki kurdan gelir.</summary>
    [Fact]
    public void DolarKarsiligi_IskontoluFiyatBoluKur()
    {
        var product = new Product { Inputs = KartOkuyucu, Discount = new DiscountSetting(DiscountMode.TargetPrice, 3000m) };
        var usd = ProductPricingService.Price(product, new PartCatalog([]), Defaults with { UsdTry = 50m }).Usd!;

        Assert.Equal(50m, usd.Rate);
        Assert.Equal(60m, usd.UnitInclVat);                          // 3000 / 50
        Assert.Equal(50m, usd.UnitExclVat);                          // 2500 / 50
        Assert.Equal(60m * KartOkuyucu.Quantity, usd.OrderInclVat);
        Assert.Equal(50m * KartOkuyucu.Quantity, usd.OrderExclVat);
    }

    /// <summary>İskonto yoksa KDV hariç birim fiyat, şartnamedeki Fiyat_KDVhariç_USD (Excel B40) ile aynıdır.</summary>
    [Fact]
    public void DolarKarsiligi_IskontoYoksa_ExcelDegeriyleAyni()
    {
        var p = ProductPricingService.Price(WithBom(20), Catalog, Defaults);
        Assert.Equal(p.Cost!.PriceExclVatUsd, p.Usd!.UnitExclVat, precision: 10);
    }

    [Fact]
    public void HataliGirdi_MaliyetNull_SorunlarRaporlanir()
    {
        var p = ProductPricingService.Price(WithBom(0), Catalog, Defaults);
        Assert.True(p.HasErrors);
        Assert.Null(p.Cost);
        Assert.Null(p.Usd);
        Assert.Contains(p.Issues, i => i.Field == nameof(P10.Quantity));
    }

    [Fact]
    public void Kopyala_YeniKimlikler()
    {
        var original = WithBom(20);
        var copy = original.Duplicate("Kopya", 5);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.NotEqual(original.Bom[0].Id, copy.Bom[0].Id);
        Assert.Equal("Kopya", copy.Name);
        Assert.Equal(original.Bom[0].Value, copy.Bom[0].Value);
    }

    [Fact]
    public void ParcaKullanimSayisi()
    {
        Product[] products = [WithBom(20), WithBom(5)];
        Assert.Equal(2, PartUsage.CountByKey(products)["R|R_0603"]);
    }
}

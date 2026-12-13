using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>
/// Alternatif parçalar: aynı Değer + Kılıf'ta marka kayıtları (ana + alternatif), elle bağlanan muadiller,
/// ürün ve teklif düzeyinde onay. Onay yoksa her şey eskisi gibi ana kayıtla hesaplanır.
/// </summary>
public class AlternativePartTests
{
    private const string Pkg = "SOIC-8_3.9x4.9mm";

    // MAX3485ESA+ (Maxim, ana) ↔ aynı anahtarda Analog kaydı ↔ elle: MAX3485ESA ↔ elle: ST3485EB (zincir).
    private static readonly Part EsaPlus = new() { Value = "MAX3485ESA+", Package = Pkg, UnitPrice = 40m, Manufacturer = "Maxim" };
    private static readonly Part EsaPlusAnalog = new() { Value = "MAX3485ESA+", Package = Pkg, UnitPrice = 35m, Manufacturer = "Analog", IsPrimary = false };
    private static readonly Part Esa = new() { Value = "MAX3485ESA", Package = Pkg, UnitPrice = 30m, LinkedAlternativeIds = [EsaPlus.Id] };
    private static readonly Part St = new() { Value = "ST3485EB", Package = Pkg, UnitPrice = 20m, LinkedAlternativeIds = [Esa.Id] };
    private static readonly Part Resistor = new() { Value = "10K", Package = "R_0805", UnitPrice = 0.1m };

    private static readonly BomLine Line = new() { Ref = "U1", Value = "MAX3485ESA+", Footprint = Pkg + "_P1.27mm", QuantityPerBoard = 2 };

    private static PartCatalog Catalog(params Part[] extra) => new([EsaPlus, EsaPlusAnalog, Esa, St, Resistor, .. extra]);

    [Fact]
    public void Katalog_AnaKayitIleEsler_AlternatiflerGecisliVeIkiYonlu()
    {
        var catalog = Catalog();

        Assert.Equal(EsaPlus.Id, catalog.Find(EsaPlus.Key)!.Id);               // aynı anahtarda iki kayıt: ana
        Assert.Empty(catalog.DuplicateKeys);                                       // tek ana → uyarı yok
        Assert.Equal([EsaPlusAnalog.Id, Esa.Id, St.Id], catalog.Alternatives(EsaPlus).Select(p => p.Id).OrderBy(Order));
        Assert.Contains(catalog.Alternatives(St), p => p.Id == EsaPlus.Id);       // bağ yalnızca bir tarafta, iki yönlü
        Assert.Empty(catalog.Alternatives(Resistor));
        Assert.True(catalog.AreAlternatives(St.Id, EsaPlusAnalog.Id));
        Assert.False(catalog.AreAlternatives(St.Id, Resistor.Id));
        Assert.Equal(5, catalog.Parts.Count());                                    // malzeme ihtiyacı alternatifleri de bulur

        // İki "ana" aynı anahtarda: belirsiz, ilki kullanılır ve uyarılır (eski veri davranışı).
        Assert.Equal([EsaPlus.Key], new PartCatalog([EsaPlus, EsaPlusAnalog with { IsPrimary = true }]).DuplicateKeys);

        static int Order(Guid id) => id == EsaPlusAnalog.Id ? 0 : id == Esa.Id ? 1 : 2;
    }

    [Fact]
    public void Cozumleme_TeklifOnayi_UrunOnayindanOnce_GecersizOnayYokSayilir()
    {
        var catalog = Catalog();
        Assert.Equal(EsaPlus.Id, catalog.Resolve(Line).Effective!.Id);
        Assert.False(catalog.Resolve(Line).IsSubstitute);

        var productLevel = Line with { SubstitutePartId = Esa.Id };
        Assert.Equal(Esa.Id, catalog.Resolve(productLevel).Effective!.Id);
        Assert.True(catalog.Resolve(productLevel).IsSubstitute);

        // Teklif onayı ürünün kullandığı parçanın (ESA) yerine geçer.
        var quote = new Dictionary<Guid, Guid> { [Esa.Id] = St.Id };
        Assert.Equal(St.Id, catalog.Resolve(productLevel, quote).Effective!.Id);

        // Alternatif olmayan parçaya onay (ör. bağ kaldırıldı ya da yanlış veri): ana kayda dönülür.
        Assert.Equal(EsaPlus.Id, catalog.Resolve(Line with { SubstitutePartId = Resistor.Id }).Effective!.Id);
        Assert.Equal(EsaPlus.Id, catalog.Resolve(Line, new Dictionary<Guid, Guid> { [EsaPlus.Id] = Resistor.Id }).Effective!.Id);
        Assert.Equal(EsaPlus.Id, catalog.Resolve(Line with { SubstitutePartId = Guid.NewGuid() }).Effective!.Id);   // silinmiş
    }

    [Fact]
    public void Maliyet_UrunOnayiFiyattaKullanilir_OnaysizEskisiGibi()
    {
        var catalog = Catalog();
        var plain = BomMatcher.Match([Line], catalog, 20, 0.20m);
        Assert.Equal(80m, plain.Summary.PricedTotal);                              // 2 × 40 (ana)

        var substituted = BomMatcher.Match([Line with { SubstitutePartId = Esa.Id }], catalog, 20, 0.20m);
        Assert.Equal(60m, substituted.Summary.PricedTotal);                        // 2 × 30
        Assert.True(substituted.Lines[0].IsSubstitute);

        var product = new Product { Inputs = P10, Bom = [Line] };
        var normal = Core.Pricing.ProductPricingService.Price(product, catalog, Defaults);
        var withQuote = Core.Pricing.ProductPricingService.Price(product, catalog, Defaults, null, null,
            new Dictionary<Guid, Guid> { [EsaPlus.Id] = St.Id });
        Assert.True(withQuote.Cost!.TotalCost < normal.Cost!.TotalCost);          // yalnızca iç maliyet farkı için
    }

    [Fact]
    public void MalzemeIhtiyaci_TeklifOnayiStokVeRezervasyonuAlternatiftenDuser()
    {
        var catalog = Catalog();
        var product = new Product { Inputs = P10, Bom = [Line] };
        var quote = new Quote
        {
            Number = "TKL-1", Status = QuoteStatus.Approved,
            Lines = [new QuoteLine { ProductId = product.Id, Quantity = 10, Substitutions = new Dictionary<Guid, Guid> { [EsaPlus.Id] = Esa.Id } }],
        };
        Product? Find(Guid id) => id == product.Id ? product : null;

        var gross = MaterialRequirementService.Gross(Demand.FromQuote(quote, Find), catalog).ByPart;
        Assert.Equal(20, gross[Esa.Id]);
        Assert.False(gross.ContainsKey(EsaPlus.Id));

        Assert.Equal(20, MaterialRequirementService.Reservations([quote], Find, catalog)[quote.Id][Esa.Id]);

        var consumption = MaterialRequirementService.ProductionConsumption(quote, Find, catalog, new DateTime(2026, 12, 14));
        Assert.Equal(Esa.Id, Assert.Single(consumption).PartId);

        var result = MaterialRequirementService.Calculate(Demand.FromQuote(quote, Find).ToList(), catalog,
            new Dictionary<Guid, int> { [Esa.Id] = 50 }, new Dictionary<Guid, IReadOnlyDictionary<Guid, int>>(), Defaults);
        Assert.Equal(0, Assert.Single(result.Lines).Net);                          // stoktaki alternatif yeterli
    }

    [Fact]
    public void BomYenilenince_OnayAyniAnahtardaTasinir()
    {
        var oldBom = new[] { Line with { SubstitutePartId = Esa.Id } };
        var newBom = new[]
        {
            new BomLine { Ref = "U1", Value = "MAX3485ESA+", Footprint = Pkg + "_P1.27mm", QuantityPerBoard = 1 },
            new BomLine { Ref = "R1", Value = "10K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 4 },
        };
        var carried = BomSubstitutes.CarryOver(oldBom, newBom);
        Assert.Equal(Esa.Id, carried[0].SubstitutePartId);
        Assert.Null(carried[1].SubstitutePartId);
    }

    [Fact]
    public void ExcelIceAktarma_AlternatifKayitlarBaglarVeOnaylarKorunur()
    {
        var product = new Product { Inputs = P10 with { Name = "Kart" }, Bom = [Line with { SubstitutePartId = Esa.Id }] };
        var existing = new WorkspaceData(Defaults, [product],
            [EsaPlus with { ManufacturerPartNumber = "MAX3485ESA+T", Tolerance = "", Rating = "3.3V" }, EsaPlusAnalog, Esa, St]);

        // Excel yalnızca ana kaydı ve ürünü bilir; kimlikler yenidir, alternatifler yoktur.
        var imported = new WorkspaceData(Defaults,
            [new Product { Inputs = P10 with { Name = "Kart" }, Bom = [Line] }],
            [new Part { Value = "MAX3485ESA+", Package = Pkg, UnitPrice = 41m, Manufacturer = "Maxim" }]);

        var merged = WorkspaceMerge.PreserveIdentities(existing, imported, new HashSet<Guid>(), new DateOnly(2026, 12, 14));

        var primary = merged.Parts.Single(p => p.Id == EsaPlus.Id);
        Assert.Equal(41m, primary.UnitPrice);                                      // Excel'den
        Assert.Equal("MAX3485ESA+T", primary.ManufacturerPartNumber);              // uygulamadan korunur
        Assert.Equal("3.3V", primary.Rating);
        Assert.Contains(merged.Parts, p => p.Id == EsaPlusAnalog.Id);              // marka alternatifi
        Assert.Contains(merged.Parts, p => p.Id == Esa.Id);                        // elle bağlı + üründe onaylı
        Assert.Contains(merged.Parts, p => p.Id == St.Id);                         // elle bağlı
        Assert.Equal(Esa.Id, Assert.Single(merged.Products).Bom[0].SubstitutePartId);
    }
}

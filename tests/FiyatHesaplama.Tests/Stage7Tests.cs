using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Data;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>Aşama 7: senaryo karşılaştırma (bölüm 9) ve ürün arşivi (bölüm 19) — çekirdek ve veri katmanı.</summary>
public sealed class Stage7Tests : IDisposable
{
    private static readonly Product P10Product = new()
    {
        Inputs = P10,
        Bom = [new BomLine { Value = "P10BOM", Footprint = "PKG_A_1", QuantityPerBoard = 1 }],
        Discount = new DiscountSetting(DiscountMode.Percent, 0.10m),            // senaryo iskontoyu yok sayar
    };

    private static readonly PartCatalog Catalog = new([new Part { Value = "P10BOM", Package = "PKG_A", UnitPrice = P10Bom }]);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-s7-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    // ------------------------------------------------------------ senaryo

    [Fact]
    public void Senaryo_MevcutDegerler_Bolum8SonucuylaAyni()
    {
        var r = ScenarioComparison.Evaluate(P10Product, Catalog, Defaults, Scenario.Current(P10Product, Defaults));

        Assert.True(r.IsValid);
        Assert.Equal(1524.24m, R2(r.UnitCost));
        Assert.Equal(2743.63m, R2(r.PriceExclVat));
        Assert.Equal(3292.36m, R2(r.PriceInclVat));                              // iskontosuz liste fiyatı
        Assert.Equal(R2(r.PriceExclVat - r.UnitCost), R2(r.UnitProfit));
        Assert.Equal(R2(r.UnitProfit * 20), R2(r.OrderProfit));
    }

    [Fact]
    public void Senaryo_MarjKurVeAdetUygulanir_UrunDegismez()
    {
        var baseline = ScenarioComparison.Evaluate(P10Product, Catalog, Defaults, new Scenario(0.80m, 51.097m, 20));

        var higherMargin = ScenarioComparison.Evaluate(P10Product, Catalog, Defaults, new Scenario(1.00m, 51.097m, 20));
        Assert.Equal(baseline.UnitCost, higherMargin.UnitCost);
        Assert.Equal(R2(baseline.UnitCost * 2m), R2(higherMargin.PriceExclVat));   // maliyet üzerinden %100

        var higherRate = ScenarioComparison.Evaluate(P10Product, Catalog, Defaults, new Scenario(0.80m, 60m, 20));
        Assert.True(higherRate.UnitCost > baseline.UnitCost);                     // PCB USD fiyatı kurla değişir

        var five = ScenarioComparison.Evaluate(P10Product, Catalog, Defaults, new Scenario(0.80m, 51.097m, 5));
        Assert.Equal(1617.99m, R2(five.UnitCost));                                // bölüm 11/15: 5 adette maliyet

        Assert.Equal(0.80m, P10Product.Inputs.Margin);                            // değişmez kayıt
    }

    [Fact]
    public void Senaryo_GecersizKur_HataDoner()
    {
        var r = ScenarioComparison.Evaluate(P10Product, Catalog, Defaults, new Scenario(0.8m, 0m, 20));
        Assert.False(r.IsValid);
        Assert.NotEmpty(r.Error!);
    }

    // ------------------------------------------------------------ arşiv

    [Fact]
    public void Arsiv_GidisDonus_KopyaEtkinBaslar_IceAktarmaKorur()
    {
        var db = new SqliteDatabase(_path);
        db.Migrate();
        var store = new SqliteWorkspaceStore(db);
        var archived = P10Product with { IsArchived = true };
        store.SaveProduct(archived);

        Assert.True(Assert.Single(store.Load().Products).IsArchived);
        Assert.False(archived.Duplicate("kopya", 1).IsArchived);
        Assert.False(archived.NewRevision("V2", archived.Bom, 1).IsArchived);

        var existing = new WorkspaceData(Defaults, [archived], []);
        var imported = new WorkspaceData(Defaults, [P10Product with { Id = Guid.NewGuid() }], []);
        var merged = WorkspaceMerge.PreserveIdentities(existing, imported, new HashSet<Guid>(), new DateOnly(2026, 12, 13));
        Assert.True(Assert.Single(merged.Products).IsArchived);                  // Excel'de arşiv bilgisi yok: korunur
    }
}

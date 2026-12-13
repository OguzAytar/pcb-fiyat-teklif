using System.Globalization;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Data;

namespace FiyatHesaplama.Tests.Data;

/// <summary>SQLite deposu: gidiş-dönüş, tam hassasiyet ve kültürden bağımsızlık.</summary>
public sealed class SqliteWorkspaceStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-test-{Guid.NewGuid():N}.db");
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly SqliteWorkspaceStore _store;

    public SqliteWorkspaceStoreTests()
    {
        // Uygulama tr-TR ile çalışır: ondalık ayracı virgül. Depo bundan etkilenmemeli.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        var db = new SqliteDatabase(_path);
        db.Migrate();
        _store = new SqliteWorkspaceStore(db);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _originalCulture;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public void BosVeritabani_VarsayilanVarsayimlar()
    {
        var data = _store.Load();
        Assert.Equal(Assumptions.Default, data.Assumptions);
        Assert.Empty(data.Products);
        Assert.Empty(data.Parts);
    }

    [Fact]
    public void Urun_GidisDonus_TamHassasiyet()
    {
        var product = new Product
        {
            Revision = "V03",
            SortOrder = 3,
            Inputs = ReferenceData.KartOkuyucu with { PcbUnitPriceUsd = 1.2345678901234m },
            Discount = new DiscountSetting(DiscountMode.Amount, 231.144108m),
            Bom =
            [
                new BomLine { Number = "1", Ref = "C1, C3", Value = "10uF", Footprint = "CP_Elec_5x5.4", QuantityPerBoard = 2, Note = "not" },
                new BomLine { Number = "2", Ref = "R1", Value = "10K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
            ],
        };

        _store.SaveProduct(product);
        var loaded = Assert.Single(_store.Load().Products);

        Assert.Equal(product.Inputs, loaded.Inputs);       // 150 elle kargo dahil
        Assert.Equal(product.Discount, loaded.Discount);
        Assert.Equal(product.Bom, loaded.Bom);             // sıra ve Id korunur
        Assert.Equal(product.Revision, loaded.Revision);
    }

    [Fact]
    public void Urun_ElleKargoBos_NullOlarakDoner()
    {
        _store.SaveProduct(new Product { Inputs = ReferenceData.P10 });
        Assert.Null(Assert.Single(_store.Load().Products).Inputs.MaterialShippingManual);
    }

    [Fact]
    public void Urun_Guncelleme_BomuDegistirir_VeSilme()
    {
        var p = new Product { Inputs = ReferenceData.P10, Bom = [new BomLine { Value = "A" }, new BomLine { Value = "B" }] };
        _store.SaveProduct(p);
        _store.SaveProduct(p with { Bom = [new BomLine { Value = "C" }] });
        Assert.Equal(["C"], Assert.Single(_store.Load().Products).Bom.Select(l => l.Value));

        _store.DeleteProduct(p.Id);
        Assert.Empty(_store.Load().Products);
    }

    [Fact]
    public void Parca_GidisDonus_KademelerVeFiyatsiz()
    {
        Part[] parts =
        [
            new Part
            {
                Value = "10K", Package = "R_0805", OzdisanCode = "0805S8J0103T5E", Manufacturer = "ROYALOHM",
                Description = "RES 10K", UnitPrice = 0.07809m, MatchType = PartMatchType.Approximate,
                MinimumOrderQuantity = 10, OrderMultiple = 100, Note = "n",
                PriceBreaks = [new PriceBreak(1, 0.85m), new PriceBreak(100, 0.07365m)],
            },
            new Part { Value = "Fiyatsız", UnitPrice = null },
        ];
        foreach (var p in parts) _store.SavePart(p);

        var loaded = _store.Load().Parts.OrderBy(p => p.Value).ToList();
        Assert.Equal(parts[0] with { PriceBreaks = [] }, loaded[0] with { PriceBreaks = [] });
        Assert.Equal(parts[0].PriceBreaks, loaded[0].PriceBreaks);
        Assert.Null(loaded[1].UnitPrice);
    }

    [Fact]
    public void Varsayimlar_GidisDonus()
    {
        var a = new Assumptions { VatRate = 0.18m, MarginMethod = MarginMethod.OnPrice, UsdTry = 51.097m, MinimumMarginWarning = 0.3m };
        _store.SaveAssumptions(a);
        _store.SaveAssumptions(a with { UsdTry = 52.5m });   // ikinci kayıt günceller
        Assert.Equal(a with { UsdTry = 52.5m }, _store.Load().Assumptions);
    }

    [Fact]
    public void ReplaceAll_EskiVeriyiSiler()
    {
        _store.SaveProduct(new Product { Inputs = ReferenceData.P10 });
        _store.SavePart(new Part { Value = "eski" });

        var data = new WorkspaceData(Assumptions.Default with { UsdTry = 50m },
            [new Product { Inputs = ReferenceData.Plc }], [new Part { Value = "yeni" }]);
        _store.ReplaceAll(data);

        var loaded = _store.Load();
        Assert.Equal("PLC", Assert.Single(loaded.Products).Name);
        Assert.Equal("yeni", Assert.Single(loaded.Parts).Value);
        Assert.Equal(50m, loaded.Assumptions.UsdTry);
    }

    [Fact]
    public void Migrate_IkinciKezCalisinca_Bozmaz()
    {
        _store.SaveProduct(new Product { Inputs = ReferenceData.P10 });
        new SqliteDatabase(_path).Migrate();
        Assert.Single(_store.Load().Products);
    }
}

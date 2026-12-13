using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Data;
using FiyatHesaplama.Tests.ViewModels;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests;

/// <summary>
/// Maliyetsiz BOM satırları (test noktası, montaj deliği…): maliyete, fiyatsız sayısına, malzeme ihtiyacına girmez;
/// yeniden içe aktarmada taşınır; KiCad içe aktarmada önerilir; BOM ekranında aynı kılıftakiler topluca işaretlenir.
/// </summary>
public sealed class CostFreeLineTests : IDisposable
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly string _csv = Path.Combine(Path.GetTempPath(), $"kicad-cf-{Guid.NewGuid():N}.csv");

    public void Dispose()
    {
        if (File.Exists(_csv)) File.Delete(_csv);
    }

    private static readonly Part Resistor = new() { Value = "10K", Package = "R_0805", UnitPrice = 0.5m };

    private static BomLine Tp(string value, bool costFree = false) =>
        new() { Ref = value, Value = value, Footprint = "TestPoint:TestPoint_Pad_D1.5mm", QuantityPerBoard = 1, IsCostFree = costFree };

    private static readonly BomLine R = new() { Ref = "R1,R2", Value = "10K", Footprint = "Resistor_SMD:R_0805_2012Metric", QuantityPerBoard = 2 };

    [Theory]
    [InlineData("TestPoint:TestPoint_Pad_D1.5mm", true)]
    [InlineData("MountingHole:MountingHole_3.2mm_M3", true)]
    [InlineData("Fiducial_1mm_Mask2mm", true)]
    [InlineData("testpoint_keystone_5000", true)]
    [InlineData("Resistor_SMD:R_0805_2012Metric", false)]
    [InlineData("Connector:Conn_TestPoint", false)]              // yalnızca ad başı
    [InlineData("", false)]
    public void Oneri_AyakIziAdinaGore(string footprint, bool expected) =>
        Assert.Equal(expected, CostFreeLines.LooksCostFree(new BomLine { Footprint = footprint }));

    [Fact]
    public void Eslestirme_MaliyetsizSatirFiyatsizSayilmaz_MaliyeteGirmez()
    {
        var result = BomMatcher.Match([R, Tp("TP_12V", costFree: true), Tp("TP_GND")], new PartCatalog([Resistor]), 10, 0.20m);

        Assert.Equal(PartMatchType.NotCosted, result.Lines[1].Status);
        Assert.Equal("Maliyetsiz", result.Lines[1].Status.DisplayName());
        Assert.Equal(PartMatchType.None, result.Lines[2].Status);       // işaretlenmemiş: hâlâ "Yok"
        Assert.Equal((1.0m, 1), (result.Summary.PricedTotal, result.Summary.UnpricedCount));
    }

    [Fact]
    public void MalzemeIhtiyaci_MaliyetsizSatiriAtlar()
    {
        var product = new Product { Inputs = ReferenceData.P10, Bom = [R, Tp("TP_12V", costFree: true), Tp("TP_GND")] };

        var result = MaterialRequirementService.Calculate([new Demand(product, 5)], new PartCatalog([Resistor]),
            new Dictionary<Guid, int>(), new Dictionary<Guid, IReadOnlyDictionary<Guid, int>>(), Assumptions.Default);

        Assert.Equal(10, Assert.Single(result.Lines).Gross);
        Assert.Equal("TP_GND", Assert.Single(result.Unmatched).Ref);     // yalnızca işaretlenmemiş olan "kayıt yok"
    }

    [Fact]
    public void YenidenIceAktarma_IsaretAyniAnahtaraTasinir()
    {
        BomLine[] fresh = [R, Tp("TP_12V"), Tp("TP_5V")];

        var carried = BomSubstitutes.CarryOver([R, Tp("TP_12V", costFree: true)], fresh);

        Assert.Equal([false, true, false], carried.Select(l => l.IsCostFree));
    }

    [Fact]
    public void IceAktarmaOzeti_OnerilenlerEksikParcaSayilmaz()
    {
        var bom = BomMatcher.Match([R, Tp("TP_12V"), Tp("TP_GND", costFree: true),
            new BomLine { Ref = "U1", Value = "MAX485", Footprint = "Package_SO:SOIC-8_3.9x4.9mm_P1.27mm", QuantityPerBoard = 1 }],
            new PartCatalog([Resistor]), 10, 0.20m);

        var summary = BomImportSummary.From(bom);

        Assert.Equal((4, 1, 1, 2), (summary.LineCount, summary.PricedLineCount, summary.CostFreeLineCount, summary.UnpricedLineCount));
        Assert.Equal("TP_12V", Assert.Single(summary.CostFreeSuggestions).Value);
        Assert.Equal("MAX485", Assert.Single(summary.Missing).Value);
    }

    [Fact]
    public void Veritabani_MaliyetsizIsaretiGidisDonus()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fiyat-cf-{Guid.NewGuid():N}.db");
        try
        {
            var db = new SqliteDatabase(path);
            db.Migrate();
            var store = new SqliteWorkspaceStore(db);
            var product = new Product { Inputs = ReferenceData.P10, Bom = [R, Tp("TP_12V", costFree: true)] };
            store.SaveProduct(product);

            var loaded = store.Load().Products.Single(p => p.Id == product.Id);
            Assert.Equal([false, true], loaded.Bom.Select(l => l.IsCostFree));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public void KiCadIceAktarma_TestNoktalariOnerilir_EksikParcaSorulmaz()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        File.WriteAllText(_csv,
            "\"Id\";\"Designator\";\"Footprint\";\"Quantity\";\"Designation\"\n" +
            "1;\"R1,R2\";\"Resistor_SMD:R_0805_2012Metric\";2;\"10k\"\n" +
            "2;\"TP1\";\"TestPoint:TestPoint_Pad_D1.5mm\";1;\"TP_12V\"\n" +
            "3;\"H1,H2\";\"MountingHole:MountingHole_3.2mm_M3\";2;\"M3\"\n");
        var dialogs = new FakeDialogs();
        var page = new BomPageViewModel(workspace, new ProductSelection(), dialogs, new FakeFiles(null, _csv), new WeakReferenceMessenger());
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);

        page.ImportKiCadCommand.Execute(null);
        page.Comparison!.UpdateExistingCommand.Execute(null);

        Assert.Equal(["confirm:BOM içe aktarıldı: maliyetsiz satırlar", "info:BOM içe aktarıldı"], dialogs.Shown);
        Assert.Contains("3 BOM satırı, 1 tanesi fiyatlı", dialogs.Messages[1]);
        Assert.Contains("2 tanesi maliyetsiz", dialogs.Messages[1]);
        var saved = workspace.FindProduct(product.Id)!;
        Assert.Equal([false, true, true], saved.Bom.Select(l => l.IsCostFree));
        Assert.Equal(0, workspace.Price(saved).Bom.Summary.UnpricedCount);
        Assert.DoesNotContain(workspace.Parts, p => p.Value is "TP_12V" or "M3");   // kayıt açılmadı
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BomEkrani_AyniKiliftakilerTopluIsaretlenir(bool confirm)
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        workspace.UpdateProduct(product.Id, p => p with { Bom = [.. p.Bom, Tp("TP_12V"), Tp("TP_5V"), Tp("TP_GND")] });
        var dialogs = new FakeDialogs(confirm);
        var page = new BomPageViewModel(workspace, new ProductSelection(), dialogs, new FakeFiles(null), new WeakReferenceMessenger());
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);

        page.Lines.Single(l => l.Value == "TP_5V").IsCostFree = true;

        Assert.Equal("confirm:Aynı kılıftaki satırlar", Assert.Single(dialogs.Shown));
        var flags = workspace.FindProduct(product.Id)!.Bom.ToDictionary(l => l.Value, l => l.IsCostFree);
        Assert.Equal((false, true, confirm, confirm), (flags["10k"], flags["TP_5V"], flags["TP_12V"], flags["TP_GND"]));
        Assert.Equal(PartMatchType.NotCosted, page.Lines.Single(l => l.Value == "TP_5V").Status);
        Assert.False(page.Lines.Single(l => l.Value == "TP_5V").CanAddToParts);
    }

    [Fact]
    public void BomEkrani_TestNoktasiBul()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        workspace.UpdateProduct(product.Id, p => p with { Bom = [.. p.Bom, Tp("TP_12V"), Tp("TP_5V", costFree: true)] });
        var dialogs = new FakeDialogs();
        var page = new BomPageViewModel(workspace, new ProductSelection(), dialogs, new FakeFiles(null), new WeakReferenceMessenger());
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);

        page.FindCostFreeCommand.Execute(null);
        page.FindCostFreeCommand.Execute(null);                                   // ikinci kez: bulunacak satır kalmadı

        Assert.Equal(["confirm:Maliyetsiz satırlar", "info:Maliyetsiz satırlar"], dialogs.Shown);
        Assert.Contains("TP_12V", dialogs.Messages[0]);
        Assert.DoesNotContain("TP_5V", dialogs.Messages[0]);                      // zaten işaretli
        Assert.All(workspace.FindProduct(product.Id)!.Bom.Where(l => l.Value.StartsWith("TP")), l => Assert.True(l.IsCostFree));
    }
}

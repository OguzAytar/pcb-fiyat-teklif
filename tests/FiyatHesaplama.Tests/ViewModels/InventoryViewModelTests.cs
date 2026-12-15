using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Inventory;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Stok etkileri, stok ve malzeme ihtiyacı sayfaları, içe aktarmada kimlik koruma.</summary>
public class InventoryViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));

    private sealed record Env(Workspace Workspace, QuoteBook Quotes, InventoryBook Inventory, MaterialPlanner Planner,
        InMemoryStockStore StockStore, Product Product, Part Part);

    /// <summary>TestWorkspace: ürün BOM'u 2 × "10K|R_0805" (parça kodu OZ-10K).</summary>
    private static Env Create(int initialStock = 0)
    {
        var (workspace, _, product, part) = TestWorkspace.Create();
        workspace.SavePart(part with { OzdisanCode = "OZ-10K", OrderMultiple = 100 });
        part = workspace.FindPart(part.Id)!;

        var stockStore = new InMemoryStockStore();
        if (initialStock > 0)
            stockStore.Saved.Add(StockMovement.Manual(Clock.GetLocalNow().DateTime, part.Id, StockMovementKind.Receipt, initialStock, null, "", ""));
        var inventory = new InventoryBook(stockStore, new ImmediatePersistence());
        inventory.Load();
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        return new Env(workspace, quotes, inventory, new MaterialPlanner(workspace, quotes, inventory), stockStore, product, part);
    }

    private static Quote ApprovedQuote(Env env, int boards)
    {
        var quote = env.Quotes.Create();
        env.Quotes.Update(quote.Id, q => q with { Lines = [new QuoteLine { ProductId = env.Product.Id, Quantity = boards }] });
        env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Sent);
        return env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Approved);
    }

    [Fact]
    public void Onaylandi_Rezerve_Uretildi_Tuketim_Iptal_TersKayit()
    {
        var env = Create(initialStock: 50);
        var quote = ApprovedQuote(env, boards: 10);                      // ihtiyaç 20

        Assert.Equal(new PartStockStatus(50, 20), env.Planner.StockStatus()[env.Part.Id]);
        Assert.Empty(env.Quotes.ProductionShortages(quote.Id));

        env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Produced);
        Assert.Equal(new PartStockStatus(30, 0), env.Planner.StockStatus()[env.Part.Id]);   // rezervasyon düştü, stok tüketildi
        var consumption = env.StockStore.Saved.Last();
        Assert.Equal(StockMovementKind.ProductionConsumption, consumption.Kind);
        Assert.Equal(quote.Number, consumption.Source);

        env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Cancelled);
        Assert.Equal(50, env.Inventory.StockOf(env.Part.Id));                                  // ters kayıtla geri geldi
        Assert.Equal(3, env.StockStore.Saved.Count);                                           // hareketler silinmedi
    }

    [Fact]
    public void Uretim_StokYetmezseEksikListelenir()
    {
        var env = Create(initialStock: 5);
        var quote = ApprovedQuote(env, boards: 10);

        var shortage = Assert.Single(env.Quotes.ProductionShortages(quote.Id));
        Assert.Equal(15, shortage.Net);

        env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Produced);                             // yine de devam edilebilir
        Assert.Equal(-15, env.Inventory.StockOf(env.Part.Id));
    }

    [Fact]
    public void IhtiyacSayfasi_UrunModu_VeSatinAlindi()
    {
        var env = Create(initialStock: 10);
        var page = new RequirementsPageViewModel(env.Workspace, env.Quotes, env.Inventory, env.Planner,
            new NullExporter(), new NullFiles(), new FakeDialogs(), Clock);

        page.Boards.Text = "20";                                                               // brüt 40, stok 10 → net 30 → 100'lük paket
        var row = Assert.Single(page.Lines);
        Assert.Equal(40, row.Gross);
        Assert.Equal(30, row.Net);
        Assert.Equal(100, row.ToBuy);
        Assert.True(row.HasExcess);

        page.OrderNumber = "OZ-SIP-77";
        page.MarkPurchasedCommand.Execute(null);
        Assert.Equal(110, env.Inventory.StockOf(env.Part.Id));
        Assert.Equal("OZ-SIP-77", env.StockStore.Saved.Last().Source);
        Assert.True(Assert.Single(page.Lines).CoveredByStock);                                 // planner.Changed → yeniden hesap
    }

    [Fact]
    public void IhtiyacSayfasi_OnayliTekliflerKisayolu()
    {
        var env = Create();
        ApprovedQuote(env, boards: 5);
        var page = new RequirementsPageViewModel(env.Workspace, env.Quotes, env.Inventory, env.Planner,
            new NullExporter(), new NullFiles(), new FakeDialogs(), Clock);

        page.SelectApprovedQuotesCommand.Execute(null);
        Assert.True(page.IsQuoteMode);
        var row = Assert.Single(page.Lines);
        Assert.Equal(10, row.Gross);
        Assert.Equal(0, row.Reserved);                                                         // kendi rezervasyonu çift sayılmaz
        Assert.Equal(10, row.Net);
    }

    [Fact]
    public void StokSayfasi_ElleGiris_VeKritikSeviye()
    {
        var env = Create();
        var page = new StockPageViewModel(env.Workspace, env.Inventory, env.Planner, new NullCountReader(), new NullFiles(),
            new FakeDialogs(), Clock);

        page.MovementQuantity.Text = "25";
        page.AddMovementCommand.Execute(null);
        Assert.Equal(25, Assert.Single(page.Items).Stock);
        Assert.Single(page.Movements);

        page.CriticalLevel.Text = "30";
        Assert.Equal(30, env.Workspace.FindPart(env.Part.Id)!.CriticalLevel);
        Assert.True(Assert.Single(page.Items).IsBelowCritical);

        page.SelectedKind = page.KindOptions.Single(k => k.Kind == StockMovementKind.Issue);
        page.MovementQuantity.Text = "-5";
        page.AddMovementCommand.Execute(null);
        Assert.NotNull(page.MovementQuantity.Error);                                           // çıkışta adet pozitif yazılır
        Assert.Equal(25, env.Inventory.StockOf(env.Part.Id));
    }

    [Fact]
    public void IceAktarma_KimlikleriKorur_StokluParcayiSilmez()
    {
        var oldPart = new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m, CriticalLevel = 100, Location = "A-3" };
        var stockOnly = new Part { Value = "ESKİ", Package = "X_1" };
        var oldProduct = new Product { Inputs = ReferenceData.P10 };
        var existing = new WorkspaceData(Assumptions.Default, [oldProduct], [oldPart, stockOnly]);

        var imported = new WorkspaceData(Assumptions.Default,
            [new Product { Inputs = ReferenceData.P10 with { Name = " p10 max485 entegre " } }],
            [new Part { Value = "10k", Package = "R_0805", UnitPrice = 0.6m }]);

        var merged = WorkspaceMerge.PreserveIdentities(existing, imported, new HashSet<Guid> { stockOnly.Id }, new DateOnly(2026, 12, 13));

        var part = merged.Parts.Single(p => p.Value == "10k");
        Assert.Equal(oldPart.Id, part.Id);
        Assert.Equal(0.6m, part.UnitPrice);                                                    // fiyat Excel'den
        Assert.Equal(100, part.CriticalLevel);                                                 // Excel'de olmayan alan korunur
        Assert.Equal("A-3", part.Location);
        Assert.Contains(merged.Parts, p => p.Id == stockOnly.Id);                              // stok geçmişi var: silinmez
        Assert.Equal(oldProduct.Id, Assert.Single(merged.Products).Id);
    }

    private sealed class NullExporter : IRequirementExporter
    {
        public void ExportCart(string path, SupplierCart cart, CartExportFormat format) { }
        public void ExportList(string path, RequirementResult result, string sourceDescription, PurchaseSuppliers suppliers) { }
    }

    private sealed class NullCountReader : IStockCountReader
    {
        public (IReadOnlyList<CountedItem> Items, IReadOnlyList<string> Warnings) Read(string path) => ([], []);
    }

    private sealed class NullFiles : FiyatHesaplama.ViewModels.Infrastructure.IFilePickerService
    {
        public string? OpenFile(string title, string filter) => null;
        public string? SaveFile(string title, string filter, string defaultFileName) => null;
    }
}

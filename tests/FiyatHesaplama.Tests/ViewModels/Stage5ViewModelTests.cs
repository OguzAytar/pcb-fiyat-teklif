using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.ViewModels.Backups;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Settings;
using CommunityToolkit.Mvvm.Messaging;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Aşama 5 ekranları: kur güncelleme, fiyat tarihi, adet–fiyat tablosu, BOM revizyonu, yedekten geri yükleme.</summary>
public class Stage5ViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly Today = new(2026, 12, 13);

    // ------------------------------------------------------------ kur (bölüm 18)

    [Fact]
    public async Task KuruGuncelle_OnaylanincaUygulanir_VeGecmiseYazilir()
    {
        var (workspace, _, _, _) = TestWorkspace.Create(Clock);
        var history = new InMemoryRateStore();
        var dialogs = new FakeDialogs(confirm: true);
        var page = new AssumptionsPageViewModel(workspace, new FakeRateSource(55.5m, Today.AddDays(-1)), history, dialogs);

        await page.UpdateRateCommand.ExecuteAsync(null);

        Assert.Equal(55.5m, workspace.Assumptions.UsdTry);
        Assert.Equal(Today.AddDays(-1), workspace.Assumptions.UsdTryDate);
        Assert.Single(history.Records);
        Assert.Single(page.RateHistory);
        Assert.Contains("confirm:Kuru güncelle", dialogs.Shown);
        Assert.False(page.IsRateStale);
    }

    [Fact]
    public async Task KuruGuncelle_ReddedilirseVeyaHataOlursaKurDegismez()
    {
        var (workspace, _, _, _) = TestWorkspace.Create(Clock);
        var before = workspace.Assumptions;

        var declined = new AssumptionsPageViewModel(workspace, new FakeRateSource(60m, Today), new InMemoryRateStore(), new FakeDialogs(confirm: false));
        await declined.UpdateRateCommand.ExecuteAsync(null);
        Assert.Equal(before, workspace.Assumptions);

        var dialogs = new FakeDialogs();
        var offline = new AssumptionsPageViewModel(workspace, new FakeRateSource(0, Today, "TCMB'ye bağlanılamadı"), new InMemoryRateStore(), dialogs);
        await offline.UpdateRateCommand.ExecuteAsync(null);
        Assert.Equal(before, workspace.Assumptions);
        Assert.Contains("error:Kur okunamadı", dialogs.Shown);
    }

    [Fact]
    public void KurElleDegisince_TarihBugunOlur_KademeHatasiKaydetmez()
    {
        var (workspace, _, _, _) = TestWorkspace.Create(Clock);
        var page = new AssumptionsPageViewModel(workspace, new FakeRateSource(1, Today), new InMemoryRateStore(), new FakeDialogs());
        Assert.True(page.IsRateStale);                                 // tarih bilinmiyor

        page.Inputs.Single(i => i.Field == nameof(Assumptions.UsdTry)).Input.Text = "52,5";
        Assert.Equal(Today, workspace.Assumptions.UsdTryDate);
        Assert.False(page.IsRateStale);

        page.QuantityTiersText = "5; x";
        Assert.NotNull(page.QuantityTiersError);
        Assert.Equal(QuantityTiers.Default, workspace.Assumptions.QuantityTiers);

        page.QuantityTiersText = "1; 1000";
        Assert.Null(page.QuantityTiersError);
        Assert.Equal([1, 1000], workspace.Assumptions.QuantityTiers.Values);
    }

    // ------------------------------------------------------------ fiyat tarihi (bölüm 18)

    [Fact]
    public void ParcaDuzenlemesi_FiyatTarihiniDamgalar_StokAlanlariniSilmez()
    {
        var (workspace, _, _, part) = TestWorkspace.Create(Clock);
        workspace.SavePart(part with { CriticalLevel = 40, Location = "A-3" });
        var page = new PartsPageViewModel(workspace, new FakeDialogs(), new WeakReferenceMessenger());
        var row = page.AllParts.Single(p => p.Id == part.Id);

        row.Note = "yalnızca not";                                     // fiyat değişmedi
        var saved = workspace.FindPart(part.Id)!;
        Assert.Equal(40, saved.CriticalLevel);                         // aşama 4 hatası: bu alanlar siliniyordu
        Assert.Equal("A-3", saved.Location);

        row.UnitPrice.Text = "0,75";
        Assert.Equal(Today, workspace.FindPart(part.Id)!.PriceDate);
        Assert.Equal("13.12.2026", row.PriceDateText);
    }

    [Fact]
    public void UrunEkrani_EskiFiyatUyarisi_VeAdetFiyatTablosu()
    {
        var (workspace, _, product, part) = TestWorkspace.Create(Clock);
        workspace.SavePart(part with { UnitPrice = 0.5m, PriceDate = null });                       // önce tarih: bugün
        using var editor = new ProductEditorViewModel(product, workspace);
        Assert.Null(editor.StalePriceWarning);
        Assert.Empty(editor.QuantityRows);                                                       // tablo kapalı

        // Fiyatı 90 gün önce girilmiş parça (ReplaceAll tarihi olduğu gibi yazar) ve tablo açık.
        workspace.ReplaceAll(new FiyatHesaplama.Core.Abstractions.WorkspaceData(
            workspace.Assumptions with { ShowQuantityTable = true, QuantityTiers = new QuantityTiers([5, 100]) },
            workspace.Products, [workspace.FindPart(part.Id)! with { PriceDate = Today.AddDays(-90) }]));

        Assert.Contains("1 parçanın fiyatı 60 günden eski", editor.StalePriceWarning);
        Assert.Equal([5, 20, 100], editor.QuantityRows.Select(r => r.Quantity));                 // kendi adedi (20) de var
        Assert.True(editor.QuantityRows.Single(r => r.Quantity == 20).IsOwnQuantity);
    }

    // ------------------------------------------------------------ BOM revizyonu (bölüm 19)

    private static (Workspace Workspace, BomPageViewModel Page, FiyatHesaplama.Core.Domain.Product Product) BomPage()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        workspace.UpdateProduct(product.Id, p => p with
        {
            Revision = "V03",
            Bom = [p.Bom[0] with { Note = "R1/R2 1206 de olur" }],
        });
        var page = new BomPageViewModel(workspace, new ProductSelection(), new FakeDialogs(), new NoFiles(), new WeakReferenceMessenger());
        return (workspace, page, workspace.FindProduct(product.Id)!);
    }

    private static IReadOnlyList<BomLine> NewBom() =>
    [
        new BomLine { Number = "1", Ref = "R1,R2", Value = "10K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 2 },
        new BomLine { Number = "2", Ref = "R3", Value = "1K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
    ];

    [Fact]
    public void Karsilastirma_MevcutUrunuGuncelle_NotlarKorunur()
    {
        var (workspace, _, product) = BomPage();
        var comparison = new BomComparisonViewModel(workspace, product, NewBom(), "v04.csv", []);
        BomComparisonClosedEventArgs? closed = null;
        comparison.Closed += (_, e) => closed = e;

        Assert.Equal("V04", comparison.NewRevision);
        Assert.Contains("V03 → V04", comparison.SummaryText);
        Assert.Contains("1 yeni fiyatsız satır", comparison.SummaryText);        // 1K|R_0805 katalogda yok
        Assert.Equal(BomChangeKind.Added, Assert.Single(comparison.Rows).Kind);

        comparison.UpdateExistingCommand.Execute(null);

        var updated = workspace.FindProduct(product.Id)!;
        Assert.Equal(2, updated.Bom.Count);
        Assert.Equal("R1/R2 1206 de olur", updated.Bom[0].Note);
        Assert.Equal("V04", updated.Revision);
        Assert.Single(workspace.Products);
        Assert.True(closed!.Applied);
    }

    [Fact]
    public void Karsilastirma_YeniRevizyon_EskiUrunDegismez_IptalHicbirSeyYapmaz()
    {
        var (workspace, page, product) = BomPage();

        var cancel = new BomComparisonViewModel(workspace, product, NewBom(), "v04.csv", []);
        cancel.CancelCommand.Execute(null);
        Assert.Single(workspace.Products[0].Bom);

        var comparison = new BomComparisonViewModel(workspace, product, NewBom(), "v04.csv", []);
        comparison.NewRevision = "V03";
        Assert.False(comparison.SaveAsNewRevisionCommand.CanExecute(null));      // aynı revizyon adı
        comparison.NewRevision = "V04";
        comparison.SaveAsNewRevisionCommand.Execute(null);

        Assert.Equal(2, workspace.Products.Count);
        Assert.Single(workspace.FindProduct(product.Id)!.Bom);                    // eski ürün aynı
        var copy = workspace.Products.Single(p => p.Id != product.Id);
        Assert.Equal("V04", copy.Revision);
        Assert.Equal(2, copy.Bom.Count);
        Assert.Contains(page.Products, o => o.Id == copy.Id);
    }

    // ------------------------------------------------------------ yedek (bölüm 20)

    [Fact]
    public void GeriYukle_OnceMevcutVeriYedeklenir_SonraVeriYenidenOkunur()
    {
        var (workspace, store, product, _) = TestWorkspace.Create(Clock);
        var backups = new InMemoryBackupService(store);
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        var dialogs = new FakeDialogs();
        var page = new BackupsPageViewModel(backups, workspace, inventory, quotes, new ImmediatePersistence(), dialogs, new NoShell());

        page.RunStartupBackup();
        Assert.StartsWith("Açılış yedeği alındı", page.Status);

        workspace.DeleteProduct(product.Id);
        Assert.Empty(workspace.Products);

        page.SelectedItem = page.Items.Single();
        page.RestoreCommand.Execute(null);

        Assert.Equal(["create", "create", "restore"], backups.Log);              // geri yüklemeden önce güvenlik yedeği
        Assert.Single(workspace.Products);                                       // bellekteki veri yeniden okundu
        Assert.Equal(2, page.Items.Count);
        Assert.Contains("info:Geri yüklendi", dialogs.Shown);
    }

    private sealed class NoFiles : IFilePickerService
    {
        public string? OpenFile(string title, string filter) => null;
        public string? SaveFile(string title, string filter, string defaultFileName) => null;
    }

    private sealed class NoShell : ISystemShell
    {
        public void OpenFolder(string path) { }
    }
}

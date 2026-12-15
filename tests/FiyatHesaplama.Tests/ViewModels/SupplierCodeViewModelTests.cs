using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.ViewModels.Inventory;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Tedarikçi kodları: parça tablosunda düzenleme, Malzeme İhtiyacı'nda tedarikçi seçerek sepet.</summary>
public class SupplierCodeViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void ParcaTablosu_GecerliKodKaydedilir_HataliKodKaydedilmez()
    {
        var (workspace, _, _, part) = TestWorkspace.Create(Clock);
        var page = new PartsPageViewModel(workspace, new FakeDialogs(), new WeakReferenceMessenger());
        var row = page.AllParts.Single(p => p.Id == part.Id);

        row.SupplierCodesText = "LCSC: C17414; Mouser: 603-RC0805FR-0710KL";
        Assert.False(row.HasError);
        Assert.Equal("C17414", workspace.FindPart(part.Id)!.CodeFor("LCSC"));

        row.SupplierCodesText = "LCSC C17414";                                   // iki nokta üst üste yok
        Assert.True(row.HasError);
        Assert.Contains("okunamadı", row.ErrorText);
        Assert.Equal("C17414", workspace.FindPart(part.Id)!.CodeFor("LCSC"));    // son geçerli kayıt korunur

        page.SearchText = "c17414";
        Assert.Contains(page.VisibleParts, p => p.Id == part.Id);                 // arama kodlarda da
    }

    [Fact]
    public void IhtiyacSayfasi_TedarikciSecilir_SepetVeUyariOnaGore()
    {
        var (workspace, _, _, part) = TestWorkspace.Create(Clock);
        workspace.SavePart(part with { OzdisanCode = "OZ-10K", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C17414") });
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        inventory.Load();
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        var exporter = new CapturingExporter();
        var files = new FakeFiles(Path.Combine(Path.GetTempPath(), $"sepet-{Guid.NewGuid():N}.xlsx"));
        var dialogs = new FakeDialogs();
        var page = new RequirementsPageViewModel(workspace, quotes, inventory, new MaterialPlanner(workspace, quotes, inventory),
            exporter, files, dialogs, Clock);
        page.Boards.Text = "10";

        Assert.Equal(["Özdisan", "LCSC"], page.CartSuppliers);
        Assert.Equal("Özdisan", page.CartSupplier);
        var row = Assert.Single(page.Lines);
        Assert.Equal(("Özdisan", "OZ-10K", "LCSC: C17414"), (row.Supplier, row.Code, row.OtherCodes));   // varsayılan Özdisan
        Assert.Equal(["Özdisan", "LCSC"], row.SupplierOptions);
        Assert.True(row.CanChooseSupplier);
        Assert.Equal("Alınacaklar: Özdisan 1", page.SupplierSplitText);

        // LCSC sepeti boş: parça Özdisan'a düşüyor. Dosya yazılmaz, nedeni söylenir.
        page.CartSupplier = "LCSC";
        page.ExportCartExcelCommand.Execute(null);
        Assert.Null(exporter.Cart);
        Assert.Contains("Özdisan 1", dialogs.Messages.Last());

        // Satırda LCSC seçilince LCSC sepetine girer; yeniden hesapta seçim korunur.
        row.Supplier = "LCSC";
        Assert.Equal(("C17414", "Özdisan: OZ-10K"), (row.Code, row.OtherCodes));
        page.ExportCartExcelCommand.Execute(null);
        Assert.Equal(("LCSC", "C17414", 20), (exporter.Cart!.Supplier, exporter.Cart.Items[0].Code, exporter.Cart.Items[0].Quantity));
        Assert.StartsWith("lcsc-sepet-", files.SuggestedNames.Last());
        page.Boards.Text = "20";
        Assert.Equal("LCSC", Assert.Single(page.Lines).Supplier);
        Assert.True(page.ResetSuppliersCommand.CanExecute(null));

        page.ResetSuppliersCommand.Execute(null);
        Assert.Equal("Özdisan", page.Lines[0].Supplier);
        page.AssignAllToCartSupplierCommand.Execute(null);                        // sepet tedarikçisi LCSC
        Assert.Equal("LCSC", page.Lines[0].Supplier);
        Assert.Equal("Alınacaklar: LCSC 1", page.SupplierSplitText);

        // LCSC kodu silinince seçim geçersiz: parça varsayılanına (Özdisan) döner.
        workspace.SavePart(workspace.FindPart(part.Id)! with { SupplierCodes = SupplierCodeList.ParseOrEmpty("Mouser: M-10K") });
        Assert.Equal(["Özdisan", "Mouser"], page.CartSuppliers);
        Assert.Equal("Özdisan", page.CartSupplier);                               // LCSC kalmadı → varsayılana döner
        Assert.Equal("Özdisan", page.Lines[0].Supplier);
        page.CartSupplier = "Mouser";
        Assert.Null(page.Warning);
        page.CartSupplier = null!;                                                // ComboBox listesi yeniden kurulurken
        Assert.Null(page.Warning);

        // Hiçbir tedarikçide kodu yoksa uyarı ve "kod yok".
        workspace.SavePart(workspace.FindPart(part.Id)! with { OzdisanCode = "", SupplierCodes = SupplierCodeList.Empty });
        Assert.True(page.Lines[0].HasNoCode);
        Assert.Contains("hiçbir tedarikçide kodu yok", page.Warning);
        Assert.Equal("Alınacaklar: kodsuz 1", page.SupplierSplitText);
    }

    [Fact]
    public void IhtiyacSayfasi_OzdisanKoduOlmayanParca_LcscKoduylaGorulur()
    {
        var (workspace, _, _, part) = TestWorkspace.Create(Clock);
        workspace.SavePart(part with { OzdisanCode = "", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C204566; Elektromall: CR0805") });
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        inventory.Load();
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        var exporter = new CapturingExporter();
        var page = new RequirementsPageViewModel(workspace, quotes, inventory, new MaterialPlanner(workspace, quotes, inventory),
            exporter, new FakeFiles(Path.Combine(Path.GetTempPath(), $"sepet-{Guid.NewGuid():N}.xlsx")), new FakeDialogs(), Clock);
        page.Boards.Text = "10";

        var row = Assert.Single(page.Lines);
        Assert.Equal(("LCSC", "C204566", "Elektromall: CR0805"), (row.Supplier, row.Code, row.OtherCodes));
        Assert.Null(page.Warning);                                                // eskiden: "Özdisan kodu yok"
        page.CartSupplier = "LCSC";
        page.ExportCartExcelCommand.Execute(null);
        Assert.Equal("C204566", Assert.Single(exporter.Cart!.Items).Code);
    }

    private sealed class CapturingExporter : IRequirementExporter
    {
        public SupplierCart? Cart { get; private set; }

        public void ExportCart(string path, SupplierCart cart, CartExportFormat format) => Cart = cart;

        public void ExportList(string path, RequirementResult result, string sourceDescription, PurchaseSuppliers suppliers) { }
    }
}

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
        var page = new RequirementsPageViewModel(workspace, quotes, inventory, new MaterialPlanner(workspace, quotes, inventory),
            exporter, files, new FakeDialogs(), Clock);
        page.Boards.Text = "10";

        Assert.Equal(["Özdisan", "LCSC"], page.CartSuppliers);
        Assert.Equal("Özdisan", page.CartSupplier);
        Assert.Equal("LCSC: C17414", Assert.Single(page.Lines).OtherCodes);

        page.CartSupplier = "LCSC";
        page.ExportCartExcelCommand.Execute(null);
        Assert.Equal(("LCSC", "C17414", 20), (exporter.Cart!.Supplier, exporter.Cart.Items[0].Code, exporter.Cart.Items[0].Quantity));
        Assert.StartsWith("lcsc-sepet-", files.SuggestedNames.Last());

        workspace.SavePart(workspace.FindPart(part.Id)! with { SupplierCodes = SupplierCodeList.ParseOrEmpty("Mouser: M-10K") });
        Assert.Equal(["Özdisan", "Mouser"], page.CartSuppliers);
        Assert.Equal("Özdisan", page.CartSupplier);                               // LCSC kalmadı → varsayılana döner
        page.CartSupplier = "Mouser";
        Assert.Null(page.Warning);
        page.CartSupplier = null!;                                                // ComboBox listesi yeniden kurulurken
        Assert.Null(page.Warning);
    }

    private sealed class CapturingExporter : IRequirementExporter
    {
        public SupplierCart? Cart { get; private set; }

        public void ExportCart(string path, SupplierCart cart, CartExportFormat format) => Cart = cart;

        public void ExportList(string path, RequirementResult result, string sourceDescription) { }
    }
}

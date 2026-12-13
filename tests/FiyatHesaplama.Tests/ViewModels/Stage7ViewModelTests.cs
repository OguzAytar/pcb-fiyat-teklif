using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Comparison;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Aşama 7 ekranları: ürün arşivi ve senaryo karşılaştırma.</summary>
public class Stage7ViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Arsivle_ListedenVeSecimlerdenDuser_TekliflerEtkilenmez()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        var other = workspace.AddProduct("Diğer");
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        var book = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        book.Load();
        var quote = book.Create();
        using var editor = new QuoteEditorViewModel(quote.Id, book, workspace, new FakeDialogs());
        editor.ProductToAdd = editor.ProductOptions.Single(o => o.Id == product.Id);
        editor.AddLineCommand.Execute(null);

        var page = new ProductsPageViewModel(workspace, new ProductSelection(), new FakeDialogs(confirm: true));
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);
        Assert.Equal("Arşivle", page.ArchiveButtonText);
        page.ToggleArchiveCommand.Execute(null);

        Assert.True(workspace.FindProduct(product.Id)!.IsArchived);
        Assert.Equal([other.Id], page.Products.Select(p => p.Id));
        Assert.Equal(other.Id, page.SelectedProduct!.Id);
        Assert.Equal(1, page.ArchivedCount);
        Assert.DoesNotContain(editor.ProductOptions, o => o.Id == product.Id);   // yeni satırda seçilemez
        Assert.Equal(["Diğer"], new ComparisonPageViewModel(workspace).Columns);
        Assert.True(book.Price(book.Find(quote.Id)!).Lines.Single().IsPriced);    // mevcut satır hâlâ hesaplanır

        page.ShowArchived = true;
        var restored = page.Products.Single(p => p.Id == product.Id);
        Assert.True(restored.IsArchived);
        page.SelectedProduct = restored;
        Assert.Equal("Arşivden çıkar", page.ArchiveButtonText);
        page.ToggleArchiveCommand.Execute(null);
        Assert.False(workspace.FindProduct(product.Id)!.IsArchived);
    }

    [Fact]
    public void Arsivle_OnaylanmazsaDegismez()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        var page = new ProductsPageViewModel(workspace, new ProductSelection(), new FakeDialogs(confirm: false));
        page.ToggleArchiveCommand.Execute(null);
        Assert.False(workspace.FindProduct(product.Id)!.IsArchived);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void YeniRevizyon_EskiIsteğeBagliArsivlenir(bool archive)
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        workspace.UpdateProduct(product.Id, p => p with { Revision = "V03" });
        var comparison = new BomComparisonViewModel(workspace, workspace.FindProduct(product.Id)!,
            [new BomLine { Ref = "R1", Value = "1K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 }], "v04.csv", []);
        Assert.Equal("Eski revizyonu (V03) arşivle", comparison.ArchiveOldText);
        Assert.True(comparison.ArchiveOldRevision);                               // varsayılan açık

        comparison.ArchiveOldRevision = archive;
        comparison.SaveAsNewRevisionCommand.Execute(null);

        Assert.Equal(archive, workspace.FindProduct(product.Id)!.IsArchived);
        Assert.Single(workspace.Products, p => p.Revision == "V04" && !p.IsArchived);
    }

    [Fact]
    public void Senaryo_FarkVeRenk_BMarjiUygulanir()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        using var editor = new ProductEditorViewModel(workspace.FindProduct(product.Id)!, workspace);
        var s = editor.Scenarios;
        Assert.Null(s.Error);
        Assert.All(s.Rows, r => Assert.Equal("—", r.Difference));                 // A = B = mevcut

        s.B.Margin.Text = "100";
        var profit = s.Rows.Single(r => r.Label == "Kâr");
        Assert.StartsWith("+", profit.Difference);
        Assert.True(profit.IsBetter);
        Assert.Null(s.Rows.Single(r => r.Label == "Birim maliyet").IsBetter);     // maliyet aynı, renksiz
        Assert.StartsWith("+%", s.Rows.Single(r => r.Label == "Satış KDV dahil").DifferencePercent);

        s.B.Rate.Text = "0";
        Assert.StartsWith("B:", s.Error);
        s.B.Rate.Text = "51,097";

        s.ApplyMarginBCommand.Execute(null);
        Assert.Equal(1.00m, workspace.FindProduct(product.Id)!.Inputs.Margin);

        s.ResetCommand.Execute(null);
        Assert.Equal(1.00m, s.A.Margin.Value);                                    // mevcut değer artık %100
    }
}

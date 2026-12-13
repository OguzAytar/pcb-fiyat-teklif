using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

public class QuoteViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));

    private static (QuoteBook Book, Workspace Workspace, InMemoryQuoteStore Store, Product Product) Create()
    {
        var (workspace, _, product, _) = TestWorkspace.Create();
        var store = new InMemoryQuoteStore();
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        var book = new QuoteBook(store, new ImmediatePersistence(), workspace, inventory, Clock);
        book.Load();
        return (book, workspace, store, product);
    }

    private static QuoteEditorViewModel EditorWithLine(QuoteBook book, Workspace workspace, int quantity = 5)
    {
        var quote = book.Create();
        var editor = new QuoteEditorViewModel(quote.Id, book, workspace, new FakeDialogs());
        editor.AddQuantity.Text = quantity.ToString();
        editor.AddLineCommand.Execute(null);
        return editor;
    }

    [Fact]
    public void YeniTeklif_NumaraVeTarihSaattenGelir()
    {
        var (book, _, store, _) = Create();
        var first = book.Create();
        var second = book.Create();

        Assert.Equal("TKL-2026-0001", first.Number);
        Assert.Equal("TKL-2026-0002", second.Number);
        Assert.Equal(new DateOnly(2026, 12, 13), first.Date);
        Assert.Equal(new DateOnly(2027, 1, 12), first.ValidUntil);
        Assert.Equal(2, store.Saved.Count);
    }

    [Fact]
    public void SatirEkle_VeAdetDegistir_KaydedilirVeToplamYenilenir()
    {
        var (book, workspace, store, product) = Create();
        var editor = EditorWithLine(book, workspace, quantity: 5);

        var line = Assert.Single(editor.Lines);
        Assert.Equal(product.Name, line.ProductName);
        var before = editor.GrandTotalInclVatText;

        line.Quantity.Text = "10";

        Assert.Same(line, Assert.Single(editor.Lines));               // kendi değişikliğinde satırlar yeniden kurulmaz
        Assert.Equal("10", line.Quantity.Text);                        // yazılan metin korunur
        Assert.Equal(10, store.Saved[editor.QuoteId].Lines[0].Quantity);
        Assert.NotEqual(before, editor.GrandTotalInclVatText);
        Assert.NotNull(line.Info);                                     // ürün adedi 20, satır 10 → bilgi etiketi
    }

    [Fact]
    public void SatirIskontosu_UcAlanlaCalisir()
    {
        var (book, workspace, store, _) = Create();
        var editor = EditorWithLine(book, workspace);
        var line = editor.Lines[0];

        line.Discount.Percent.Text = "10";

        Assert.Equal(new DiscountSetting(DiscountMode.Percent, 0.10m), store.Saved[editor.QuoteId].Lines[0].Discount);
        Assert.NotEqual(line.UnitPriceInclVatText, line.DiscountedUnitPriceText);
    }

    [Fact]
    public void Taslak_UrunDegisinceFiyatDegisir_Gonderilince_Donar()
    {
        var (book, workspace, _, product) = Create();
        var editor = EditorWithLine(book, workspace);
        var draftTotal = editor.GrandTotalInclVatText;

        workspace.UpdateProduct(product.Id, p => p with { Inputs = p.Inputs with { AssemblyPerBoard = 500m } });
        var liveTotal = editor.GrandTotalInclVatText;
        Assert.NotEqual(draftTotal, liveTotal);                        // taslak canlı

        editor.AdvanceCommand.Execute(null);                           // FakeDialogs onaylar
        Assert.Equal(QuoteStatus.Sent, editor.Status);
        Assert.False(editor.IsEditable);
        Assert.NotNull(editor.FrozenInfo);
        Assert.True(editor.Lines[0].Quantity.IsReadOnly);

        workspace.UpdateProduct(product.Id, p => p with { Inputs = p.Inputs with { AssemblyPerBoard = 50m } });
        Assert.Equal(liveTotal, editor.GrandTotalInclVatText);         // gönderilmiş teklif etkilenmez
    }

    [Fact]
    public void GonderilmisTeklif_Degistirilemez()
    {
        var (book, workspace, store, _) = Create();
        var editor = EditorWithLine(book, workspace);
        editor.AdvanceCommand.Execute(null);

        editor.Customer = "Sonradan";
        Assert.NotEqual("Sonradan", store.Saved[editor.QuoteId].Customer);
        Assert.False(editor.AddLineCommand.CanExecute(null));
    }

    [Fact]
    public void SepetIskontosu_HedefGenelToplam()
    {
        var (book, workspace, store, _) = Create();
        var editor = EditorWithLine(book, workspace);

        editor.BasketDiscount.DiscountedPrice.Text = "10.000";

        Assert.Equal(new DiscountSetting(DiscountMode.TargetPrice, 10000m), store.Saved[editor.QuoteId].BasketDiscount);
        Assert.Equal("10.000,00", editor.GrandTotalInclVatText);
        Assert.Equal("8.333,33", editor.GrandTotalExclVatText);
    }

    [Fact]
    public void Sayfa_AramaVeKopyalama()
    {
        var (book, workspace, _, _) = Create();
        var page = new QuotesPageViewModel(book, workspace, new FakeDialogs());

        page.NewCommand.Execute(null);
        page.Editor!.Customer = "Acme Elektronik";
        page.NewCommand.Execute(null);
        page.Editor!.Customer = "Başka Firma";
        Assert.Equal(2, page.Quotes.Count);

        page.SearchText = "acme";
        var item = Assert.Single(page.Quotes);
        Assert.Equal("Acme Elektronik", item.Customer);

        page.CopyCommand.Execute(null);
        Assert.Equal(3, book.Quotes.Count);
        Assert.Equal("", page.SearchText);                             // kopya görünsün diye filtre temizlenir
        Assert.Equal("TKL-2026-0003", page.SelectedQuote!.Number);
        Assert.Equal("Acme Elektronik", page.Editor!.Customer);
    }

    [Fact]
    public void Sayfa_SilOnayIster()
    {
        var (book, workspace, _, _) = Create();
        var dialogs = new FakeDialogs(confirm: false);
        var page = new QuotesPageViewModel(book, workspace, dialogs);
        page.NewCommand.Execute(null);

        page.DeleteCommand.Execute(null);
        Assert.Single(book.Quotes);
        Assert.Contains("confirm:Teklifi sil", dialogs.Shown);
    }
}

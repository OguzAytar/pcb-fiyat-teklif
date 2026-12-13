using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>
/// Parça Veritabanı'nda olmayan parçalar: KiCad içe aktarma sonrası özet ve fiyatsız kayıt açma; teklif gönderirken
/// fiyatsız BOM satırı uyarısı.
/// </summary>
public sealed class MissingPartsTests : IDisposable
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly string _csv = Path.Combine(Path.GetTempPath(), $"kicad-{Guid.NewGuid():N}.csv");

    public void Dispose()
    {
        if (File.Exists(_csv)) File.Delete(_csv);
    }

    [Fact]
    public void Ozet_EksikParcalarAnahtaraGoreToplanir_FiyatsizKayitlarAyri()
    {
        var priced = new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m };
        var noPrice = new Part { Value = "100nF", Package = "C_0805" };
        BomLine[] bom =
        [
            new() { Ref = "R1, R2", Value = "10k", Footprint = "R_0805_2012Metric", QuantityPerBoard = 2 },
            new() { Ref = "C1", Value = "100nF", Footprint = "C_0805_2012Metric", QuantityPerBoard = 1 },
            new() { Ref = "U1", Value = "MAX485", Footprint = "SOIC-8_3.9x4.9mm_P1.27mm", QuantityPerBoard = 1 },
            new() { Ref = "U2", Value = "max485 ", Footprint = "SOIC-8_3.9x4.9mm_P1.27mm", QuantityPerBoard = 1 },
            new() { Ref = "K1", Value = "RELAY", Footprint = "Relay_SPDT_Schrack", QuantityPerBoard = 1 },
        ];

        var summary = BomImportSummary.From(BomMatcher.Match(bom, new PartCatalog([priced, noPrice]), 20, 0.20m));

        Assert.Equal((5, 1, 4), (summary.LineCount, summary.PricedLineCount, summary.UnpricedLineCount));
        Assert.Equal(noPrice.Id, Assert.Single(summary.UnpricedRecords).Id);
        Assert.Equal(2, summary.Missing.Count);                                    // MAX485 ve max485 aynı anahtar
        var max = summary.Missing.Single(m => m.Package == "SOIC-8_3.9x4.9mm");
        Assert.Equal(["U1", "U2"], max.Refs);
        Assert.Equal(2, max.QuantityPerBoard);
        Assert.Equal("MAX485 | SOIC-8_3.9x4.9mm (U1, U2)", max.Display);
        Assert.False(max.ToNewPart("not").HasPrice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KiCadIceAktarma_EksikParcaIcinFiyatsizKayitAcilir(bool confirm)
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        File.WriteAllText(_csv,
            "\"Id\";\"Designator\";\"Footprint\";\"Quantity\";\"Designation\"\n" +
            "1;\"R1,R2\";\"R_0805_2012Metric\";2;\"10k\"\n" +
            "2;\"U1\";\"SOIC-8_3.9x4.9mm_P1.27mm\";1;\"MAX485\"\n");
        var dialogs = new FakeDialogs(confirm);
        var page = new BomPageViewModel(workspace, new ProductSelection(), dialogs, new FakeFiles(null, _csv), new WeakReferenceMessenger());
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);

        page.ImportKiCadCommand.Execute(null);
        page.Comparison!.UpdateExistingCommand.Execute(null);

        Assert.Equal("confirm:BOM içe aktarıldı: eksik parçalar", dialogs.Shown.Last());
        Assert.Contains("MAX485 | SOIC-8_3.9x4.9mm (U1)", dialogs.Messages.Last());
        Assert.True(page.OnlyUnpriced);
        var u1 = Assert.Single(page.VisibleLines);                                 // yalnızca fiyatsız satır görünür
        Assert.Equal("U1", u1.Ref);

        var created = workspace.Parts.SingleOrDefault(p => p.Value == "MAX485");
        Assert.Equal(confirm, created is not null);
        Assert.Equal(confirm, u1.CanOpenPart);                                     // kayıt açıldıysa "Kaydı aç"
        if (confirm) Assert.Equal($"KiCad BOM'dan eklendi ({product.Inputs.Name})", created!.Note);
    }

    [Fact]
    public void KiCadIceAktarma_HepsiFiyatliysaBilgiVerir()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        File.WriteAllText(_csv, "Designator,Footprint,Quantity,Designation\n\"R1,R2,R3\",R_0805_2012Metric,3,10k\n");
        var dialogs = new FakeDialogs();
        var page = new BomPageViewModel(workspace, new ProductSelection(), dialogs, new FakeFiles(null, _csv), new WeakReferenceMessenger());
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);

        page.ImportKiCadCommand.Execute(null);
        page.Comparison!.UpdateExistingCommand.Execute(null);

        Assert.Equal("info:BOM içe aktarıldı", dialogs.Shown.Last());
        Assert.False(page.OnlyUnpriced);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TeklifGonderirken_FiyatsizBomSatiriUyarilir(bool hasMissing)
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        if (hasMissing)
            workspace.UpdateProduct(product.Id, p => p with
            {
                Bom = [.. p.Bom, new BomLine { Ref = "U9", Value = "YOK-ENTEGRE", Footprint = "SOIC-8_3.9x4.9mm", QuantityPerBoard = 1 }],
            });
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        inventory.Load();
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        var quote = quotes.Create();
        quotes.Update(quote.Id, q => q with { Lines = [new QuoteLine { ProductId = product.Id, Quantity = 10 }] });

        var dialogs = new FakeDialogs(confirm: false);                             // uyarıyı görüp vazgeç
        using var editor = new QuoteEditorViewModel(quote.Id, quotes, workspace, dialogs);
        editor.AdvanceCommand.Execute(null);

        Assert.Equal(hasMissing, dialogs.Messages.Last().Contains("DİKKAT"));
        if (hasMissing) Assert.Contains($"{product.Inputs.Name}: 1 fiyatsız BOM satırı", dialogs.Messages.Last());
        Assert.Equal(QuoteStatus.Draft, quotes.Find(quote.Id)!.Status);            // vazgeçildi: donmadı
    }
}

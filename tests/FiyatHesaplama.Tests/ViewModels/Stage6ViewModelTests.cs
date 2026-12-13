using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Core.Reports;
using FiyatHesaplama.ViewModels.Comparison;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Settings;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Aşama 6 ekranları: teklif PDF/Excel, kademeli fiyat kutusu, ürün raporu, firma bilgileri.</summary>
public class Stage6ViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));

    /// <summary>Yazılan belgeleri bellekte tutan yazıcılar (dosya sistemi yok).</summary>
    private sealed class CapturingWriters : IQuotePdfWriter, IReportWorkbookWriter
    {
        public List<(QuoteDocument Document, CompanyProfile Company, string Path)> Pdfs { get; } = [];
        public List<string> Workbooks { get; } = [];
        public ProductReport? Report { get; private set; }
        public Exception? Fail { get; set; }

        public void Write(QuoteDocument document, CompanyProfile company, string path)
        {
            if (Fail is not null) throw Fail;
            Pdfs.Add((document, company, path));
        }

        public void WriteQuote(QuotePricing pricing, string path) => Workbooks.Add(path);

        public void WriteProducts(ProductReport report, string path)
        {
            Report = report;
            Workbooks.Add(path);
        }
    }

    private sealed record Setup(
        Workspace Workspace, QuoteBook Book, QuoteEditorViewModel Editor, CapturingWriters Writers,
        FakeFiles Files, FakeDialogs Dialogs, RecordingShell Shell, DocumentExports Exports);

    private static Setup Create(string? savePath = "C:/out/teklif.pdf", bool confirm = true)
    {
        var (workspace, _, _, _) = TestWorkspace.Create(Clock);
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        var book = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        book.Load();

        var writers = new CapturingWriters();
        var files = new FakeFiles(savePath);
        var dialogs = new FakeDialogs(confirm);
        var shell = new RecordingShell();
        var exports = new DocumentExports(writers, writers, files, dialogs, shell, workspace);

        var quote = book.Create();
        book.Update(quote.Id, q => q with { Customer = "Müşteri/Ş" });
        var editor = new QuoteEditorViewModel(quote.Id, book, workspace, dialogs, exports);
        editor.AddQuantity.Text = "5";
        editor.AddLineCommand.Execute(null);
        return new Setup(workspace, book, editor, writers, files, dialogs, shell, exports);
    }

    [Fact]
    public void TeklifPdf_FirmaBilgisiyleYazilir_DosyaAdiTemizlenir_Acilir()
    {
        var s = Create();
        var company = new CompanyProfile("OPCE");
        s.Workspace.UpdateAssumptions(s.Workspace.Assumptions with { Company = company });

        s.Editor.ExportPdfCommand.Execute(null);

        var (document, usedCompany, path) = Assert.Single(s.Writers.Pdfs);
        Assert.Equal("TKL-2026-0001 Müşteri-Ş.pdf", Assert.Single(s.Files.SuggestedNames));
        Assert.Equal(company, usedCompany);
        Assert.Equal(5, Assert.Single(document.Lines).Quantity);
        Assert.Equal([path], s.Shell.Opened);
    }

    [Fact]
    public void TeklifPdf_Vazgecilir_VeyaYazmaHatasiGosterilir()
    {
        var cancelled = Create(savePath: null);
        cancelled.Editor.ExportPdfCommand.Execute(null);
        Assert.Empty(cancelled.Writers.Pdfs);
        Assert.Empty(cancelled.Dialogs.Shown);

        var locked = Create();
        locked.Writers.Fail = new IOException("dosya kullanımda");
        locked.Editor.ExportPdfCommand.Execute(null);
        Assert.Contains("error:Kaydedilemedi", locked.Dialogs.Shown);
        Assert.Empty(locked.Shell.Opened);
    }

    [Fact]
    public void TeklifPdf_HesaplanamayanSatirdaYazilmaz()
    {
        var s = Create();
        s.Book.Update(s.Editor.QuoteId, q => q with { Lines = [.. q.Lines, new QuoteLine { ProductId = Guid.NewGuid() }] });

        s.Editor.ExportPdfCommand.Execute(null);

        Assert.Empty(s.Writers.Pdfs);
        Assert.Contains("error:PDF oluşturulamadı", s.Dialogs.Shown);
    }

    [Fact]
    public void KademeliKutusu_SatiraKaydedilir_VeOnizlemeGosterir()
    {
        var s = Create();
        var line = Assert.Single(s.Editor.Lines);
        Assert.StartsWith("Kademeli fiyat ekle", line.TierPreview);

        line.IncludeTierTable = true;

        Assert.True(Assert.Single(s.Book.Find(s.Editor.QuoteId)!.Lines).IncludeTierTable);
        Assert.Contains("5 adet:", line.TierPreview);
        Assert.Contains("100 adet:", line.TierPreview);

        s.Editor.ExportPdfCommand.Execute(null);
        Assert.Equal(5, Assert.Single(s.Writers.Pdfs).Document.Lines[0].Tiers.Count);   // 5 kademe (5 zaten içinde)
    }

    [Fact]
    public void TeklifExceli_IcKullanimAdiyla()
    {
        var s = Create(savePath: "C:/out/x.xlsx");
        s.Editor.ExportExcelCommand.Execute(null);
        Assert.Equal("TKL-2026-0001 Müşteri-Ş (iç).xlsx", Assert.Single(s.Files.SuggestedNames));
        Assert.Single(s.Writers.Workbooks);
    }

    [Fact]
    public void UrunRaporu_EkrandakiHesapAdimlariylaAyni()
    {
        var s = Create(savePath: "C:/out/r.xlsx");
        var page = new ComparisonPageViewModel(s.Workspace, s.Exports);

        page.ExportExcelCommand.Execute(null);

        var report = s.Writers.Report!;
        Assert.Equal(s.Workspace.Products.Select(p => p.Name), report.ProductNames);
        var labels = page.Rows.Where(r => !r.IsSectionHeader).Select(r => r.Label);
        Assert.Equal(labels, report.Rows.Select(r => r.Label));
        Assert.Single(report.Boms);
    }

    [Fact]
    public void FirmaBilgileri_AyarlardanKaydedilir()
    {
        var (workspace, _, _, _) = TestWorkspace.Create(Clock);
        var page = new AssumptionsPageViewModel(workspace, new FakeRateSource(1, new DateOnly(2026, 12, 13)),
            new InMemoryRateStore(), new FakeDialogs());

        page.CompanyName = "  OPCE Otomasyon ";
        page.QuoteFooter = "Ödeme peşin.";

        Assert.Equal(new CompanyProfile("OPCE Otomasyon", QuoteFooter: "Ödeme peşin."), workspace.Assumptions.Company);
    }
}

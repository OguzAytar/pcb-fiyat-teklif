using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Core.Reports;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Presentation;

namespace FiyatHesaplama.ViewModels.Services;

/// <summary>
/// Dışa aktarmaların TEK giriş noktası (bölüm 3, 9, 11): müşteri PDF'i ve iç kullanım Excel'leri.
/// Her aktarma aynı akıştan geçer: kayıt yeri sor → belgeyi kur → yaz → hata varsa göster → açılsın mı?
/// Ekranlar yalnızca "neyi" aktaracağını söyler; dosya, hata ve açma işleri burada.
/// </summary>
public sealed class DocumentExports(
    IQuotePdfWriter pdf,
    IReportWorkbookWriter workbooks,
    IFilePickerService files,
    IDialogService dialogs,
    ISystemShell shell,
    Workspace workspace)
{
    private const string PdfFilter = "PDF dosyası|*.pdf";
    private const string ExcelFilter = "Excel dosyası|*.xlsx";

    // ------------------------------------------------------------ teklif

    /// <summary>Müşteri PDF'i. Taslakta fiyatlar canlıdır; kullanıcıya dondurmayı hatırlatır.</summary>
    public string? QuotePdf(QuotePricing pricing)
    {
        QuoteDocument document;
        try
        {
            document = QuoteDocument.FromQuote(pricing);
        }
        catch (InvalidOperationException ex)
        {
            dialogs.ShowError("PDF oluşturulamadı", ex.Message);
            return null;
        }

        var hint = pricing.Quote.IsEditable
            ? "\n\nTeklif hâlâ taslak: fiyatlar ürün/kur değişince değişir. Müşteriye gönderdiyseniz " +
              "'Gönderildi' olarak işaretleyin, fiyatlar o anki değerleriyle sabitlensin."
            : "";
        return Run("Teklif PDF'ini kaydet", PdfFilter, FileName(pricing.Quote, ".pdf"),
            path => pdf.Write(document, workspace.Assumptions.Company, path), hint);
    }

    /// <summary>İç kullanım teklif Excel'i (maliyet ve kâr dahil).</summary>
    public string? QuoteExcel(QuotePricing pricing) =>
        Run("Teklif Excel'ini kaydet (iç kullanım)", ExcelFilter, FileName(pricing.Quote, " (iç).xlsx"),
            path => workbooks.WriteQuote(pricing, path));

    // ------------------------------------------------------------ ürünler

    /// <summary>Fiyat özeti PDF'i: her ürün kendi adedi ve ürün ekranındaki iskontosuyla (bölüm 9).</summary>
    public string? ProductsPdf(IReadOnlyList<ProductPricing> products, string baseName)
    {
        var document = QuoteDocument.FromProducts(products, workspace.Assumptions, workspace.Today);
        if (document.Lines.Count == 0)
        {
            dialogs.ShowError("PDF oluşturulamadı", "Hesaplanabilen ürün yok.");
            return null;
        }
        var skipped = products.Count - document.Lines.Count;
        var hint = skipped > 0 ? $"\n\n{skipped} ürün hesaplanamadığı için özete girmedi." : "";
        return Run("Fiyat özetini kaydet", PdfFilter, Safe(baseName) + " fiyat özeti.pdf",
            path => pdf.Write(document, workspace.Assumptions.Company, path), hint);
    }

    /// <summary>Ürün raporu Excel'i: karşılaştırma tablosu + her ürünün BOM'u (iç kullanım).</summary>
    public string? ProductsExcel(IReadOnlyList<ProductPricing> products, string baseName) =>
        Run("Ürün raporunu kaydet", ExcelFilter, Safe(baseName) + " rapor.xlsx",
            path => workbooks.WriteProducts(BuildReport(products), path));

    /// <summary>Rapor satırları ekrandaki hesap adımlarından (<see cref="PricingRows"/>) kurulur: rapor = ekran.</summary>
    public ProductReport BuildReport(IReadOnlyList<ProductPricing> products)
    {
        var rows = PricingRows.All.Select(def =>
        {
            var values = products.Select(def.Value).ToList();
            decimal? total = def.Summable ? values.Sum(v => v ?? 0m) : null;
            return new ReportRow(def.Section, def.Label, def.Unit, values, total, ToReport(def.Format), def.Emphasis);
        }).ToList();

        return new ProductReport(workspace.Now, workspace.Assumptions, products.Select(p => p.Product.Name).ToList(),
            rows, products.Select(ReportBom.From).ToList());
    }

    // ------------------------------------------------------------ ortak akış

    private string? Run(string title, string filter, string defaultName, Action<string> write, string hint = "")
    {
        var path = files.SaveFile(title, filter, defaultName);
        if (path is null) return null;

        try
        {
            write(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            dialogs.ShowError("Kaydedilemedi",
                $"Dosya yazılamadı. Aynı dosya başka bir programda açık olabilir.\n\n{ex.Message}");
            return null;
        }

        if (dialogs.Confirm("Kaydedildi", $"{Path.GetFileName(path)} kaydedildi.{hint}\n\nŞimdi açılsın mı?"))
            shell.OpenFile(path);
        return path;
    }

    private static string FileName(Quote quote, string suffix) =>
        Safe(string.Join(" ", new[] { quote.Number, quote.Customer }.Where(s => !string.IsNullOrWhiteSpace(s)))) + suffix;

    /// <summary>Dosya adında geçersiz karakterleri temizler.</summary>
    public static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return clean.Length == 0 ? "Teklif" : clean;
    }

    private static ReportFormat ToReport(ValueFormat format) => format switch
    {
        ValueFormat.Percent => ReportFormat.Percent,
        ValueFormat.Rate => ReportFormat.Rate,
        ValueFormat.Integer => ReportFormat.Integer,
        ValueFormat.Usd => ReportFormat.Usd,
        _ => ReportFormat.Money,
    };
}

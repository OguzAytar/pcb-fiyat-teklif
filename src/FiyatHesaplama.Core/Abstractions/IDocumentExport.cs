using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Core.Reports;

namespace FiyatHesaplama.Core.Abstractions;

/// <summary>Müşteri belgesini PDF'e yazar (Interop: QuestPDF).</summary>
public interface IQuotePdfWriter
{
    void Write(QuoteDocument document, CompanyProfile company, string path);
}

/// <summary>İç kullanım Excel raporları (Interop: ClosedXML). Bunlar maliyet ve kâr İÇERİR.</summary>
public interface IReportWorkbookWriter
{
    /// <summary>Teklif Excel'i: satırlar maliyet, kâr ve marjla; sepet toplamları (bölüm 11).</summary>
    void WriteQuote(QuotePricing pricing, string path);

    /// <summary>Ürün raporu: karşılaştırma tablosu ve her ürünün BOM'u (bölüm 3, 9).</summary>
    void WriteProducts(ProductReport report, string path);
}

using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Core.Reports;

/// <summary>Rapor hücresinin sayı biçimi. Excel'de gerçek sayı + biçim kodu olarak yazılır (metin değil).</summary>
public enum ReportFormat
{
    Money,
    Percent,
    Rate,
    Integer,
    Usd,
}

/// <summary>Karşılaştırma tablosunun bir satırı: her ürün için bir değer ve (toplanabilirse) toplam.</summary>
public sealed record ReportRow(
    string Section,
    string Label,
    string Unit,
    IReadOnlyList<decimal?> Values,
    decimal? Total,
    ReportFormat Format,
    bool Emphasis);

public sealed record ReportBomLine(
    string Ref,
    string Value,
    string Footprint,
    string Package,
    decimal QuantityPerBoard,
    string Match,
    string OzdisanCode,
    string Manufacturer,
    decimal? UnitPrice,
    decimal LineTotalExclVat,
    string Note);

/// <summary>Bir ürünün BOM sayfası (eşleşme ve fiyatlarla).</summary>
public sealed record ReportBom(string ProductName, IReadOnlyList<ReportBomLine> Lines, decimal PricedTotal, int UnpricedCount)
{
    public static ReportBom From(ProductPricing pricing) => new(
        pricing.Product.Name,
        pricing.Bom.Lines.Select(l => new ReportBomLine(
            l.Line.Ref, l.Line.Value, l.Line.Footprint, l.Package, l.Line.QuantityPerBoard, l.Status.DisplayName(),
            l.Part?.OzdisanCode ?? "", l.Part?.Manufacturer ?? "", l.Price?.UnitPrice, l.LineTotalExclVat, l.Line.Note)).ToList(),
        pricing.Bom.Summary.PricedTotal,
        pricing.Bom.Summary.UnpricedCount);
}

/// <summary>
/// Ürün raporu (bölüm 3 "Excel'e rapor", bölüm 9): seçili ürün veya tüm ürünler. İç kullanım içindir; maliyet içerir.
/// Satır tanımları (hangi değer, hangi sırayla) ViewModel katmanındaki hesap adımları listesinden gelir;
/// böylece rapor ekrandaki tabloyla birebir aynıdır.
/// </summary>
public sealed record ProductReport(
    DateTime CreatedAt,
    Assumptions Assumptions,
    IReadOnlyList<string> ProductNames,
    IReadOnlyList<ReportRow> Rows,
    IReadOnlyList<ReportBom> Boms);

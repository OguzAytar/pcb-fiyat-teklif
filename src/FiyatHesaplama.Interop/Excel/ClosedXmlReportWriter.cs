using ClosedXML.Excel;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Core.Reports;

namespace FiyatHesaplama.Interop.Excel;

/// <summary>
/// İç kullanım Excel raporları (ClosedXML): teklif dökümü maliyet/kârla (bölüm 11) ve ürün raporu (bölüm 3, 9).
/// Değerler metin değil gerçek sayı olarak yazılır; Excel'de toplanabilir, biçim kodları Türkçe Excel'de doğru görünür.
/// </summary>
public sealed class ClosedXmlReportWriter : IReportWorkbookWriter
{
    private const string Money = "#,##0.00;(#,##0.00)";
    private const string Percent = "0.0%";
    private const string Integer = "#,##0";
    private const string DateFormat = "dd.MM.yyyy";
    private static readonly XLColor HeaderFill = XLColor.FromHtml("#E8EEF7");
    private static readonly XLColor SectionFill = XLColor.FromHtml("#F3F3F3");

    // ------------------------------------------------------------ teklif

    public void WriteQuote(QuotePricing pricing, string path)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Teklif");
        var q = pricing.Quote;
        var a = pricing.Assumptions;

        sheet.Cell(1, 1).Value = $"Teklif {q.Number} — İÇ KULLANIM (maliyet ve kâr içerir)";
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);
        var info = new (string Label, XLCellValue Value, string? Format)[]
        {
            ("Müşteri", q.Customer, null),
            ("Tarih", q.Date.ToDateTime(TimeOnly.MinValue), DateFormat),
            ("Geçerlilik", q.ValidUntil is { } valid ? valid.ToDateTime(TimeOnly.MinValue) : Blank.Value, DateFormat),
            ("Durum", QuoteWorkflow.DisplayName(q.Status), null),
            ("Fiyatlar", q.Snapshot is { } s ? $"Donmuş ({s.TakenAt:dd.MM.yyyy HH:mm})" : "Canlı (güncel ürün ve kur)", null),
            ("USD/TRY kuru", a.UsdTry, "0.000"),
            ("KDV", a.VatRate, Percent),
        };
        for (var i = 0; i < info.Length; i++)
        {
            sheet.Cell(3 + i, 1).Value = info[i].Label;
            sheet.Cell(3 + i, 1).Style.Font.Bold = true;
            sheet.Cell(3 + i, 2).Value = info[i].Value;
            if (info[i].Format is { } f) sheet.Cell(3 + i, 2).Style.NumberFormat.Format = f;
            sheet.Cell(3 + i, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        }

        var headerRow = 3 + info.Length + 1;
        string[] headers =
        [
            "#", "Ürün", "Adet", "Birim maliyet", "Birim fiyat KDV hariç", "Birim fiyat KDV dahil", "İskonto %",
            "İskonto (TL/adet)", "İskontolu birim fiyat", "Satır toplamı KDV dahil", "Satır maliyeti",
            "Satır kârı (KDV hariç)", "Efektif marj", "Kademeli fiyat", "Not",
        ];
        Header(sheet, headerRow, headers);

        var r = headerRow + 1;
        for (var i = 0; i < pricing.Lines.Count; i++, r++)
        {
            var line = pricing.Lines[i];
            sheet.Cell(r, 1).Value = i + 1;
            sheet.Cell(r, 15).Value = line.Line.Note;
            sheet.Cell(r, 14).Value = line.Line.IncludeTierTable ? "Evet" : "";
            if (line.Values is not { } lv)
            {
                sheet.Cell(r, 2).Value = line.Error ?? "Hesaplanamadı";
                sheet.Cell(r, 2).Style.Font.FontColor = XLColor.Red;
                sheet.Cell(r, 3).Value = line.Line.Quantity;
                continue;
            }

            var lineProfit = lv.LineTotalInclVat / (1 + a.VatRate) - lv.LineCost;
            sheet.Cell(r, 2).Value = lv.ProductName;
            sheet.Cell(r, 3).Value = lv.Quantity;
            Number(sheet.Cell(r, 4), lv.UnitCost, Money);
            Number(sheet.Cell(r, 5), lv.UnitPriceExclVat, Money);
            Number(sheet.Cell(r, 6), lv.UnitPriceInclVat, Money);
            Number(sheet.Cell(r, 7), lv.DiscountPercent, Percent);
            Number(sheet.Cell(r, 8), lv.DiscountAmount, Money);
            Number(sheet.Cell(r, 9), lv.DiscountedUnitPrice, Money);
            Number(sheet.Cell(r, 10), lv.LineTotalInclVat, Money);
            Number(sheet.Cell(r, 11), lv.LineCost, Money);
            Number(sheet.Cell(r, 12), lineProfit, Money);
            if (line.Margin?.EffectiveMargin is { } m) Number(sheet.Cell(r, 13), m, Percent);
        }

        var t = pricing.Totals;
        r++;
        var totals = new (string Label, decimal? Value, string Format, bool Bold)[]
        {
            ("Ara toplam (KDV dahil)", t.SubtotalInclVat, Money, false),
            ("Sepet iskontosu (TL)", t.BasketDiscount.Amount, Money, false),
            ("Sepet iskontosu (%)", t.BasketDiscount.Percent, Percent, false),
            ("Genel toplam (KDV dahil)", t.GrandTotalInclVat, Money, true),
            ("Genel toplam (KDV hariç)", t.GrandTotalExclVat, Money, false),
            ("KDV", t.Vat, Money, false),
            ("Toplam maliyet", t.TotalCost, Money, false),
            ("Sepet kârı", t.Profit, Money, true),
            ("Kâr oranı (maliyet üzerinden)", t.ProfitRate, Percent, false),
        };
        foreach (var (label, value, format, bold) in totals)
        {
            sheet.Cell(r, 9).Value = label;
            sheet.Cell(r, 9).Style.Font.Bold = bold;
            if (value is { } v) Number(sheet.Cell(r, 10), v, format);
            sheet.Cell(r, 10).Style.Font.Bold = bold;
            r++;
        }
        if (!t.IsComplete)
        {
            sheet.Cell(r, 9).Value = "Hesaplanamayan satırlar toplamlara dahil değil.";
            sheet.Cell(r, 9).Style.Font.FontColor = XLColor.Red;
        }

        sheet.SheetView.FreezeRows(headerRow);
        sheet.Columns().AdjustToContents(headerRow, r);
        sheet.Column(1).Width = 14;
        workbook.SaveAs(path);
    }

    // ------------------------------------------------------------ ürün raporu

    public void WriteProducts(ProductReport report, string path)
    {
        using var workbook = new XLWorkbook();
        WriteComparison(workbook.Worksheets.Add("Karşılaştırma"), report);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Karşılaştırma" };
        foreach (var bom in report.Boms)
            WriteBom(workbook.Worksheets.Add(SheetName("BOM " + bom.ProductName, used)), bom);

        workbook.SaveAs(path);
    }

    private static void WriteComparison(IXLWorksheet sheet, ProductReport report)
    {
        var a = report.Assumptions;
        sheet.Cell(1, 1).Value = "Ürün fiyat raporu — İÇ KULLANIM";
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);
        sheet.Cell(2, 1).Value = $"Oluşturma: {report.CreatedAt:dd.MM.yyyy HH:mm} · Kur {a.UsdTry:0.000} · KDV %{a.VatRate * 100:0.#}";
        sheet.Cell(2, 1).Style.Font.FontColor = XLColor.Gray;

        const int headerRow = 4;
        var hasTotal = report.ProductNames.Count > 1;
        string[] headers = [ "Kalem", "Birim", .. report.ProductNames, .. (hasTotal ? new[] { "Tüm ürünler toplamı" } : []) ];
        Header(sheet, headerRow, headers);

        var r = headerRow + 1;
        string? section = null;
        foreach (var row in report.Rows)
        {
            if (row.Section != section)
            {
                section = row.Section;
                sheet.Cell(r, 1).Value = section;
                sheet.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = SectionFill;
                sheet.Cell(r, 1).Style.Font.Bold = true;
                r++;
            }

            sheet.Cell(r, 1).Value = row.Label;
            sheet.Cell(r, 2).Value = row.Unit;
            for (var i = 0; i < row.Values.Count; i++)
                if (row.Values[i] is { } v) Number(sheet.Cell(r, 3 + i), v, FormatOf(row.Format));
            if (hasTotal && row.Total is { } total) Number(sheet.Cell(r, 3 + row.Values.Count), total, FormatOf(row.Format));
            if (row.Emphasis) sheet.Row(r).Style.Font.Bold = true;
            r++;
        }

        sheet.SheetView.FreezeRows(headerRow);
        sheet.SheetView.FreezeColumns(2);
        sheet.Columns().AdjustToContents(headerRow, r);
    }

    private static void WriteBom(IXLWorksheet sheet, ReportBom bom)
    {
        sheet.Cell(1, 1).Value = bom.ProductName + " — BOM";
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(12);

        const int headerRow = 3;
        string[] headers =
        [
            "Ref", "Value", "Ayak izi", "Kılıf", "Kartta adet", "Eşleşme", "Özdisan kodu", "Üretici",
            "Birim fiyat (KDV hariç)", "Satır toplamı (KDV hariç)", "Not",
        ];
        Header(sheet, headerRow, headers);

        var r = headerRow + 1;
        foreach (var l in bom.Lines)
        {
            sheet.Cell(r, 1).Value = l.Ref;
            sheet.Cell(r, 2).Value = l.Value;
            sheet.Cell(r, 3).Value = l.Footprint;
            sheet.Cell(r, 4).Value = l.Package;
            Number(sheet.Cell(r, 5), l.QuantityPerBoard, "#,##0.##");
            sheet.Cell(r, 6).Value = l.Match;
            if (l.Match == "Yok") sheet.Cell(r, 6).Style.Font.FontColor = XLColor.Red;
            sheet.Cell(r, 7).Value = l.OzdisanCode;
            sheet.Cell(r, 8).Value = l.Manufacturer;
            if (l.UnitPrice is { } price) Number(sheet.Cell(r, 9), price, Money);
            Number(sheet.Cell(r, 10), l.LineTotalExclVat, Money);
            sheet.Cell(r, 11).Value = l.Note;
            r++;
        }

        sheet.Cell(r + 1, 9).Value = "Fiyatlanan toplam (kart başına)";
        sheet.Cell(r + 1, 9).Style.Font.Bold = true;
        Number(sheet.Cell(r + 1, 10), bom.PricedTotal, Money);
        sheet.Cell(r + 1, 10).Style.Font.Bold = true;
        if (bom.UnpricedCount > 0)
        {
            sheet.Cell(r + 2, 9).Value = $"{bom.UnpricedCount} satır fiyatsız";
            sheet.Cell(r + 2, 9).Style.Font.FontColor = XLColor.Red;
        }

        sheet.SheetView.FreezeRows(headerRow);
        sheet.Columns().AdjustToContents(headerRow, r);
        sheet.Column(11).Width = Math.Min(sheet.Column(11).Width, 60);
    }

    // ------------------------------------------------------------ yardımcılar

    private static void Header(IXLWorksheet sheet, int row, IReadOnlyList<string> headers)
    {
        for (var i = 0; i < headers.Count; i++) sheet.Cell(row, i + 1).Value = headers[i];
        var range = sheet.Range(row, 1, row, headers.Count);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = HeaderFill;
        range.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
    }

    private static void Number(IXLCell cell, decimal value, string format)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = format;
    }

    private static string FormatOf(ReportFormat format) => format switch
    {
        ReportFormat.Percent => Percent,
        ReportFormat.Rate => "0.000",
        ReportFormat.Integer => Integer,
        _ => Money,
    };

    /// <summary>Excel sayfa adı: en çok 31 karakter, : \ / ? * [ ] yok, kitap içinde benzersiz.</summary>
    public static string SheetName(string wanted, ISet<string> used)
    {
        var clean = new string(wanted.Select(c => ":\\/?*[]".Contains(c) ? '-' : c).ToArray()).Trim();
        if (clean.Length > 31) clean = clean[..31];
        var name = clean;
        for (var n = 2; !used.Add(name); n++)
        {
            var suffix = $" ({n})";
            name = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return name;
    }
}

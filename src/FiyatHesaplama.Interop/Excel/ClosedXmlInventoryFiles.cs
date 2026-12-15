using ClosedXML.Excel;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Inventory;

namespace FiyatHesaplama.Interop.Excel;

/// <summary>
/// Sayım dosyası okuyucu (bölüm 12). İlk sayfada iki sütun beklenir: Özdisan kodu ve sayılan adet.
/// Başlık satırı varsa ("kod"/"adet" içeren) atlanır; başlık yoksa A ve B sütunları kullanılır.
/// </summary>
public sealed class ClosedXmlStockCountReader : IStockCountReader
{
    public (IReadOnlyList<CountedItem> Items, IReadOnlyList<string> Warnings) Read(string path)
    {
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheets.First();
        var items = new List<CountedItem>();
        var warnings = new List<string>();

        foreach (var row in sheet.RowsUsed())
        {
            var code = row.Cell(1).Text();
            var quantityCell = row.Cell(2);
            if (code.Length == 0) continue;

            if (quantityCell.Decimal() is not { } quantity)
            {
                // İlk satırdaki metin büyük olasılıkla başlıktır; diğerleri uyarı.
                if (row.RowNumber() != sheet.FirstRowUsed()!.RowNumber())
                    warnings.Add($"Satır {row.RowNumber()}: '{code}' için adet okunamadı, atlandı.");
                continue;
            }
            if (quantity < 0 || quantity != decimal.Truncate(quantity))
            {
                warnings.Add($"Satır {row.RowNumber()}: '{code}' adedi ({quantity}) geçersiz, atlandı.");
                continue;
            }
            items.Add(new CountedItem(code, (int)quantity));
        }

        return (items, warnings);
    }
}

/// <summary>Malzeme ihtiyacı Excel çıktıları (bölüm 14).</summary>
public sealed class ClosedXmlRequirementExporter : IRequirementExporter
{
    private const string MoneyFormat = "#,##0.00";

    public void ExportCart(string path, SupplierCart cart, CartExportFormat format)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Sepet");
        sheet.Cell(1, 1).Value = format.CodeHeader;
        sheet.Cell(1, 2).Value = format.QuantityHeader;
        sheet.Row(1).Style.Font.Bold = true;
        for (var i = 0; i < cart.Items.Count; i++)
        {
            sheet.Cell(i + 2, 1).SetValue(cart.Items[i].Code);   // metin olarak: baştaki sıfırlar korunur
            sheet.Cell(i + 2, 2).Value = cart.Items[i].Quantity;
        }
        sheet.Columns().AdjustToContents();

        if (cart.WithoutCode.Count > 0)
        {
            var missing = workbook.Worksheets.Add("Kodu olmayanlar");
            WriteHeader(missing, "Value", "Kılıf", "Üretici", "Alınacak", "Not");
            for (var i = 0; i < cart.WithoutCode.Count; i++)
            {
                var l = cart.WithoutCode[i];
                missing.Cell(i + 2, 1).Value = l.Part.Value;
                missing.Cell(i + 2, 2).Value = l.Part.Package;
                missing.Cell(i + 2, 3).Value = l.Part.Manufacturer;
                missing.Cell(i + 2, 4).Value = l.ToBuy;
                missing.Cell(i + 2, 5).Value = "Hiçbir tedarikçide kodu yok: sepete eklenmedi";
            }
            missing.Columns().AdjustToContents();
        }

        workbook.SaveAs(path);
    }

    public void ExportList(string path, RequirementResult result, string sourceDescription, PurchaseSuppliers suppliers)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Malzeme ihtiyacı");
        sheet.Cell(1, 1).Value = $"Malzeme ihtiyacı — {sourceDescription}";
        sheet.Cell(1, 1).Style.Font.Bold = true;

        string[] headers = ["Tedarikçi", "Sipariş kodu", "Value", "Kılıf", "Üretici", "Brüt ihtiyaç", "Stok", "Rezerve", "Kullanılabilir",
            "Net ihtiyaç", "MOQ", "Kat", "Alınacak", "Fazla", "Birim fiyat", "Tutar (KDV hariç)", "Kullanıldığı ürünler",
            "Diğer tedarikçi kodları"];
        const int headerRow = 3;
        for (var c = 0; c < headers.Length; c++) sheet.Cell(headerRow, c + 1).Value = headers[c];
        sheet.Row(headerRow).Style.Font.Bold = true;

        var r = headerRow + 1;
        foreach (var l in result.Lines)
        {
            var code = suppliers.For(l.Part);
            sheet.Cell(r, 1).Value = code?.Supplier ?? "kod yok";
            sheet.Cell(r, 2).SetValue(code?.Code ?? "");   // metin olarak: baştaki sıfırlar korunur
            sheet.Cell(r, 3).Value = l.Part.Value;
            sheet.Cell(r, 4).Value = l.Part.Package;
            sheet.Cell(r, 5).Value = l.Part.Manufacturer;
            sheet.Cell(r, 6).Value = l.Gross;
            sheet.Cell(r, 7).Value = l.Stock;
            sheet.Cell(r, 8).Value = l.Reserved;
            sheet.Cell(r, 9).Value = l.Available;
            sheet.Cell(r, 10).Value = l.Net;
            sheet.Cell(r, 11).Value = l.Part.MinimumOrderQuantity;
            sheet.Cell(r, 12).Value = l.Part.OrderMultiple;
            sheet.Cell(r, 13).Value = l.ToBuy;
            sheet.Cell(r, 14).Value = l.Excess;
            if (l.UnitPrice is { } price) sheet.Cell(r, 15).Value = price;
            sheet.Cell(r, 16).Value = l.Amount;
            sheet.Cell(r, 17).Value = string.Join(", ", l.UsedIn);
            sheet.Cell(r, 18).SetValue(PurchaseSuppliers.OtherCodes(l.Part, code));
            r++;
        }
        sheet.Range(headerRow + 1, 15, Math.Max(r, headerRow + 1), 16).Style.NumberFormat.Format = MoneyFormat;

        r++;
        (string Label, decimal Value)[] totals =
        [
            ("Toplam (KDV hariç)", result.TotalExclVat),
            ("Toplam (KDV dahil)", result.TotalInclVat),
            ("Satın alma kargosu (bilgi)", result.ShippingInfo),
            ("MOQ/paket fazlası tutarı", result.ExcessAmount),
        ];
        foreach (var (label, value) in totals)
        {
            sheet.Cell(r, 15).Value = label;
            sheet.Cell(r, 16).Value = value;
            sheet.Cell(r, 16).Style.NumberFormat.Format = MoneyFormat;
            r++;
        }
        sheet.Columns().AdjustToContents();

        if (result.Unmatched.Count > 0)
        {
            var unmatched = workbook.Worksheets.Add("Eşleşmeyen BOM");
            WriteHeader(unmatched, "Ürün", "Ref", "Value", "Ayak izi", "Adet");
            for (var i = 0; i < result.Unmatched.Count; i++)
            {
                var u = result.Unmatched[i];
                unmatched.Cell(i + 2, 1).Value = u.ProductName;
                unmatched.Cell(i + 2, 2).Value = u.Ref;
                unmatched.Cell(i + 2, 3).Value = u.Value;
                unmatched.Cell(i + 2, 4).Value = u.Footprint;
                unmatched.Cell(i + 2, 5).Value = u.Quantity;
            }
            unmatched.Columns().AdjustToContents();
        }

        workbook.SaveAs(path);
    }

    private static void WriteHeader(IXLWorksheet sheet, params string[] headers)
    {
        for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
        sheet.Row(1).Style.Font.Bold = true;
    }
}

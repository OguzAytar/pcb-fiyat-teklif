using System.Text.RegularExpressions;
using ClosedXML.Excel;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Interop.Excel;

/// <summary>
/// "PCB Fiyat Hesaplama" Excel çalışma kitabını içe aktarır: Varsayımlar, Maliyet Hesabı (ürün sütunları),
/// her ürünün BOM sayfası ve Ürünler (parça veritabanı) sayfası.
/// Hücre adresleri sabit kodlanmaz; satırlar A sütunundaki etiketle, sütunlar başlık adıyla bulunur.
/// </summary>
public sealed partial class ClosedXmlWorkbookImporter : IWorkbookImporter
{
    private const string AssumptionsSheet = "Varsayımlar";
    private const string CostSheet = "Maliyet Hesabı";
    private const string PartsSheet = "Ürünler";

    public WorkbookImportResult Import(string path)
    {
        XLWorkbook workbook;
        try
        {
            // FileShare.ReadWrite: dosya Excel'de açıkken de okunabilsin.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            workbook = new XLWorkbook(stream);
        }
        catch (Exception ex)
        {
            throw new WorkbookImportException($"Excel dosyası açılamadı: {ex.Message}", ex);
        }

        using (workbook)
        {
            var warnings = new List<string>();
            var assumptions = ReadAssumptions(Sheet(workbook, AssumptionsSheet), warnings);
            var parts = ReadParts(Sheet(workbook, PartsSheet), warnings);
            var (products, excelValues) = ReadProducts(workbook, Sheet(workbook, CostSheet), warnings);

            var duplicates = new PartCatalog(parts).DuplicateKeys;
            if (duplicates.Count > 0)
                warnings.Add($"Parça veritabanında tekrar eden anahtarlar (ilk kayıt kullanılır): {string.Join(", ", duplicates)}");

            return new WorkbookImportResult(new WorkspaceData(assumptions, products, parts), excelValues, warnings);
        }
    }

    private static IXLWorksheet Sheet(XLWorkbook wb, string name) =>
        wb.Worksheets.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new WorkbookImportException($"'{name}' sayfası bulunamadı. Doğru çalışma kitabını seçtiğinizden emin olun.");

    // ------------------------------------------------------------- Varsayımlar

    private static Assumptions ReadAssumptions(IXLWorksheet s, List<string> warnings)
    {
        decimal Value(string labelStart, decimal fallback)
        {
            var row = s.FindRow(t => t.StartsWith(labelStart, StringComparison.OrdinalIgnoreCase)
                                     || t.Contains(labelStart, StringComparison.OrdinalIgnoreCase));
            var value = row?.Cell(2).Decimal();
            if (value is null) warnings.Add($"Varsayımlar: '{labelStart}' okunamadı, varsayılan ({fallback}) kullanıldı.");
            return value ?? fallback;
        }

        var d = Assumptions.Default;
        var methodText = s.FindRow(t => t.StartsWith("Marj yöntemi", StringComparison.OrdinalIgnoreCase))?.Cell(2).Text() ?? "";

        return d with
        {
            VatRate = Value("KDV oranı", d.VatRate),
            MarginMethod = methodText.StartsWith("Satış", StringComparison.OrdinalIgnoreCase)
                ? MarginMethod.OnPrice : MarginMethod.OnCost,
            HiddenCostRate = Value("Görünmeyen gider", d.HiddenCostRate),
            UsdTry = Value("USD/TRY", d.UsdTry),
            FreeShippingThresholdInclVat = Value("kargo eşiği", d.FreeShippingThresholdInclVat),
            MaterialShippingFee = Value("kargo ücreti", d.MaterialShippingFee),
        };
    }

    // ------------------------------------------------------------- Ürünler (parça veritabanı)

    private static List<Part> ReadParts(IXLWorksheet s, List<string> warnings)
    {
        var header = s.FindHeader("Tasarım (Value)", "Kılıf")
            ?? throw new WorkbookImportException("Ürünler sayfasında 'Tasarım (Value)' ve 'Kılıf' başlıkları bulunamadı.");
        var (headerRow, col) = header;
        int Col(string name) => col.GetValueOrDefault(name);

        var parts = new List<Part>();
        foreach (var row in s.RowsUsed().Where(r => r.RowNumber() > headerRow.RowNumber()))
        {
            string Text(string name) => Col(name) > 0 ? row.Cell(Col(name)).Text() : "";
            var value = Text("Tasarım (Value)");
            if (value.Length == 0) continue;

            var matchText = Text("Eşleşme türü");
            parts.Add(new Part
            {
                Value = value,
                Package = Text("Kılıf"),
                OzdisanCode = Text("Özdisan ürün kodu"),
                Manufacturer = Text("Üretici"),
                Description = Text("Ürün açıklaması"),
                UnitPrice = Col("Birim fiyat TRY (KDV hariç)") > 0 ? row.Cell(Col("Birim fiyat TRY (KDV hariç)")).Decimal() : null,
                MatchType = ParseMatchType(matchText, value, warnings),
                Note = Text("Not"),
            });
        }
        return parts;
    }

    private static PartMatchType ParseMatchType(string text, string value, List<string> warnings)
    {
        switch (text)
        {
            case "Tam": return PartMatchType.Exact;
            case "Yaklaşık": return PartMatchType.Approximate;
            case "Tahmini": return PartMatchType.Estimated;
            case "": return PartMatchType.None;   // Excel'de geçerli durum: bu parçayı kullanan BOM satırları "Yok"
            default:
                warnings.Add($"Parça '{value}': eşleşme türü '{text}' tanınmadı, belirtilmemiş kabul edildi (BOM'da 'Yok').");
                return PartMatchType.None;
        }
    }

    // ------------------------------------------------------------- Maliyet Hesabı + BOM sayfaları

    private static (List<Product>, List<ExcelReferenceValues>) ReadProducts(
        XLWorkbook wb, IXLWorksheet s, List<string> warnings)
    {
        var headerRow = s.FindRow(t => t.Equals("Kalem", StringComparison.OrdinalIgnoreCase))
            ?? throw new WorkbookImportException("Maliyet Hesabı sayfasında 'Kalem' başlık satırı bulunamadı.");

        // Etiket → satır. Aynı etiket birden çok kez geçiyorsa (ör. "Montaj / işçilik" hem girdi hem maliyet
        // bölümünde) yukarıdaki (girdi) satırı alınır.
        IXLRow? Row(string label, bool exact = false) => s.FindRow(t => exact
            ? t.Equals(label, StringComparison.OrdinalIgnoreCase)
            : t.StartsWith(label, StringComparison.OrdinalIgnoreCase));

        var rows = new
        {
            Margin = Row("Kar marjı") ?? Row("Kâr marjı"),
            Quantity = Row("Sipariş adedi"),
            PcbUsd = Row("PCB birim fiyatı (USD)"),
            PcbFixed = Row("PCB sabit gider"),
            PcbShipping = Row("PCB kargo + gümrük"),
            Assembly = Row("Montaj / işçilik"),
            Test = Row("Test / programlama"),
            Unmatched = Row("Eşleşmeyen malzemeler tahmini"),
            Packaging = Row("Ambalaj + müşteriye kargo"),
            BomMaterial = Row("BOM malzeme maliyeti"),
            MaterialShipping = Row("Malzeme kargosu", exact: true),
            TotalCost = Row("Toplam maliyet", exact: true),
            PriceInclVat = Row("Satış fiyatı (KDV dahil)", exact: true),
        };

        var products = new List<Product>();
        var excelValues = new List<ExcelReferenceValues>();

        for (var column = 2; ; column++)
        {
            var name = headerRow.Cell(column).Text();
            if (name.Length == 0 || name.StartsWith("Birim", StringComparison.OrdinalIgnoreCase)) break;

            decimal Num(IXLRow? row, string label)
            {
                var v = row?.Cell(column).Decimal();
                if (v is null) warnings.Add($"{name}: '{label}' okunamadı, 0 kabul edildi.");
                return v ?? 0m;
            }

            // Malzeme kargosu: formül yerine sabit sayı yazılmışsa (Kart Okuyucu = 150) "elle" değerdir.
            var shippingCell = rows.MaterialShipping?.Cell(column);
            decimal? manualShipping = shippingCell is { HasFormula: false } ? shippingCell.Decimal() : null;

            var bomSheetName = BomSheetName(rows.BomMaterial?.Cell(column)) ?? name;
            var bom = ReadBom(wb, bomSheetName, name, warnings);

            products.Add(new Product
            {
                SortOrder = products.Count,
                Inputs = new ProductInputs
                {
                    Name = name,
                    Margin = Num(rows.Margin, "Kar marjı"),
                    Quantity = (int)Num(rows.Quantity, "Sipariş adedi"),
                    PcbUnitPriceUsd = Num(rows.PcbUsd, "PCB birim fiyatı (USD)"),
                    PcbFixedCost = Num(rows.PcbFixed, "PCB sabit gider"),
                    PcbShipping = Num(rows.PcbShipping, "PCB kargo + gümrük"),
                    AssemblyPerBoard = Num(rows.Assembly, "Montaj / işçilik"),
                    TestPerBoard = Num(rows.Test, "Test / programlama"),
                    UnmatchedEstimatePerBoard = Num(rows.Unmatched, "Eşleşmeyen malzemeler tahmini"),
                    PackagingPerBoard = Num(rows.Packaging, "Ambalaj + müşteriye kargo"),
                    MaterialShippingManual = manualShipping,
                },
                Bom = bom,
            });

            excelValues.Add(new ExcelReferenceValues(name,
                rows.BomMaterial?.Cell(column).Decimal(),
                rows.TotalCost?.Cell(column).Decimal(),
                rows.PriceInclVat?.Cell(column).Decimal()));
        }

        if (products.Count == 0) warnings.Add("Maliyet Hesabı sayfasında ürün sütunu bulunamadı.");
        return (products, excelValues);
    }

    /// <summary>"='Kart Okuyucu V03'!L33" veya "=PLC!L85" formülünden sayfa adını çıkarır.</summary>
    private static string? BomSheetName(IXLCell? cell)
    {
        if (cell is not { HasFormula: true }) return null;
        var match = SheetReference().Match(cell.FormulaA1);
        return match.Success ? match.Groups["sheet"].Value.Replace("''", "'") : null;
    }

    [GeneratedRegex(@"^=?(?:'(?<sheet>(?:[^']|'')+)'|(?<sheet>[^!]+))!")]
    private static partial Regex SheetReference();

    private static List<BomLine> ReadBom(XLWorkbook wb, string sheetName, string productName, List<string> warnings)
    {
        var sheet = wb.Worksheets.FirstOrDefault(s => s.Name.Equals(sheetName, StringComparison.OrdinalIgnoreCase));
        if (sheet is null)
        {
            warnings.Add($"{productName}: BOM sayfası '{sheetName}' bulunamadı; BOM boş bırakıldı.");
            return [];
        }

        var header = sheet.FindHeader("Ref", "Tasarım (Value)");
        if (header is null)
        {
            warnings.Add($"{productName}: BOM sayfasında 'Ref' ve 'Tasarım (Value)' başlıkları bulunamadı.");
            return [];
        }

        var (headerRow, col) = header.Value;
        int Col(string name) => col.GetValueOrDefault(name);

        var lines = new List<BomLine>();
        foreach (var row in sheet.RowsUsed().Where(r => r.RowNumber() > headerRow.RowNumber()))
        {
            string Text(string name) => Col(name) > 0 ? row.Cell(Col(name)).Text() : "";
            var reference = Text("Ref");
            var value = Text("Tasarım (Value)");
            if (reference.Length == 0 && value.Length == 0) break;   // tablonun sonu (altında özet satırları var)

            lines.Add(new BomLine
            {
                Number = Text("Id"),
                Ref = reference,
                Value = value,
                Footprint = Text("Ayak izi"),
                QuantityPerBoard = Col("Kartta adet") > 0 ? (int)(row.Cell(Col("Kartta adet")).Decimal() ?? 0) : 0,
                Note = Text("Not"),
            });
        }
        return lines;
    }
}

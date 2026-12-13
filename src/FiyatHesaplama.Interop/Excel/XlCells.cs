using System.Globalization;
using ClosedXML.Excel;

namespace FiyatHesaplama.Interop.Excel;

/// <summary>ClosedXML hücre okuma yardımcıları. Formül hücrelerinde Excel'in kaydettiği sonuç (önbellek) okunur.</summary>
internal static class XlCells
{
    /// <summary>Formül varsa Excel'in son hesapladığı değer, yoksa hücre değeri.</summary>
    public static XLCellValue Effective(this IXLCell cell) => cell.HasFormula ? cell.CachedValue : cell.Value;

    public static string Text(this IXLCell cell)
    {
        var v = cell.Effective();
        return v.Type switch
        {
            XLDataType.Blank => "",
            XLDataType.Number => v.GetNumber().ToString(CultureInfo.InvariantCulture),
            XLDataType.Text => v.GetText().Trim(),
            XLDataType.Boolean => v.GetBoolean() ? "TRUE" : "FALSE",
            _ => cell.GetFormattedString().Trim(),
        };
    }

    /// <summary>
    /// Sayı olarak okur. Excel sayıları double'dır (15 anlamlı basamak); Convert.ToDecimal bu hassasiyeti korur.
    /// Metin olarak girilmiş sayılar (ör. "0,8") tr-TR ve invariant kurallarıyla denenir.
    /// </summary>
    public static decimal? Decimal(this IXLCell cell)
    {
        var v = cell.Effective();
        if (v.Type == XLDataType.Number) return Convert.ToDecimal(v.GetNumber());
        if (v.Type != XLDataType.Text) return null;

        var s = v.GetText().Trim();
        if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.GetCultureInfo("tr-TR"), out var tr)) return tr;
        if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var inv)) return inv;
        return null;
    }

    /// <summary>A sütununda (veya verilen sütunda) metni koşulu sağlayan ilk satır.</summary>
    public static IXLRow? FindRow(this IXLWorksheet sheet, Func<string, bool> predicate, int column = 1) =>
        sheet.RowsUsed().FirstOrDefault(r => predicate(r.Cell(column).Text()));

    /// <summary>Başlık satırını bulur: tüm beklenen başlıkları içeren ilk satır. Başlık → sütun no.</summary>
    public static (IXLRow Row, Dictionary<string, int> Columns)? FindHeader(this IXLWorksheet sheet, params string[] required)
    {
        foreach (var row in sheet.RowsUsed().Take(20))
        {
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in row.CellsUsed())
            {
                var text = cell.Text();
                if (text.Length > 0) columns.TryAdd(text, cell.Address.ColumnNumber);
            }
            if (required.All(columns.ContainsKey)) return (row, columns);
        }
        return null;
    }
}

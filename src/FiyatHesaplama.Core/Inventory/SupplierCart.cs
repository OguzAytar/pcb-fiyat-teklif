using System.Globalization;
using System.Text;

namespace FiyatHesaplama.Core.Inventory;

/// <summary>Sepet çıktısı biçimi (bölüm 14). Varsayılan Özdisan'ınki: "Ürün Kodu;Adet", noktalı virgül, UTF-8 BOM.</summary>
public sealed record CartExportFormat(string CodeHeader = "Ürün Kodu", string QuantityHeader = "Adet", string Separator = ";")
{
    public static CartExportFormat Default { get; } = new();
}

/// <summary>Sepete girecek satır.</summary>
public sealed record CartItem(string Code, int Quantity);

/// <summary>
/// Bir tedarikçinin sepet çıktısı: yalnızca Alınacak > 0 olan satırlar, o tedarikçideki kodla
/// (<see cref="Bom.Part.CodeFor"/>: Özdisan ya da LCSC, Mouser…). O tedarikçide kodu olmayanlar ayrıca listelenir.
/// </summary>
public sealed record SupplierCart(string Supplier, IReadOnlyList<CartItem> Items, IReadOnlyList<RequirementLine> WithoutCode)
{
    public static SupplierCart From(IEnumerable<RequirementLine> lines, string supplier = Bom.SupplierCodeList.Ozdisan)
    {
        var toBuy = lines.Where(l => l.ToBuy > 0).Select(l => (Line: l, Code: l.Part.CodeFor(supplier))).ToList();
        return new SupplierCart(supplier,
            toBuy.Where(x => x.Code.Length > 0).Select(x => new CartItem(x.Code, x.Line.ToBuy)).ToList(),
            toBuy.Where(x => x.Code.Length == 0).Select(x => x.Line).ToList());
    }

    /// <summary>CSV metni (BOM'u dosyaya yazan taraf ekler: <see cref="Encoding"/>).</summary>
    public string ToCsv(CartExportFormat format)
    {
        var sb = new StringBuilder();
        sb.Append(Escape(format.CodeHeader, format.Separator)).Append(format.Separator)
          .Append(Escape(format.QuantityHeader, format.Separator)).Append("\r\n");
        foreach (var item in Items)
            sb.Append(Escape(item.Code, format.Separator)).Append(format.Separator)
              .Append(item.Quantity.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>UTF-8 BOM'lu (Excel Türkçe karakterleri doğru açsın).</summary>
    public static Encoding Encoding { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    private static string Escape(string value, string separator) =>
        value.Contains(separator) || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
}

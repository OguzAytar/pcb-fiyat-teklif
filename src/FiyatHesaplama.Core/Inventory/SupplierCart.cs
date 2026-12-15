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
/// Bir tedarikçinin sepet çıktısı: Alınacak > 0 olan ve bu tedarikçiye düşen satırlar (<see cref="PurchaseSuppliers"/>),
/// o tedarikçideki kodla. Başka tedarikçiye düşenler o tedarikçinin sepetindedir (<see cref="OtherSuppliers"/>: yalnızca sayı);
/// hiçbir tedarikçide kodu olmayanlar <see cref="WithoutCode"/> içinde ayrıca listelenir.
/// </summary>
public sealed record SupplierCart(string Supplier, IReadOnlyList<CartItem> Items, IReadOnlyList<RequirementLine> WithoutCode)
{
    /// <summary>Bu sepete girmeyip başka tedarikçiden alınacak kalemler: tedarikçi → kalem sayısı.</summary>
    public IReadOnlyList<(string Supplier, int Items)> OtherSuppliers { get; init; } = [];

    /// <param name="choice">Elle tedarikçi seçimleri; null ise her parça varsayılan tedarikçisine düşer.</param>
    public static SupplierCart From(IEnumerable<RequirementLine> lines, string supplier = Bom.SupplierCodeList.Ozdisan,
        PurchaseSuppliers? choice = null)
    {
        choice ??= new PurchaseSuppliers();
        var toBuy = lines.Where(l => l.ToBuy > 0).Select(l => (Line: l, Code: choice.For(l.Part))).ToList();
        bool Here(Bom.SupplierCode c) => Bom.SupplierPriceList.SameSupplier(c.Supplier, supplier);

        return new SupplierCart(supplier,
            toBuy.Where(x => x.Code is { } c && Here(c)).Select(x => new CartItem(x.Code!.Code, x.Line.ToBuy)).ToList(),
            toBuy.Where(x => x.Code is null).Select(x => x.Line).ToList())
        {
            OtherSuppliers = toBuy.Where(x => x.Code is { } c && !Here(c))
                .GroupBy(x => x.Code!.Supplier.ToUpper(CultureInfo.GetCultureInfo("tr-TR")))
                .Select(g => (g.First().Code!.Supplier, g.Count()))
                .ToList(),
        };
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

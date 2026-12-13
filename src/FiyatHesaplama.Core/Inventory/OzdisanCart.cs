using System.Globalization;
using System.Text;

namespace FiyatHesaplama.Core.Inventory;

/// <summary>Özdisan sepet çıktısı biçimi (bölüm 14). Varsayılan: "Ürün Kodu;Adet", noktalı virgül, UTF-8 BOM.</summary>
public sealed record CartExportFormat(string CodeHeader = "Ürün Kodu", string QuantityHeader = "Adet", string Separator = ";")
{
    public static CartExportFormat Default { get; } = new();
}

/// <summary>Sepete girecek satır.</summary>
public sealed record CartItem(string Code, int Quantity);

/// <summary>Özdisan sepet çıktısı: yalnızca Alınacak > 0 olan satırlar; kodu olmayanlar ayrıca listelenir.</summary>
public sealed record OzdisanCart(IReadOnlyList<CartItem> Items, IReadOnlyList<RequirementLine> WithoutCode)
{
    public static OzdisanCart From(IEnumerable<RequirementLine> lines)
    {
        var toBuy = lines.Where(l => l.ToBuy > 0).ToList();
        return new OzdisanCart(
            toBuy.Where(l => !string.IsNullOrWhiteSpace(l.Part.OzdisanCode))
                 .Select(l => new CartItem(l.Part.OzdisanCode.Trim(), l.ToBuy)).ToList(),
            toBuy.Where(l => string.IsNullOrWhiteSpace(l.Part.OzdisanCode)).ToList());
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

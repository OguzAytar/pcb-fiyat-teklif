using System.Collections;
using System.Globalization;

namespace FiyatHesaplama.Core.Bom;

/// <summary>Tedarikçi fiyatının para birimi. TRY dışındakiler varsayımlardaki kurla TL'ye çevrilir.</summary>
public enum PriceCurrency
{
    TRY,
    USD,
}

/// <summary>Bir tedarikçinin birim fiyatı (KDV hariç) ve girildiği gün.</summary>
/// <param name="Date">Fiyatın girildiği / değiştiği gün; yaş uyarısı bununla çalışır.</param>
public sealed record SupplierPrice(string Supplier, decimal Price, PriceCurrency Currency, DateOnly? Date)
{
    /// <summary>TL karşılığı (KDV hariç). USD fiyat güncel kurla çevrilir; kur yoksa (0) null.</summary>
    public decimal? ToTry(decimal usdTry) => Currency switch
    {
        PriceCurrency.TRY => Price,
        PriceCurrency.USD when usdTry > 0 => Math.Round(Price * usdTry, 6),
        _ => null,
    };

    /// <summary>Aynı fiyat mı (tarih hariç)? Tarih damgası bununla korunur.</summary>
    public bool SamePriceAs(SupplierPrice other) =>
        Price == other.Price && Currency == other.Currency && SupplierPriceList.SameSupplier(Supplier, other.Supplier);
}

/// <summary>
/// Bir parçanın tedarikçi fiyatları (tedarikçi başına bir fiyat). Değer nesnesi: içerik eşitliği vardır, böylece
/// <see cref="Part"/> record eşitliği liste referansına takılmaz. Saklama biçimi satır başına
/// "Tedarikçi\tFiyat\tParaBirimi\tTarih" (değişmez kültür).
/// </summary>
public sealed class SupplierPriceList : IReadOnlyList<SupplierPrice>, IEquatable<SupplierPriceList>
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private readonly SupplierPrice[] _items;

    private SupplierPriceList(SupplierPrice[] items) => _items = items;

    public static SupplierPriceList Empty { get; } = new([]);

    public static SupplierPriceList Of(IEnumerable<SupplierPrice> items)
    {
        var list = new List<SupplierPrice>();
        foreach (var item in items)
        {
            var supplier = item.Supplier.Trim();
            if (supplier.Length == 0) continue;
            // Aynı tedarikçi yeniden gelirse fiyatı güncellenir; sırası ve ilk yazımı korunur (With ile aynı kural).
            var index = list.FindIndex(p => SameSupplier(p.Supplier, supplier));
            if (index >= 0) list[index] = item with { Supplier = list[index].Supplier };
            else list.Add(item with { Supplier = supplier });
        }
        return list.Count == 0 ? Empty : new SupplierPriceList([.. list]);
    }

    /// <summary>Tedarikçi adı karşılaştırması: Türkçe kültürde büyük/küçük harf duyarsız ("özdisan" = "ÖZDİSAN").</summary>
    public static bool SameSupplier(string a, string b) =>
        string.Compare(a.Trim(), b.Trim(), Tr, CompareOptions.IgnoreCase) == 0;

    public SupplierPrice? Find(string? supplier) =>
        supplier is null ? null : _items.FirstOrDefault(p => SameSupplier(p.Supplier, supplier));

    /// <summary>Tedarikçinin fiyatını ekler ya da değiştirir (sıra korunur; var olan adın yazımı korunur).</summary>
    public SupplierPriceList With(SupplierPrice price)
    {
        var index = Array.FindIndex(_items, p => SameSupplier(p.Supplier, price.Supplier));
        if (index < 0) return Of([.. _items, price]);
        var copy = (SupplierPrice[])_items.Clone();
        copy[index] = price with { Supplier = _items[index].Supplier };
        return new SupplierPriceList(copy);
    }

    public SupplierPriceList Without(string supplier) => Of(_items.Where(p => !SameSupplier(p.Supplier, supplier)));

    /// <summary>En düşük TL karşılığı olan fiyat (kur yoksa USD fiyatlar atlanır).</summary>
    public SupplierPrice? Cheapest(decimal usdTry) =>
        _items.Where(p => p.ToTry(usdTry) is not null).OrderBy(p => p.ToTry(usdTry)).FirstOrDefault();

    /// <summary>
    /// Tarih damgası: fiyatı değişen ya da yeni girilen tedarikçiye bugün, değişmeyene eski tarihi yazılır
    /// (<see cref="Pricing.PriceAge.Stamp"/> ile aynı kural).
    /// </summary>
    public SupplierPriceList Stamp(SupplierPriceList? previous, DateOnly today) =>
        _items.Length == 0 ? Empty : new SupplierPriceList(_items.Select(p =>
            previous?.Find(p.Supplier) is { } old && old.SamePriceAs(p)
                ? p with { Date = old.Date ?? p.Date ?? today }
                : p with { Date = today }).ToArray());

    /// <summary>Tedarikçi adında saklama biçimini bozan karakter var mı?</summary>
    public static bool IsValidSupplierName(string name) =>
        name.Trim().Length > 0 && name.IndexOfAny(['\t', '\n', '\r']) < 0;

    public string ToStorage() => string.Join("\n", _items.Select(p => string.Join("\t",
        p.Supplier, p.Price.ToString(CultureInfo.InvariantCulture), p.Currency.ToString(),
        p.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "")));

    /// <summary>Saklanan metni okur; bozuk satırlar atlanır (veri kaybı yerine eksik satır).</summary>
    public static SupplierPriceList FromStorage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Empty;
        var items = new List<SupplierPrice>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.TrimEnd('\r').Split('\t');
            if (f.Length < 3
                || !decimal.TryParse(f[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var price)
                || !Enum.TryParse<PriceCurrency>(f[2], out var currency)) continue;
            DateOnly? date = f.Length > 3 && DateOnly.TryParseExact(f[3], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            items.Add(new SupplierPrice(f[0], price, currency, date));
        }
        return Of(items);
    }

    public int Count => _items.Length;
    public SupplierPrice this[int index] => _items[index];
    public IEnumerator<SupplierPrice> GetEnumerator() => ((IEnumerable<SupplierPrice>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(SupplierPriceList? other) => other is not null && _items.SequenceEqual(other._items);
    public override bool Equals(object? obj) => Equals(obj as SupplierPriceList);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item);
        return hash.ToHashCode();
    }
}

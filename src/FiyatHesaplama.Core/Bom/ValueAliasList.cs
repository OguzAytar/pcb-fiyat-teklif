using System.Collections;

namespace FiyatHesaplama.Core.Bom;

/// <summary>
/// Bir parça kaydının eş değerleri: aynı fiziksel parçanın BOM'larda geçen başka adları (ör. bir buton için "ARTI",
/// "OK", "MENU"). Aynı kılıftaki bu değerli BOM satırları bu kayda bağlanır. Değer nesnesi: içerik eşitliği vardır
/// (record eşitliği liste referansına takılmasın). Metin biçimi: "ARTI; OK; MENU".
/// </summary>
public sealed class ValueAliasList : IReadOnlyList<string>, IEquatable<ValueAliasList>
{
    private readonly string[] _items;

    private ValueAliasList(string[] items) => _items = items;

    public static ValueAliasList Empty { get; } = new([]);

    /// <summary>Boşlar atılır, büyük/küçük harf duyarsız tekrarlar birleşir (ilk yazım korunur).</summary>
    public static ValueAliasList Of(IEnumerable<string> values)
    {
        var list = values.Select(v => v.Trim()).Where(v => v.Length > 0)
            .DistinctBy(v => v, StringComparer.OrdinalIgnoreCase).ToArray();
        return list.Length == 0 ? Empty : new ValueAliasList(list);
    }

    public static ValueAliasList Parse(string? text) =>
        string.IsNullOrWhiteSpace(text) ? Empty : Of(text.Split(';'));

    /// <summary>Kendi değeri listeden çıkarılır (kayıt zaten o değerle eşleşir).</summary>
    public ValueAliasList Without(string value) =>
        Of(_items.Where(v => !string.Equals(v, value.Trim(), StringComparison.OrdinalIgnoreCase)));

    public ValueAliasList Union(IEnumerable<string> values) => Of([.. _items, .. values]);

    public override string ToString() => string.Join("; ", _items);

    public int Count => _items.Length;
    public string this[int index] => _items[index];
    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(ValueAliasList? other) => other is not null && _items.SequenceEqual(other._items);
    public override bool Equals(object? obj) => Equals(obj as ValueAliasList);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

using System.Collections;

namespace FiyatHesaplama.Core.Bom;

/// <summary>Bir tedarikçideki sipariş kodu (ör. LCSC: C25804).</summary>
public sealed record SupplierCode(string Supplier, string Code);

/// <summary>
/// Parçanın tedarikçi kodları: tedarikçi adı serbesttir (LCSC, Mouser, DigiKey, Direnc.net…), her tedarikçide bir kod.
/// Metin biçimi tek hücrede düzenlenebilsin diye <c>"LCSC: C25804; Mouser: 603-RC0805FR-071KL"</c>.
/// Değer nesnesidir: içerikle karşılaştırılır (<see cref="Part"/> kayıt eşitliği bozulmasın), sıra korunur.
/// Özdisan kodu ayrı alandadır (<see cref="Part.OzdisanCode"/>); bu listede tekrar yazılamaz.
/// </summary>
public sealed class SupplierCodeList : IReadOnlyList<SupplierCode>, IEquatable<SupplierCodeList>
{
    /// <summary>Yerleşik tedarikçi: kodu <see cref="Part.OzdisanCode"/> alanındadır.</summary>
    public const string Ozdisan = "Özdisan";

    private static readonly StringComparer NameComparer = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);

    private readonly IReadOnlyList<SupplierCode> _items;

    private SupplierCodeList(IReadOnlyList<SupplierCode> items) => _items = items;

    public static SupplierCodeList Empty { get; } = new([]);

    /// <exception cref="ArgumentException">Boş ad/kod, aynı tedarikçi iki kez ya da Özdisan.</exception>
    public static SupplierCodeList Of(IEnumerable<SupplierCode> codes)
    {
        var list = codes.Select(c => new SupplierCode(c.Supplier.Trim(), c.Code.Trim())).ToList();
        if (Validate(list) is { } error) throw new ArgumentException(error, nameof(codes));
        return list.Count == 0 ? Empty : new SupplierCodeList(list);
    }

    public int Count => _items.Count;

    public SupplierCode this[int index] => _items[index];

    /// <summary>Tedarikçinin kodu (ad büyük/küçük harf duyarsız); yoksa null.</summary>
    public string? Find(string supplier) =>
        _items.FirstOrDefault(c => NameComparer.Equals(c.Supplier, supplier.Trim()))?.Code;

    /// <summary>Kodu ekler, değiştirir; boş kod tedarikçiyi çıkarır. Var olan tedarikçinin yazımı korunur.</summary>
    public SupplierCodeList With(string supplier, string? code)
    {
        var name = _items.FirstOrDefault(c => NameComparer.Equals(c.Supplier, supplier.Trim()))?.Supplier ?? supplier;
        var rest = _items.Where(c => !NameComparer.Equals(c.Supplier, name));
        return Of(string.IsNullOrWhiteSpace(code) ? rest : rest.Append(new SupplierCode(name, code)));
    }

    // ------------------------------------------------------------ metin biçimi

    /// <returns>"LCSC: C25804; Mouser: 603-RC0805FR-071KL" (boş liste → "").</returns>
    public override string ToString() => string.Join("; ", _items.Select(c => $"{c.Supplier}: {c.Code}"));

    /// <summary>
    /// Metni ayrıştırır. Her öğe "Tedarikçi: kod"; ayraç ilk iki nokta üst üstedir (kodda ':' olabilir).
    /// Boş metin = kod yok.
    /// </summary>
    public static bool TryParse(string? text, out SupplierCodeList codes, out string? error)
    {
        codes = Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var list = new List<SupplierCode>();
        foreach (var raw in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = raw.IndexOf(':');
            if (colon <= 0 || colon == raw.Length - 1)
            {
                error = $"'{raw}' okunamadı. Biçim: Tedarikçi: kod; Tedarikçi: kod (ör. LCSC: C25804; Mouser: 603-RC0805).";
                return false;
            }
            list.Add(new SupplierCode(raw[..colon].Trim(), raw[(colon + 1)..].Trim()));
        }

        error = Validate(list);
        if (error is not null) return false;
        codes = list.Count == 0 ? Empty : new SupplierCodeList(list);
        return true;
    }

    /// <summary>Veritabanından okurken: okunamayan metin (elle bozulmuş kayıt) boş listeye düşer, açılış durmaz.</summary>
    public static SupplierCodeList ParseOrEmpty(string? text) => TryParse(text, out var codes, out _) ? codes : Empty;

    private static string? Validate(IReadOnlyList<SupplierCode> list)
    {
        if (list.FirstOrDefault(c => c.Supplier.Length == 0 || c.Code.Length == 0) is { } blank)
            return $"'{blank.Supplier}: {blank.Code}' eksik: tedarikçi adı ve kod ikisi de gerekli.";
        if (list.FirstOrDefault(c => c.Supplier.Contains(';') || c.Supplier.Contains(':')) is { } bad)
            return $"Tedarikçi adında ';' ya da ':' olamaz: '{bad.Supplier}'.";
        if (list.FirstOrDefault(c => c.Code.Contains(';')) is { } badCode)
            return $"Kodda ';' olamaz: '{badCode.Code}'.";
        if (list.Any(c => NameComparer.Equals(c.Supplier, Ozdisan)))
            return "Özdisan kodu kendi sütununa yazılır.";
        if (list.GroupBy(c => c.Supplier, NameComparer).FirstOrDefault(g => g.Count() > 1) is { } dup)
            return $"{dup.Key} iki kez yazılmış (her tedarikçide bir kod).";
        return null;
    }

    // ------------------------------------------------------------ eşitlik ve sayım

    public bool Equals(SupplierCodeList? other) => other is not null && _items.SequenceEqual(other._items);

    public override bool Equals(object? obj) => Equals(obj as SupplierCodeList);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var c in _items) hash.Add(c);
        return hash.ToHashCode();
    }

    public IEnumerator<SupplierCode> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

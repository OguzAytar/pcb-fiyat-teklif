namespace FiyatHesaplama.Core.Bom;

/// <summary>Eşleşme türü. Renkler: None kırmızı, Estimated sarı, Approximate turuncu (bölüm 7).</summary>
public enum PartMatchType
{
    /// <summary>"Tam"</summary>
    Exact,

    /// <summary>"Yaklaşık"</summary>
    Approximate,

    /// <summary>"Tahmini"</summary>
    Estimated,

    /// <summary>"Yok": kayıt bulunamadı veya fiyatı boş.</summary>
    None,
}

/// <param name="MinQuantity">Bu kademenin geçerli olduğu en az adet (ör. 10 → "10+").</param>
/// <param name="UnitPrice">TRY, KDV hariç.</param>
public sealed record PriceBreak(int MinQuantity, decimal UnitPrice);

/// <summary>Parça veritabanı kaydı (bölüm 7, 13, 17).</summary>
public sealed record Part
{
    public required string Value { get; init; }

    /// <summary>Kılıf (ör. C_0805).</summary>
    public string Package { get; init; } = "";

    /// <summary>Anahtar = Trim(Value)|Kılıf.</summary>
    public string Key => PartKey.Create(Value, Package);

    public string OzdisanCode { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>Birim fiyat, TRY, KDV hariç. Kademe tanımlıysa kademeler önceliklidir.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>Kaydın eşleşme türü: Tam / Yaklaşık / Tahmini (None burada kullanılmaz).</summary>
    public PartMatchType MatchType { get; init; } = PartMatchType.Exact;

    /// <summary>Minimum sipariş adedi (bölüm 13). En az 1.</summary>
    public int MinimumOrderQuantity { get; init; } = 1;

    /// <summary>Sipariş katı / paket adedi (bölüm 13). En az 1.</summary>
    public int OrderMultiple { get; init; } = 1;

    /// <summary>Opsiyonel fiyat kademeleri (bölüm 17).</summary>
    public IReadOnlyList<PriceBreak> PriceBreaks { get; init; } = [];

    public string Note { get; init; } = "";

    /// <summary>Kademe veya birim fiyat tanımlı mı? (Fiyatsız kayıt eşleşse bile satır "Yok" olur.)</summary>
    public bool HasPrice => PriceBreaks.Count > 0 || UnitPrice.HasValue;
}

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

    /// <summary>"Yok": BOM satırında kayıt bulunamadı veya fiyatı boş. Parça kaydında "tür belirtilmemiş" demektir; o parçayı kullanan satırlar da "Yok" olur (Excel ile aynı).</summary>
    None,
}

public static class PartMatchTypes
{
    /// <summary>Arayüz ve raporlarda görünen Türkçe ad (Excel'deki "Eşleşme" sütunu).</summary>
    public static string DisplayName(this PartMatchType status) => status switch
    {
        PartMatchType.Exact => "Tam",
        PartMatchType.Approximate => "Yaklaşık",
        PartMatchType.Estimated => "Tahmini",
        _ => "Yok",
    };
}

/// <param name="MinQuantity">Bu kademenin geçerli olduğu en az adet (ör. 10 → "10+").</param>
/// <param name="UnitPrice">TRY, KDV hariç.</param>
public sealed record PriceBreak(int MinQuantity, decimal UnitPrice);

/// <summary>Parça veritabanı kaydı (bölüm 7, 13, 17).</summary>
public sealed record Part
{
    /// <summary>Kalıcı kimlik (veritabanı).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Value { get; init; }

    /// <summary>Kılıf (ör. C_0805).</summary>
    public string Package { get; init; } = "";

    /// <summary>Anahtar = Trim(Value)|Kılıf (karşılaştırma büyük/küçük harf duyarsız).</summary>
    public string Key => PartKey.Create(Value, Package);

    public string OzdisanCode { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>Birim fiyat, TRY, KDV hariç. Kademe tanımlıysa kademeler önceliklidir.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>Fiyatın girildiği / içe aktarıldığı gün (bölüm 18). Bilinmiyorsa null (yaş uyarısı verilmez).</summary>
    public DateOnly? PriceDate { get; init; }

    /// <summary>Kaydın eşleşme türü: Tam / Yaklaşık / Tahmini, ya da None (belirtilmemiş → BOM satırı "Yok").</summary>
    public PartMatchType MatchType { get; init; } = PartMatchType.Exact;

    /// <summary>Minimum sipariş adedi (bölüm 13). En az 1.</summary>
    public int MinimumOrderQuantity { get; init; } = 1;

    /// <summary>Sipariş katı / paket adedi (bölüm 13). En az 1.</summary>
    public int OrderMultiple { get; init; } = 1;

    /// <summary>Opsiyonel fiyat kademeleri (bölüm 17).</summary>
    public IReadOnlyList<PriceBreak> PriceBreaks { get; init; } = [];

    /// <summary>Kritik stok seviyesi (bölüm 12): kullanılabilir bunun altındaysa listede işaretlenir. Boş = takip yok.</summary>
    public int? CriticalLevel { get; init; }

    /// <summary>Raf / konum (bilgi).</summary>
    public string Location { get; init; } = "";

    public string Note { get; init; } = "";

    /// <summary>Kademe veya birim fiyat tanımlı mı? (Fiyatsız kayıt eşleşse bile satır "Yok" olur.)</summary>
    public bool HasPrice => PriceBreaks.Count > 0 || UnitPrice.HasValue;
}

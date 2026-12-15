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

    /// <summary>
    /// "Maliyetsiz": BOM satırı bilerek maliyet dışı (test noktası, montaj deliği, fiducial…). Parça kaydı aranmaz,
    /// maliyete, fiyatsız sayısına, malzeme ihtiyacına ve stok düşümüne girmez. Yalnızca BOM satırları için; parça kaydı türü değildir.
    /// </summary>
    NotCosted,
}

public static class PartMatchTypes
{
    /// <summary>Arayüz ve raporlarda görünen Türkçe ad (Excel'deki "Eşleşme" sütunu).</summary>
    public static string DisplayName(this PartMatchType status) => status switch
    {
        PartMatchType.Exact => "Tam",
        PartMatchType.Approximate => "Yaklaşık",
        PartMatchType.Estimated => "Tahmini",
        PartMatchType.NotCosted => "Maliyetsiz",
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

    /// <summary>
    /// Eş değerler: aynı fiziksel parçanın BOM'lardaki başka adları (ör. buton için "ARTI", "OK"). Aynı kılıftaki bu
    /// değerli satırlar da bu kayda bağlanır. Tam anahtarı olan ayrı bir kayıt varsa o önceliklidir.
    /// </summary>
    public ValueAliasList ValueAliases { get; init; } = ValueAliasList.Empty;

    /// <summary>
    /// Değerden bağımsız eşleş: bu kılıftaki, başka bir kayıtla (anahtar ya da eş değer) eşleşmeyen HER BOM satırı bu
    /// kayda bağlanır. Değeri işlev adı olan parçalar içindir (butonlar, klemensler). Varsayılan kapalı (Excel kuralı).
    /// </summary>
    public bool MatchAnyValue { get; init; }

    public string OzdisanCode { get; init; } = "";

    /// <summary>Diğer tedarikçilerdeki kodlar (LCSC, Mouser…). Özdisan kodu <see cref="OzdisanCode"/> alanındadır.</summary>
    public SupplierCodeList SupplierCodes { get; init; } = SupplierCodeList.Empty;

    /// <summary>Tedarikçideki kod: "Özdisan" için <see cref="OzdisanCode"/>, diğerleri için <see cref="SupplierCodes"/>. Yoksa "".</summary>
    public string CodeFor(string supplier) =>
        string.Equals(supplier.Trim(), SupplierCodeList.Ozdisan, StringComparison.CurrentCultureIgnoreCase)
            ? OzdisanCode.Trim()
            : SupplierCodes.Find(supplier) ?? "";

    /// <summary>Tüm tedarikçi kodları: önce Özdisan (doluysa), sonra <see cref="SupplierCodes"/> girildiği sırayla.</summary>
    public IReadOnlyList<SupplierCode> AllSupplierCodes =>
        OzdisanCode.Trim() is { Length: > 0 } ozdisan
            ? [new SupplierCode(SupplierCodeList.Ozdisan, ozdisan), .. SupplierCodes]
            : [.. SupplierCodes];

    /// <summary>
    /// Satın almada varsayılan tedarikçi ve kodu: maliyet tedarikçisi (<see cref="CostSupplier"/>, orada kodu varsa) →
    /// Özdisan (kodu varsa) → tedarikçi kodlarındaki ilk tedarikçi. Hiçbir tedarikçide kodu yoksa null.
    /// </summary>
    public SupplierCode? DefaultPurchaseCode
    {
        get
        {
            var all = AllSupplierCodes;
            var cost = string.IsNullOrWhiteSpace(CostSupplier) ? null
                : all.FirstOrDefault(c => SupplierPriceList.SameSupplier(c.Supplier, CostSupplier));
            return cost ?? all.FirstOrDefault();
        }
    }

    /// <summary>
    /// Parçalarda geçen tedarikçiler: önce Özdisan (yerleşik), sonra kodlarda yazıldığı biçimiyle alfabetik.
    /// Sepet çıktısında tedarikçi seçimi buradan gelir.
    /// </summary>
    public static IReadOnlyList<string> SuppliersIn(IEnumerable<Part> parts) =>
    [
        SupplierCodeList.Ozdisan,
        .. parts.SelectMany(p => p.SupplierCodes.Select(c => c.Supplier).Concat(p.SupplierPrices.Select(x => x.Supplier)))
            .Where(s => !SupplierPriceList.SameSupplier(s, SupplierCodeList.Ozdisan))
            .DistinctBy(s => s.ToUpper(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")))
            .OrderBy(s => s, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true)),
    ];
    public string Manufacturer { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>Üretici parça numarası (ör. MAX3485ESA+). Değer (Value) tasarımdaki addır; bu, alınan gerçek parçadır.</summary>
    public string ManufacturerPartNumber { get; init; } = "";

    /// <summary>Tolerans (ör. "%1"). Bilgi amaçlı; alternatifleri karşılaştırırken gösterilir.</summary>
    public string Tolerance { get; init; } = "";

    /// <summary>Güç / gerilim / akım değeri (ör. "1/8W", "50V"). Bilgi amaçlı.</summary>
    public string Rating { get; init; } = "";

    /// <summary>
    /// Aynı Değer + Kılıf için birden çok kayıt (ör. ROYALOHM ve SAMSUNG 1K) varsa BOM eşleştirmesi ve maliyet
    /// "ana" kayıttan yapılır; diğerleri otomatik olarak alternatiftir. Tek kayıtlı anahtarda her zaman anadır.
    /// </summary>
    public bool IsPrimary { get; init; } = true;

    /// <summary>
    /// Elle bağlanan alternatifler (farklı değer/kılıf, ör. MAX3485ESA+ ↔ ST3485EB). Bağ iki yönlüdür ve geçişlidir;
    /// bir tarafta kayıtlı olması yeter (<see cref="PartCatalog.Alternatives"/>). Alternatif olmak yalnızca adaylıktır:
    /// kullanmak için ürün ya da teklif düzeyinde onay gerekir.
    /// </summary>
    public IReadOnlyList<Guid> LinkedAlternativeIds { get; init; } = [];

    /// <summary>Listelerde kısa tanım: "MAX3485ESA · Maxim · %1 · 1/8W".</summary>
    public string Summary => string.Join(" · ", new[] { ManufacturerPartNumber.Length > 0 ? ManufacturerPartNumber : Value, Manufacturer, Tolerance, Rating }.Where(s => s.Length > 0));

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

    /// <summary>Tedarikçi fiyatları (TRY ya da USD, tarihli). Karşılaştırma içindir; maliyete yalnızca <see cref="CostSupplier"/> girer.</summary>
    public SupplierPriceList SupplierPrices { get; init; } = SupplierPriceList.Empty;

    /// <summary>
    /// Maliyette kullanılan tedarikçi. Boşsa <see cref="UnitPrice"/> / <see cref="PriceBreaks"/> kullanılır (varsayılan).
    /// Doluysa o tedarikçinin fiyatı güncel kurla TL'ye çevrilip birim fiyat yerine geçer (<see cref="Pricing.SupplierPricing"/>).
    /// </summary>
    public string? CostSupplier { get; init; }

    /// <summary>Kademe veya birim fiyat tanımlı mı? (Fiyatsız kayıt eşleşse bile satır "Yok" olur.)</summary>
    public bool HasPrice => PriceBreaks.Count > 0 || UnitPrice.HasValue;
}

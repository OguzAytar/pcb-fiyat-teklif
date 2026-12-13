using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Quotes;

/// <summary>Teklif durumu (prompt.md bölüm 11). Akış ve izinli geçişler: <see cref="QuoteWorkflow"/>.</summary>
public enum QuoteStatus
{
    Draft,
    Sent,
    Approved,
    Produced,
    Cancelled,
}

/// <summary>
/// Teklif satırı: hangi ürün, kaç adet, satır iskontosu. Fiyat burada SAKLANMAZ;
/// taslakta her seferinde hesaplanır, gönderilmiş teklifte <see cref="Quote.Snapshot"/>'tan okunur.
/// </summary>
public sealed record QuoteLine
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Ürün silinmiş olabilir; taslakta satır hata gösterir, gönderilmiş teklif snapshot'la yaşar.</summary>
    public Guid ProductId { get; init; }

    public int Quantity { get; init; } = 1;

    /// <summary>Satır iskontosu, birim KDV dahil fiyata uygulanır. Ürün ekranındaki iskontodan bağımsızdır.</summary>
    public DiscountSetting Discount { get; init; } = DiscountSetting.None;

    public string Note { get; init; } = "";

    /// <summary>
    /// "Kademeli fiyat ekle" (bölüm 15): müşteri PDF'inde ürünün altında küçük bir adet / birim fiyat tablosu çıkar.
    /// Teklif toplamını ETKİLEMEZ; toplam her zaman satırın gerçek adediyle hesaplanır.
    /// </summary>
    public bool IncludeTierTable { get; init; }

    /// <summary>
    /// Bu teklife özel onaylı alternatif parçalar: ürünün kullandığı parça kimliği → yerine kullanılacak parça kimliği
    /// (ör. stokta ESA+ yok, ESA var). Müşteri fiyatını DEĞİŞTİRMEZ; rezervasyon, malzeme ihtiyacı, satın alma ve
    /// üretimde stok düşümü bunu kullanır. Maliyet farkı yalnızca iç bilgi olarak gösterilir.
    /// </summary>
    public IReadOnlyDictionary<Guid, Guid> Substitutions { get; init; } = NoSubstitutions;

    /// <summary>Paylaşılan boş sözlük: kayıt eşitliği (record ==) onaysız satırlarda doğru çalışsın.</summary>
    public static readonly IReadOnlyDictionary<Guid, Guid> NoSubstitutions = new Dictionary<Guid, Guid>();
}

/// <summary>Adet–fiyat tablosunun müşteriye giden satırı: bir adetteki birim fiyat (KDV dahil, iskontosuz).</summary>
public sealed record TierPrice(int Quantity, decimal UnitPriceInclVat);

/// <summary>
/// Bir satırın dondurulmuş (veya canlı hesaplanmış) birim değerleri. Diğer her şey bunlardan türetilir:
/// satır toplamı, satır maliyeti, iskonto tutarı/yüzdesi ve marj. Böylece snapshot küçük ve tutarlı kalır.
/// </summary>
/// <param name="UnitCost">Toplam_maliyet (kart başına, satır adediyle hesaplanmış).</param>
/// <param name="DiscountedUnitPrice">Satır iskontosu sonrası birim fiyat, KDV dahil.</param>
public sealed record QuoteLineValues(
    string ProductName,
    int Quantity,
    decimal UnitCost,
    decimal UnitPriceExclVat,
    decimal UnitPriceInclVat,
    decimal DiscountedUnitPrice)
{
    public decimal DiscountAmount => UnitPriceInclVat - DiscountedUnitPrice;

    public decimal DiscountPercent => UnitPriceInclVat == 0 ? 0m : DiscountAmount / UnitPriceInclVat;

    /// <summary>Satır toplamı = İskontolu_birim_fiyat × Adet (KDV dahil).</summary>
    public decimal LineTotalInclVat => DiscountedUnitPrice * Quantity;

    /// <summary>Satır maliyeti = Toplam_maliyet × Adet.</summary>
    public decimal LineCost => UnitCost * Quantity;
}

/// <summary>
/// "Gönderildi"ye geçerken alınan anlık görüntü: satır değerleri ve kullanılan varsayımlar.
/// Sonraki ürün/BOM/kur/varsayım değişiklikleri bu teklifi etkilemez.
/// </summary>
/// <param name="Lines">Teklif satırlarıyla aynı sırada; anahtar satır kimliği.</param>
/// <param name="Tiers">"Kademeli fiyat ekle" işaretli satırların donmuş kademe fiyatları (anahtar satır kimliği).
/// Kademe fiyatları da dondurulur; yoksa aylar sonra basılan PDF'te üst kısım donmuş, kademe tablosu güncel olurdu.</param>
public sealed record QuoteSnapshot(
    DateTime TakenAt,
    Assumptions Assumptions,
    IReadOnlyDictionary<Guid, QuoteLineValues> Lines,
    IReadOnlyDictionary<Guid, IReadOnlyList<TierPrice>>? Tiers = null)
{
    public IReadOnlyList<TierPrice> TiersOf(Guid lineId) => Tiers?.GetValueOrDefault(lineId) ?? [];
}

/// <summary>Teklif / sepet: birden çok ürün, farklı adetler, satır ve sepet iskontosu. Değişmezdir.</summary>
public sealed record Quote
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Ör. "TKL-2026-0001" (<see cref="QuoteNumbering"/>).</summary>
    public string Number { get; init; } = "";

    public string Customer { get; init; } = "";

    public DateOnly Date { get; init; }

    public DateOnly? ValidUntil { get; init; }

    public string Note { get; init; } = "";

    public QuoteStatus Status { get; init; } = QuoteStatus.Draft;

    public IReadOnlyList<QuoteLine> Lines { get; init; } = [];

    /// <summary>
    /// Sepet geneli iskonto, ara toplam (KDV dahil) üzerine. Üçüncü mod (<c>TargetPrice</c>) burada
    /// "Hedef genel toplam" anlamındadır.
    /// </summary>
    public DiscountSetting BasketDiscount { get; init; } = DiscountSetting.None;

    /// <summary>Taslakta null. Taslaktan çıkarken (<see cref="QuoteWorkflow.Transition"/>) doldurulur.</summary>
    public QuoteSnapshot? Snapshot { get; init; }

    /// <summary>Fiyatları donmuş mu? Taslak dışındaki her durumda evet.</summary>
    public bool IsFrozen => Snapshot is not null;

    /// <summary>Teklif düzenlenebilir mi (satır, adet, iskonto, müşteri)? Yalnızca taslakta.</summary>
    public bool IsEditable => Status == QuoteStatus.Draft;

    /// <summary>
    /// Teklife özel alternatif parça onayı değiştirilebilir mi? Fiyatı etkilemediği için gönderilmiş ve onaylı
    /// tekliflerde de olur (stok eksikliği çoğu zaman onaydan sonra görülür). Üretilmiş teklifte stok düşülmüştür,
    /// iptalde anlamı yoktur.
    /// </summary>
    public bool AllowsSubstitution => Status is QuoteStatus.Draft or QuoteStatus.Sent or QuoteStatus.Approved;
}

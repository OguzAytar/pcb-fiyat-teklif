using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.Core.Pricing;

/// <summary>
/// Maliyette kullanılacak fiyatın çözümü. Parça kaydı olduğu gibi saklanır; hesaplar (BOM, teklif, malzeme ihtiyacı)
/// bu sınıfın ürettiği "etkin" kopyayı kullanır. Böylece kur değişince USD fiyatlı parçaların TL maliyeti kendiliğinden
/// güncellenir ve kayıtta bayat bir TL değeri kalmaz.
/// </summary>
public static class SupplierPricing
{
    /// <summary>
    /// <see cref="Part.CostSupplier"/> seçili ve o tedarikçinin fiyatı varsa: birim fiyat = TL karşılığı, kademeler
    /// devre dışı (kademeler ana fiyata aittir), fiyat tarihi = tedarikçi fiyatının tarihi. Aksi halde parça aynen döner.
    /// </summary>
    public static Part Effective(Part part, decimal usdTry)
    {
        if (CostPrice(part) is not { } price || price.ToTry(usdTry) is not { } tl) return part;
        return part with { UnitPrice = tl, PriceBreaks = [], PriceDate = price.Date };
    }

    /// <summary>Maliyette kullanılan tedarikçi fiyatı; seçim yoksa ya da o tedarikçinin fiyatı silinmişse null.</summary>
    public static SupplierPrice? CostPrice(Part part) =>
        string.IsNullOrWhiteSpace(part.CostSupplier) ? null : part.SupplierPrices.Find(part.CostSupplier);

    /// <summary>Seçili tedarikçi var ama fiyatı yok (silinmiş): maliyet ana fiyata düşer, kullanıcı uyarılmalı.</summary>
    public static bool IsCostSupplierMissing(Part part) =>
        !string.IsNullOrWhiteSpace(part.CostSupplier) && CostPrice(part) is null;
}

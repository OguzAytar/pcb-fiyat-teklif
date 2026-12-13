using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;

namespace FiyatHesaplama.Core.Pricing;

/// <summary>Parça fiyatı yaşı uyarıları (prompt.md bölüm 18).</summary>
public static class PriceAge
{
    /// <summary>Fiyat tarihi eşikten eski mi? Fiyatsız ya da tarihi bilinmeyen parça uyarı vermez.</summary>
    public static bool IsStale(Part part, DateOnly today, int warningDays) =>
        part.HasPrice && part.PriceDate is { } d && today.DayNumber - d.DayNumber > warningDays;

    /// <summary>Ürünün BOM'unda fiyatı eski olan farklı parçalar.</summary>
    public static IReadOnlyList<Part> StaleParts(Product product, PartCatalog catalog, DateOnly today, int warningDays) =>
        product.Bom
            .Select(l => catalog.Resolve(l).Effective)
            .OfType<Part>()
            .Where(p => IsStale(p, today, warningDays))
            .DistinctBy(p => p.Id)
            .ToList();

    /// <summary>
    /// Fiyat değiştiyse bugünün tarihi, değişmediyse eski tarih. Elle düzenleme ve içe aktarma bunu kullanır;
    /// böylece aynı fiyatla yeniden içe aktarma, fiyatı "taze" göstermez.
    /// </summary>
    public static Part Stamp(Part updated, Part? previous, DateOnly today)
    {
        // Tedarikçi fiyatları kendi tarihlerini taşır: yalnızca değişen ya da yeni girilen fiyata bugün yazılır.
        updated = updated with { SupplierPrices = updated.SupplierPrices.Stamp(previous?.SupplierPrices, today) };
        if (!updated.HasPrice) return updated with { PriceDate = null };
        var samePrice = previous is not null && previous.UnitPrice == updated.UnitPrice
                        && previous.PriceBreaks.SequenceEqual(updated.PriceBreaks);
        return updated with { PriceDate = samePrice ? previous!.PriceDate ?? today : today };
    }
}

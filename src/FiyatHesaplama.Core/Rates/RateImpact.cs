using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Core.Rates;

/// <summary>Bir ürünün kur değişikliğinden önceki ve sonraki KDV dahil birim fiyatı (bölüm 18 onay ekranı).</summary>
public sealed record RateImpactRow(string Product, decimal OldPriceInclVat, decimal NewPriceInclVat)
{
    public decimal Difference => NewPriceInclVat - OldPriceInclVat;
}

public static class RateImpact
{
    /// <summary>Hesaplanamayan (girdisi hatalı) ürünler atlanır.</summary>
    public static IReadOnlyList<RateImpactRow> Compute(
        IEnumerable<Product> products, PartCatalog catalog, Assumptions current, decimal newRate)
    {
        var updated = current with { UsdTry = newRate };
        return products
            .Select(p => (p.Name,
                Old: ProductPricingService.Price(p, catalog, current).Cost?.PriceInclVat,
                New: ProductPricingService.Price(p, catalog, updated).Cost?.PriceInclVat))
            .Where(x => x.Old.HasValue && x.New.HasValue)
            .Select(x => new RateImpactRow(x.Name, x.Old!.Value, x.New!.Value))
            .ToList();
    }
}

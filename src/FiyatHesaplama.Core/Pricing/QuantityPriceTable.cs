using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Pricing;

/// <param name="DifferenceFromOwn">Ürünün kendi adedindeki KDV dahil fiyata göre fark (−0,05 = %5 ucuz).</param>
public sealed record QuantityPriceRow(
    int Quantity, decimal UnitCost, decimal PriceExclVat, decimal PriceInclVat, decimal? DifferenceFromOwn, bool IsOwnQuantity);

/// <summary>
/// Adet–fiyat tablosu (prompt.md bölüm 15). TEMEL FİYAT DEĞİLDİR: yalnızca bilgi.
/// Her kademe, teklif satırıyla aynı yoldan (<see cref="ProductPricingService"/> + adet override) hesaplanır;
/// böylece kademeli parça fiyatları (bölüm 17) da kademe adedine göre seçilir.
/// </summary>
public static class QuantityPriceTable
{
    public static IReadOnlyList<QuantityPriceRow> Build(
        Product product, PartCatalog catalog, Assumptions assumptions, IEnumerable<int> quantities)
    {
        var own = ProductPricingService.Price(product, catalog, assumptions).Cost?.PriceInclVat;
        var rows = new List<QuantityPriceRow>();
        foreach (var quantity in quantities.Where(q => q > 0).Distinct().Order())
        {
            if (ProductPricingService.Price(product, catalog, assumptions, quantity).Cost is not { } cost) continue;
            decimal? diff = own is { } o && o != 0 ? cost.PriceInclVat / o - 1 : null;
            rows.Add(new QuantityPriceRow(quantity, cost.TotalCost, cost.PriceExclVat, cost.PriceInclVat, diff,
                quantity == product.Inputs.Quantity));
        }
        return rows;
    }
}

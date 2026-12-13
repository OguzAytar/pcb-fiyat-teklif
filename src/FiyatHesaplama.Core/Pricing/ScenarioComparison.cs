using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Pricing;

/// <summary>Bir "ne olurdu" senaryosu: ürünün marjı, USD/TRY kuru ve sipariş adedi.</summary>
public sealed record Scenario(decimal Margin, decimal UsdTry, int Quantity)
{
    /// <summary>Ürünün ve varsayımların bugünkü değerleri.</summary>
    public static Scenario Current(Product product, Assumptions assumptions) =>
        new(product.Inputs.Margin, assumptions.UsdTry, product.Inputs.Quantity);
}

/// <summary>Senaryonun sonucu (iskontosuz liste fiyatı üzerinden; senaryolar iskontodan bağımsız karşılaştırılır).</summary>
/// <param name="Error">Hesaplanamıyorsa nedeni (ör. kur ≤ 0); diğer alanlar 0'dır.</param>
public sealed record ScenarioResult(
    Scenario Scenario,
    decimal UnitCost,
    decimal PriceExclVat,
    decimal PriceInclVat,
    decimal UnitProfit,
    decimal OrderTotalInclVat,
    decimal OrderProfit,
    string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// "Senaryo karşılaştır" (prompt.md bölüm 9): iki marj/kur(/adet) senaryosunu yan yana görmek için.
/// Kaydedilmez, ürüne ya da varsayımlara dokunmaz. Hesap <see cref="ProductPricingService"/>'in kendisidir:
/// ürün girdisinde marj, varsayımlarda kur ve adet override değiştirilerek çağrılır, formül kopyalanmaz.
/// </summary>
public static class ScenarioComparison
{
    public static ScenarioResult Evaluate(Product product, PartCatalog catalog, Assumptions assumptions, Scenario scenario)
    {
        var pricing = ProductPricingService.Price(
            product with { Inputs = product.Inputs with { Margin = scenario.Margin } },
            catalog,
            assumptions with { UsdTry = scenario.UsdTry },
            scenario.Quantity,
            DiscountSetting.None);

        if (pricing.Cost is not { } c)
        {
            var reason = string.Join(" ", pricing.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message));
            return new ScenarioResult(scenario, 0, 0, 0, 0, 0, 0, reason.Length > 0 ? reason : "Hesaplanamıyor.");
        }

        var unitProfit = c.PriceExclVat - c.TotalCost;                       // kâr = satış KDV hariç − toplam maliyet
        return new ScenarioResult(scenario, c.TotalCost, c.PriceExclVat, c.PriceInclVat, unitProfit,
            c.SalesTotalInclVat, unitProfit * c.Quantity, null);
    }
}

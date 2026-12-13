using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Pricing;

/// <summary>Bir ürünün tam hesap sonucu: BOM, maliyet, iskonto ve marj.</summary>
/// <param name="Cost">Girdilerde hata (Error) varsa null.</param>
public sealed record ProductPricing(
    Product Product,
    int Quantity,
    BomResult Bom,
    IReadOnlyList<ValidationIssue> Issues,
    CostResult? Cost,
    DiscountResult? Discount,
    MarginResult? Margin)
{
    public bool HasErrors => Cost is null;

    /// <summary>İskontolu toplam = İskontolu_fiyat × Adet (bölüm 6, sipariş toplamları).</summary>
    public decimal? DiscountedTotal => Discount is null ? null : Discount.DiscountedPrice * Quantity;
}

/// <summary>
/// Ürün fiyatlamasının TEK giriş noktası: BOM eşleştirme → CostCalculator → iskonto → marj analizi.
/// Ürün ekranı, karşılaştırma tablosu ve ileride teklif satırları / adet–fiyat tablosu (bölüm 11, 15)
/// hep buradan geçer; böylece aynı adet ve aynı kademe kuralları her yerde aynı sonucu verir.
/// </summary>
public static class ProductPricingService
{
    /// <param name="quantityOverride">Ürünün kendi adedi yerine kullanılacak adet (teklif satırı, kademe tablosu).</param>
    /// <param name="discountOverride">Ürünün kendi iskontosu yerine kullanılacak iskonto (teklif satırı).</param>
    public static ProductPricing Price(
        Product product,
        PartCatalog catalog,
        Assumptions assumptions,
        int? quantityOverride = null,
        DiscountSetting? discountOverride = null,
        IReadOnlyDictionary<Guid, Guid>? quoteSubstitutions = null)
    {
        var quantity = quantityOverride ?? product.Inputs.Quantity;

        // Kademeli parça fiyatı adede bağlıdır (bölüm 17). Geçersiz adette en az 1 ile fiyatlanır;
        // adet hatası zaten aşağıda doğrulamada raporlanır.
        var bom = BomMatcher.Match(product.Bom, catalog, Math.Max(1, quantity), assumptions.VatRate, quoteSubstitutions);

        var issues = CostCalculator.Validate(product.Inputs, assumptions, quantityOverride);
        if (issues.Any(i => i.Severity == IssueSeverity.Error))
            return new ProductPricing(product, quantity, bom, issues, null, null, null);

        var cost = CostCalculator.Calculate(product.Inputs, bom.Summary.PricedTotal, assumptions, quantityOverride);

        var setting = discountOverride ?? product.Discount;
        var discount = DiscountCalculator.Calculate(cost.PriceInclVat, setting.Mode, setting.Value);
        var margin = MarginAnalysis.Analyze(cost.TotalCost, discount.DiscountedPrice, cost.Quantity, assumptions);

        return new ProductPricing(product, quantity, bom, issues, cost, discount, margin);
    }
}

using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Pricing;

public enum MarginLevel
{
    Ok,

    /// <summary>Efektif marj, minimum marj uyarı eşiğinin altında (turuncu).</summary>
    BelowMinimum,

    /// <summary>Birim kâr negatif (kırmızı "ZARAR").</summary>
    Loss,
}

/// <param name="EffectiveMargin">Efektif fiyat 0 veya maliyet 0 ise null (gösterilmez).</param>
/// <param name="MinimumMarginPriceInclVat">Satış üzerinden yöntemde minimum marj ≥ %100 ise null.</param>
public sealed record MarginResult(
    decimal EffectivePriceExclVat,
    decimal? EffectiveMargin,
    decimal UnitProfit,
    decimal OrderProfit,
    decimal BreakEvenPriceInclVat,
    decimal? MinimumMarginPriceInclVat,
    MarginLevel Level);

/// <summary>İskonto sonrası gerçek marj ve taban fiyatlar (prompt.md bölüm 16). Müşteri PDF'inde görünmez.</summary>
public static class MarginAnalysis
{
    public static MarginResult Analyze(decimal totalCost, decimal discountedPriceInclVat, int quantity, Assumptions a)
    {
        var effective = discountedPriceInclVat / (1 + a.VatRate);   // Efektif_fiyat_KDVhariç

        decimal? margin = a.MarginMethod switch
        {
            MarginMethod.OnCost when totalCost != 0 => effective / totalCost - 1,
            MarginMethod.OnPrice when effective != 0 => 1 - totalCost / effective,
            _ => null,
        };

        var unitProfit = effective - totalCost;
        var breakEven = totalCost * (1 + a.VatRate);                // Zarar etmeme fiyatı (KDV dahil)

        decimal? minPriceExclVat = a.MarginMethod switch
        {
            MarginMethod.OnCost => totalCost * (1 + a.MinimumMarginWarning),
            MarginMethod.OnPrice when a.MinimumMarginWarning < 1 => totalCost / (1 - a.MinimumMarginWarning),
            _ => null,
        };

        var level = unitProfit < 0 ? MarginLevel.Loss
            : margin < a.MinimumMarginWarning ? MarginLevel.BelowMinimum
            : MarginLevel.Ok;

        return new MarginResult(
            effective, margin, unitProfit, unitProfit * quantity, breakEven,
            minPriceExclVat * (1 + a.VatRate), level);
    }
}

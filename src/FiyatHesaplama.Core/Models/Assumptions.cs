namespace FiyatHesaplama.Core.Models;

/// <summary>Marj yöntemi (Excel: Varsayımlar!B5).</summary>
public enum MarginMethod
{
    /// <summary>"Maliyet üzerinden": Fiyat = Maliyet × (1 + Marj).</summary>
    OnCost,

    /// <summary>"Satış fiyatı üzerinden": Fiyat = Maliyet ÷ (1 − Marj).</summary>
    OnPrice,
}

/// <summary>
/// Genel varsayımlar: tüm ürünlerin ortak ayarları (prompt.md bölüm 4, Excel: Varsayımlar sayfası).
/// Oranlar kesir olarak tutulur: %20 = 0.20m.
/// </summary>
public sealed record Assumptions
{
    /// <summary>KDV oranı (Varsayımlar!B4).</summary>
    public decimal VatRate { get; init; } = 0.20m;

    /// <summary>Marj yöntemi (Varsayımlar!B5).</summary>
    public MarginMethod MarginMethod { get; init; } = MarginMethod.OnCost;

    /// <summary>Görünmeyen gider oranı, direkt maliyet üzerine (Varsayımlar!B6).</summary>
    public decimal HiddenCostRate { get; init; } = 0.25m;

    /// <summary>USD/TRY kuru (Varsayımlar!B7).</summary>
    public decimal UsdTry { get; init; } = 51.097m;

    /// <summary>Özdisan ücretsiz kargo eşiği, KDV dahil TRY (Varsayımlar!B8).</summary>
    public decimal FreeShippingThresholdInclVat { get; init; } = 1500m;

    /// <summary>Eşik altında uygulanan malzeme kargo ücreti, TRY/sipariş (Varsayımlar!B9).</summary>
    public decimal MaterialShippingFee { get; init; } = 150m;

    /// <summary>Minimum marj uyarı eşiği (prompt.md bölüm 16). Marj yöntemine göre yorumlanır.</summary>
    public decimal MinimumMarginWarning { get; init; } = 0.25m;

    public static Assumptions Default { get; } = new();
}

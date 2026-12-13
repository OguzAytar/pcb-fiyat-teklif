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

    // ---------------------------------------------------------------- kur ve fiyat yaşı (bölüm 18)

    /// <summary>Kurun geçerli olduğu tarih (TCMB bülteni ya da elle giriş günü). Bilinmiyorsa null.</summary>
    public DateOnly? UsdTryDate { get; init; }

    /// <summary>"Kuru güncelle"de TCMB'nin hangi kuru alınır.</summary>
    public ExchangeRateKind RateKind { get; init; } = ExchangeRateKind.ForexSelling;

    /// <summary>Parça fiyatı bu kadar günden eskiyse uyarı.</summary>
    public int PriceAgeWarningDays { get; init; } = 60;

    /// <summary>Kur bu kadar günden eskiyse üst çubukta uyarı.</summary>
    public int RateAgeWarningDays { get; init; } = 3;

    // ---------------------------------------------------------------- adet–fiyat tablosu (bölüm 15)

    /// <summary>Ürün ekranında adet–fiyat tablosu gösterilsin mi (varsayılan kapalı).</summary>
    public bool ShowQuantityTable { get; init; }

    public QuantityTiers QuantityTiers { get; init; } = QuantityTiers.Default;

    // ---------------------------------------------------------------- yedekleme (bölüm 20)

    /// <summary>Saklanacak otomatik yedek sayısı; eskileri silinir.</summary>
    public int BackupKeepCount { get; init; } = 30;

    // ---------------------------------------------------------------- belge (bölüm 11)

    /// <summary>Teklif PDF'indeki satıcı bilgileri.</summary>
    public CompanyProfile Company { get; init; } = CompanyProfile.Empty;

    public static Assumptions Default { get; } = new();
}

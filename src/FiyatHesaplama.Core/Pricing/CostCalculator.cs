using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Pricing;

/// <summary>
/// Kart başına maliyet, satış fiyatı ve sipariş toplamları (prompt.md bölüm 6).
/// Formüller Excel "Maliyet Hesabı" sayfasıyla birebir aynıdır. Yorumlardaki hücre adresleri
/// Kart Okuyucu sütunudur (B); diğer ürünler C/D/E sütunlarında aynı formülü kullanır.
/// Ara adımlarda yuvarlama YOKTUR.
/// </summary>
public static class CostCalculator
{
    /// <summary>
    /// Girdileri doğrular. Error içeren sonuçta <see cref="Calculate"/> çağrılamaz;
    /// Warning'ler yalnızca arayüzde kırmızı çerçeve içindir.
    /// </summary>
    /// <param name="quantityOverride">Teklif satırı / adet–fiyat tablosu için adet (bölüm 11, 15).</param>
    public static IReadOnlyList<ValidationIssue> Validate(ProductInputs p, Assumptions a, int? quantityOverride = null)
    {
        var issues = new List<ValidationIssue>();
        var qty = quantityOverride ?? p.Quantity;

        if (qty <= 0)
            issues.Add(new(nameof(ProductInputs.Quantity), "Adet 0'dan büyük olmalı.", IssueSeverity.Error));
        if (a.UsdTry <= 0)
            issues.Add(new(nameof(Assumptions.UsdTry), "USD/TRY kuru 0'dan büyük olmalı.", IssueSeverity.Error));
        if (a.MarginMethod == MarginMethod.OnPrice && p.Margin >= 1m)
            issues.Add(new(nameof(ProductInputs.Margin),
                "Satış fiyatı üzerinden marj %100 veya üstü olamaz.", IssueSeverity.Error));
        else if (p.Margin <= 0)
            issues.Add(new(nameof(ProductInputs.Margin), "Marj 0 veya negatif.", IssueSeverity.Warning));

        AddIfNegative(issues, p.PcbUnitPriceUsd, nameof(ProductInputs.PcbUnitPriceUsd), "PCB birim fiyatı");
        AddIfNegative(issues, p.PcbFixedCost, nameof(ProductInputs.PcbFixedCost), "PCB sabit gider");
        AddIfNegative(issues, p.PcbShipping, nameof(ProductInputs.PcbShipping), "PCB kargo + gümrük");
        AddIfNegative(issues, p.AssemblyPerBoard, nameof(ProductInputs.AssemblyPerBoard), "Montaj");
        AddIfNegative(issues, p.TestPerBoard, nameof(ProductInputs.TestPerBoard), "Test");
        AddIfNegative(issues, p.UnmatchedEstimatePerBoard, nameof(ProductInputs.UnmatchedEstimatePerBoard), "Eşleşmeyen tahmin");
        AddIfNegative(issues, p.PackagingPerBoard, nameof(ProductInputs.PackagingPerBoard), "Ambalaj");
        if (p.MaterialShippingManual is { } manual)
            AddIfNegative(issues, manual, nameof(ProductInputs.MaterialShippingManual), "Malzeme kargosu");
        if (a.VatRate < 0)
            issues.Add(new(nameof(Assumptions.VatRate), "KDV oranı negatif olamaz.", IssueSeverity.Error));

        return issues;
    }

    /// <param name="bomMaterialPerBoard">
    /// BOM'daki fiyatlanan satırların toplamı (Tam + Yaklaşık + Tahmini), KDV hariç, kart başına.
    /// Kademeli parça fiyatı varsa adede bağlıdır; BomMatcher ile aynı adetle hesaplanmalıdır.
    /// </param>
    /// <param name="quantityOverride">Ürünün kendi adedi yerine kullanılacak adet (teklif satırı, kademe tablosu).</param>
    /// <exception cref="PricingValidationException">Girdilerde Error seviyesinde sorun varsa.</exception>
    public static CostResult Calculate(
        ProductInputs p, decimal bomMaterialPerBoard, Assumptions a, int? quantityOverride = null)
    {
        var errors = Validate(p, a, quantityOverride).Where(i => i.Severity == IssueSeverity.Error).ToList();
        if (errors.Count > 0) throw new PricingValidationException(errors);

        decimal qty = quantityOverride ?? p.Quantity;

        // B9  = B8*Varsayımlar!$B$7                     PCB_TRY = PCB_USD × USDTRY
        var pcbTry = p.PcbUnitPriceUsd * a.UsdTry;

        // B18 = BOM sayfası "Fiyatlanan toplam"          BOM_malzeme
        // B20 = B18+B14                                  Malzeme_toplamı = BOM_malzeme + Eşleşmeyen_tahmin
        var materialTotal = bomMaterialPerBoard + p.UnmatchedEstimatePerBoard;

        // B21 = B20*B7*(1+Varsayımlar!$B$4)              Malzeme_sipariş_KDVdahil
        var materialOrderInclVat = materialTotal * qty * (1 + a.VatRate);

        // C22 = IF(C21>=Varsayımlar!$B$8,0,Varsayımlar!$B$9)   (eşik dahil: >=)
        // B22 = 150 (Kart Okuyucu: bilerek elle yazılmış) → MaterialShippingManual
        var shippingCalculated = materialOrderInclVat >= a.FreeShippingThresholdInclVat ? 0m : a.MaterialShippingFee;
        var shipping = p.MaterialShippingManual ?? shippingCalculated;

        // Kart başına maliyet, 7 kalem (satır 25–31)
        var costMaterial = materialTotal;                              // B25 = B20
        var costPcb = pcbTry;                                          // B26 = B9
        var costPcbFixedSpread = (p.PcbFixedCost + p.PcbShipping) / qty; // B27 = (B10+B11)/B7
        var costShippingSpread = shipping / qty;                       // B28 = B22/B7
        var costAssembly = p.AssemblyPerBoard;                         // B29 = B12
        var costTest = p.TestPerBoard;                                 // B30 = B13
        var costPackaging = p.PackagingPerBoard;                       // B31 = B15

        // B32 = SUM(B25:B31)                             Direkt_maliyet
        var direct = costMaterial + costPcb + costPcbFixedSpread + costShippingSpread
                     + costAssembly + costTest + costPackaging;

        // B33 = B32*Varsayımlar!$B$6                     Görünmeyen_gider
        var hidden = direct * a.HiddenCostRate;

        // B34 = B32+B33                                  Toplam_maliyet
        var total = direct + hidden;

        // B37 = IF(Varsayımlar!$B$5="Maliyet üzerinden", B34*(1+B6), B34/(1-B6))
        var priceExclVat = a.MarginMethod == MarginMethod.OnCost
            ? total * (1 + p.Margin)
            : total / (1 - p.Margin);

        // B38 = B37*Varsayımlar!$B$4                     KDV
        var vat = priceExclVat * a.VatRate;

        return new CostResult
        {
            Quantity = (int)qty,
            PcbUnitPriceTry = pcbTry,
            BomMaterial = bomMaterialPerBoard,
            MaterialTotal = materialTotal,
            MaterialOrderInclVat = materialOrderInclVat,
            MaterialShipping = shipping,
            MaterialShippingCalculated = shippingCalculated,
            MaterialShippingIsManual = p.MaterialShippingManual.HasValue,
            CostMaterial = costMaterial,
            CostPcb = costPcb,
            CostPcbFixedAndShippingSpread = costPcbFixedSpread,
            CostMaterialShippingSpread = costShippingSpread,
            CostAssembly = costAssembly,
            CostTest = costTest,
            CostPackaging = costPackaging,
            DirectCost = direct,
            HiddenCost = hidden,
            TotalCost = total,
            TotalOrderCost = total * qty,                 // B35 = B34*B7
            PriceExclVat = priceExclVat,
            Vat = vat,
            PriceInclVat = priceExclVat + vat,            // B39 = B37+B38
            PriceExclVatUsd = priceExclVat / a.UsdTry,    // B40 = B37/Varsayımlar!$B$7
            SalesTotalExclVat = priceExclVat * qty,       // B43 = B37*B7
            SalesTotalInclVat = (priceExclVat + vat) * qty, // B44 = B39*B7
        };
    }

    private static void AddIfNegative(List<ValidationIssue> issues, decimal value, string field, string label)
    {
        if (value < 0)
            issues.Add(new(field, $"{label} negatif olamaz.", IssueSeverity.Error));
    }
}

namespace FiyatHesaplama.Core.Models;

/// <summary>
/// Bir ürünün hesap adımları (prompt.md bölüm 6). Tüm değerler yuvarlanmamıştır;
/// yuvarlama yalnızca gösterimde yapılır (bkz. TrFormat).
/// </summary>
public sealed record CostResult
{
    public required int Quantity { get; init; }

    // --- Malzeme ---
    public required decimal PcbUnitPriceTry { get; init; }
    public required decimal BomMaterial { get; init; }
    public required decimal MaterialTotal { get; init; }
    public required decimal MaterialOrderInclVat { get; init; }
    public required decimal MaterialShipping { get; init; }

    /// <summary>Eşik kuralıyla hesaplanacak kargo; elle değer bundan farklıysa arayüzde "elle" etiketi gösterilir.</summary>
    public required decimal MaterialShippingCalculated { get; init; }
    public required bool MaterialShippingIsManual { get; init; }

    // --- Kart başına maliyet (7 kalem) ---
    public required decimal CostMaterial { get; init; }
    public required decimal CostPcb { get; init; }
    public required decimal CostPcbFixedAndShippingSpread { get; init; }
    public required decimal CostMaterialShippingSpread { get; init; }
    public required decimal CostAssembly { get; init; }
    public required decimal CostTest { get; init; }
    public required decimal CostPackaging { get; init; }

    public required decimal DirectCost { get; init; }
    public required decimal HiddenCost { get; init; }
    public required decimal TotalCost { get; init; }
    public required decimal TotalOrderCost { get; init; }

    // --- Satış fiyatı ---
    public required decimal PriceExclVat { get; init; }
    public required decimal Vat { get; init; }
    public required decimal PriceInclVat { get; init; }
    public required decimal PriceExclVatUsd { get; init; }

    // --- Sipariş toplamları ---
    public required decimal SalesTotalExclVat { get; init; }
    public required decimal SalesTotalInclVat { get; init; }
}

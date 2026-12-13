namespace FiyatHesaplama.Core.Models;

/// <summary>
/// Bir ürünün (PCB kartı) hesap girdileri (prompt.md bölüm 5, Excel: Maliyet Hesabı satır 6–15).
/// BOM malzeme tutarı buraya girilmez; BomMatcher tarafından adede göre hesaplanıp ayrıca verilir.
/// </summary>
public sealed record ProductInputs
{
    public string Name { get; init; } = "";

    /// <summary>Kâr marjı, kesir (0.80 = %80). Satır 6.</summary>
    public decimal Margin { get; init; }

    /// <summary>Sipariş adedi, kart. Satır 7.</summary>
    public int Quantity { get; init; }

    /// <summary>PCB birim fiyatı, USD/kart, KDV hariç. Satır 8.</summary>
    public decimal PcbUnitPriceUsd { get; init; }

    /// <summary>PCB sabit gider (stencil, kurulum), TRY/sipariş. Satır 10.</summary>
    public decimal PcbFixedCost { get; init; }

    /// <summary>PCB kargo + gümrük, TRY/sipariş. Satır 11.</summary>
    public decimal PcbShipping { get; init; }

    /// <summary>Montaj / işçilik, TRY/kart. Satır 12.</summary>
    public decimal AssemblyPerBoard { get; init; }

    /// <summary>Test / programlama, TRY/kart. Satır 13.</summary>
    public decimal TestPerBoard { get; init; }

    /// <summary>Eşleşmeyen malzemeler tahmini, TRY/kart, KDV hariç. Satır 14.</summary>
    public decimal UnmatchedEstimatePerBoard { get; init; }

    /// <summary>Ambalaj + müşteriye kargo, TRY/kart. Satır 15.</summary>
    public decimal PackagingPerBoard { get; init; }

    /// <summary>
    /// Malzeme kargosu (elle), TRY/sipariş. Doluysa (0 dahil) eşik kontrolü atlanır.
    /// Excel'de Kart Okuyucu sütununda bilerek 150 yazılmıştır (Maliyet Hesabı!B22).
    /// </summary>
    public decimal? MaterialShippingManual { get; init; }
}

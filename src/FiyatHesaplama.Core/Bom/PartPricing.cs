namespace FiyatHesaplama.Core.Bom;

/// <param name="UnitPrice">Seçilen birim fiyat; parça fiyatsızsa null.</param>
/// <param name="Tier">Kademe kullanıldıysa seçilen kademe.</param>
/// <param name="TierQuantity">Kademe seçiminde esas alınan miktar.</param>
/// <param name="BelowSmallestTier">Hiçbir kademe uymadı, en küçük kademe kullanıldı (uyarı).</param>
public sealed record PriceSelection(decimal? UnitPrice, PriceBreak? Tier, int TierQuantity, bool BelowSmallestTier);

/// <summary>Kademeli parça fiyatı seçimi (prompt.md bölüm 17).</summary>
public static class PartPricing
{
    /// <summary>
    /// Bir ürün için parça fiyatı. Kademe_miktarı = Tavan(Maks(Kartta_adet × Adet, MOQ) / Kat) × Kat.
    /// Stok dikkate alınmaz (stok maliyeti etkilemez, bölüm 12). Ürünler bağımsızdır (bölüm 11).
    /// </summary>
    public static PriceSelection ForProduct(Part part, int quantityPerBoard, int boardQuantity) =>
        ForPurchase(part, OrderQuantity.RoundUp(quantityPerBoard * boardQuantity,
            part.MinimumOrderQuantity, part.OrderMultiple));

    /// <summary>
    /// Verilen miktar için fiyat: Min. adet ≤ miktar olan en büyük kademe.
    /// Hiçbiri uymuyorsa en küçük kademe + uyarı. Kademe yoksa UnitPrice (eski davranış).
    /// Malzeme ihtiyacı ekranında (bölüm 14) "Alınacak" adetle doğrudan çağrılır.
    /// </summary>
    public static PriceSelection ForPurchase(Part part, int purchaseQuantity)
    {
        if (part.PriceBreaks.Count == 0)
            return new PriceSelection(part.UnitPrice, null, purchaseQuantity, false);

        var ordered = part.PriceBreaks.OrderBy(b => b.MinQuantity).ToList();
        var tier = ordered.LastOrDefault(b => b.MinQuantity <= purchaseQuantity);
        return tier is null
            ? new PriceSelection(ordered[0].UnitPrice, ordered[0], purchaseQuantity, true)
            : new PriceSelection(tier.UnitPrice, tier, purchaseQuantity, false);
    }
}

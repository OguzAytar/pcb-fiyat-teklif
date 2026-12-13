namespace FiyatHesaplama.Core.Inventory;

/// <summary>Stok hareketi türü (prompt.md bölüm 12).</summary>
public enum StockMovementKind
{
    /// <summary>"Giriş" (satın alma). Miktar pozitif.</summary>
    Receipt,

    /// <summary>"Çıkış" (elle). Miktar negatif.</summary>
    Issue,

    /// <summary>"Sayım düzeltmesi". Miktar işaretli (sayılan − stok).</summary>
    CountAdjustment,

    /// <summary>"Üretim tüketimi": teklif "Üretildi" olunca. Miktar negatif.</summary>
    ProductionConsumption,

    /// <summary>"Ters kayıt": üretilmiş teklif iptal edilince tüketimi geri alır. Hareketler silinmez.</summary>
    Reversal,
}

/// <summary>
/// Bir stok hareketi. Stok elle yazılan bir alan değildir: Stok = Σ hareket miktarı.
/// Hareketler değişmez ve silinmez; düzeltme yeni bir hareketle yapılır.
/// </summary>
/// <param name="Quantity">İşaretli adet (giriş +, çıkış/tüketim −).</param>
/// <param name="UnitPrice">Birim alış fiyatı (yalnızca girişte, bilgi amaçlı; TRY, KDV hariç).</param>
/// <param name="Source">Teklif no, Özdisan sipariş no veya serbest metin.</param>
/// <param name="QuoteId">Üretim tüketimi ve ters kaydında ilgili teklif.</param>
/// <param name="ReversalOf">Ters kayıtta, geri alınan hareketin kimliği.</param>
public sealed record StockMovement(
    Guid Id,
    DateTime Date,
    Guid PartId,
    StockMovementKind Kind,
    int Quantity,
    decimal? UnitPrice = null,
    string Source = "",
    string Note = "",
    Guid? QuoteId = null,
    Guid? ReversalOf = null)
{
    public static string DisplayName(StockMovementKind kind) => kind switch
    {
        StockMovementKind.Receipt => "Giriş",
        StockMovementKind.Issue => "Çıkış",
        StockMovementKind.CountAdjustment => "Sayım düzeltmesi",
        StockMovementKind.ProductionConsumption => "Üretim tüketimi",
        StockMovementKind.Reversal => "Ters kayıt",
        _ => kind.ToString(),
    };

    /// <summary>
    /// Elle hareket girişi: kullanıcı giriş/çıkışta pozitif adet yazar, işaret türden gelir.
    /// Sayım düzeltmesinde adet olduğu gibi (işaretli) alınır.
    /// </summary>
    /// <exception cref="ArgumentException">Adet geçersizse (mesaj kullanıcıya gösterilebilir).</exception>
    public static StockMovement Manual(DateTime date, Guid partId, StockMovementKind kind, int enteredQuantity,
        decimal? unitPrice, string source, string note)
    {
        var quantity = kind switch
        {
            StockMovementKind.Receipt when enteredQuantity > 0 => enteredQuantity,
            StockMovementKind.Issue when enteredQuantity > 0 => -enteredQuantity,
            StockMovementKind.CountAdjustment when enteredQuantity != 0 => enteredQuantity,
            StockMovementKind.Receipt or StockMovementKind.Issue => throw new ArgumentException("Adet 0'dan büyük olmalı."),
            StockMovementKind.CountAdjustment => throw new ArgumentException("Düzeltme adedi 0 olamaz."),
            _ => throw new ArgumentException($"'{DisplayName(kind)}' hareketi elle girilemez."),
        };
        return new StockMovement(Guid.NewGuid(), date, partId, kind, quantity,
            kind == StockMovementKind.Receipt ? unitPrice : null, source.Trim(), note.Trim());
    }
}

/// <summary>Hareketlerden stok seviyeleri.</summary>
public static class StockLedger
{
    /// <summary>Parça kimliği → Stok (Σ hareket miktarı).</summary>
    public static IReadOnlyDictionary<Guid, int> OnHand(IEnumerable<StockMovement> movements) =>
        movements.GroupBy(m => m.PartId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));

    /// <summary>
    /// Üretilmiş bir teklifin henüz geri alınmamış tüketim hareketleri için ters kayıtlar (iptal edilince).
    /// </summary>
    public static IReadOnlyList<StockMovement> ReverseProduction(IReadOnlyList<StockMovement> movements, Guid quoteId,
        string source, DateTime date)
    {
        var reversed = movements.Where(m => m.ReversalOf is not null).Select(m => m.ReversalOf!.Value).ToHashSet();
        return movements
            .Where(m => m.QuoteId == quoteId && m.Kind == StockMovementKind.ProductionConsumption && !reversed.Contains(m.Id))
            .Select(m => new StockMovement(Guid.NewGuid(), date, m.PartId, StockMovementKind.Reversal, -m.Quantity,
                Source: source, Note: "Üretim iptali", QuoteId: quoteId, ReversalOf: m.Id))
            .ToList();
    }
}

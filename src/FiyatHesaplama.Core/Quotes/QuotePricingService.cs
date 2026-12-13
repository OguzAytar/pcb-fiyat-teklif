using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Core.Quotes;

/// <summary>Bir teklif satırının hesap sonucu.</summary>
/// <param name="Values">Hesaplanamıyorsa (ürün yok, girdi hatası) null; <paramref name="Error"/> doludur.</param>
/// <param name="Margin">İskonto sonrası gerçek marj (bölüm 16). Values null ise null.</param>
/// <param name="UnpricedBomLines">Ürün BOM'undaki fiyatsız satır sayısı (yalnızca canlı hesapta; snapshot'ta 0).</param>
/// <param name="ProductQuantity">Ürünün kendi "Sipariş adedi". Satır adedinden farklıysa bilgi etiketi gösterilir.</param>
/// <param name="ProductUnitPriceInclVat">Ürünün kendi adediyle birim fiyatı (KDV dahil, iskontosuz).</param>
public sealed record QuoteLinePricing(
    QuoteLine Line,
    QuoteLineValues? Values,
    MarginResult? Margin,
    string? Error,
    int UnpricedBomLines = 0,
    int? ProductQuantity = null,
    decimal? ProductUnitPriceInclVat = null)
{
    public bool IsPriced => Values is not null;

    /// <summary>"Kademeli fiyat ekle" işaretliyse adet–fiyat tablosu (bölüm 15); değilse boş. Toplamlara girmez.</summary>
    public IReadOnlyList<TierPrice> Tiers { get; init; } = [];

    /// <summary>
    /// Üründe malzeme kargosu elle girilmiş ve satır adedi ürünün adedinden farklı: elle tutar ürünün adedi düşünülerek
    /// girilmiş olabilir, ama satır adedine bölünür ve ücretsiz kargo eşiği uygulanmaz. Arayüz uyarı gösterir.
    /// </summary>
    public bool ManualShippingAtOtherQuantity { get; init; }

    /// <summary>
    /// Satır adedi ürünün kendi adedinden farklı mı? Farklıysa birim fiyat değişmiştir
    /// (PCB sabit gideri ve kargolar satır adedine bölünür), arayüz bunu bilgi olarak gösterir.
    /// </summary>
    public bool QuantityDiffersFromProduct =>
        ProductQuantity is { } q && Values is { } v && q != v.Quantity && ProductUnitPriceInclVat is not null;
}

/// <summary>Sepet toplamları (prompt.md bölüm 11).</summary>
/// <param name="IsComplete">Hesaplanamayan satır varsa false: toplamlar eksiktir ve arayüzde öyle işaretlenir.</param>
/// <param name="ProfitRate">Kâr_oranı (maliyet üzerinden). Toplam maliyet 0 ise null.</param>
/// <param name="EffectiveMargin">Marj yöntemine göre sepet marjı (minimum marj uyarısı için). Hesaplanamıyorsa null.</param>
/// <param name="BelowLowestLineMargin">Sepet iskontosu, kâr oranını en düşük satırın kâr oranının altına indirdi.</param>
public sealed record QuoteTotals(
    decimal SubtotalInclVat,
    DiscountResult BasketDiscount,
    decimal GrandTotalInclVat,
    decimal GrandTotalExclVat,
    decimal Vat,
    decimal TotalCost,
    decimal Profit,
    decimal? ProfitRate,
    decimal? EffectiveMargin,
    MarginLevel Level,
    bool BelowLowestLineMargin,
    bool IsComplete)
{
    /// <summary>Genel toplam kırmızı uyarıyla gösterilmeli mi (kâr negatif veya en düşük satır marjının altında)?</summary>
    public bool IsCritical => Level == MarginLevel.Loss || BelowLowestLineMargin;
}

/// <summary>Teklifin tam hesap sonucu.</summary>
/// <param name="Assumptions">Hesapta kullanılan varsayımlar: taslakta güncel olanlar, gönderilmişte snapshot'takiler.</param>
public sealed record QuotePricing(
    Quote Quote,
    Assumptions Assumptions,
    IReadOnlyList<QuoteLinePricing> Lines,
    QuoteTotals Totals)
{
    public bool IsFrozen => Quote.IsFrozen;
}

/// <summary>
/// Teklif hesabının TEK giriş noktası.
/// <list type="bullet">
/// <item>Taslak: her satır, ürünün tüm girdileriyle ama Adet = satır adedi olacak şekilde
/// <see cref="ProductPricingService"/> üzerinden BAŞTAN hesaplanır (formül kopyalanmaz, adet override kullanılır).
/// Ürünler bağımsızdır: ortak malzeme siparişi, ortak kargo ya da ortak PCB gideri yoktur.</item>
/// <item>Gönderilmiş ve sonrası: satır değerleri ve varsayımlar snapshot'tan okunur.</item>
/// <item>Sepet toplamları her iki durumda da aynı <see cref="CalculateTotals"/> ile hesaplanır.</item>
/// </list>
/// </summary>
public static class QuotePricingService
{
    public static QuotePricing Price(Quote quote, Func<Guid, Product?> findProduct, PartCatalog catalog, Assumptions assumptions)
    {
        if (quote.Snapshot is { } snapshot)
        {
            var frozen = quote.Lines.Select(l => PriceFrozen(l, snapshot)).ToList();
            return new QuotePricing(quote, snapshot.Assumptions, frozen,
                CalculateTotals(frozen, quote.BasketDiscount, snapshot.Assumptions));
        }

        var lines = quote.Lines.Select(l => PriceLive(l, findProduct(l.ProductId), catalog, assumptions)).ToList();
        return new QuotePricing(quote, assumptions, lines, CalculateTotals(lines, quote.BasketDiscount, assumptions));
    }

    /// <summary>Tek bir satırı güncel verilerle hesaplar.</summary>
    public static QuoteLinePricing PriceLive(QuoteLine line, Product? product, PartCatalog catalog, Assumptions assumptions)
    {
        if (product is null)
            return new QuoteLinePricing(line, null, null, "Ürün bulunamadı (silinmiş olabilir).");
        if (line.Quantity <= 0)
            return new QuoteLinePricing(line, null, null, "Adet 0'dan büyük olmalı.");

        var pricing = ProductPricingService.Price(product, catalog, assumptions, line.Quantity, line.Discount);
        if (pricing.Cost is not { } cost || pricing.Discount is not { } discount)
        {
            var reason = string.Join(" ", pricing.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message));
            return new QuoteLinePricing(line, null, null, $"Ürün hesaplanamıyor: {reason}");
        }

        var values = new QuoteLineValues(
            product.Name, line.Quantity, cost.TotalCost, cost.PriceExclVat, cost.PriceInclVat, discount.DiscountedPrice);

        // Bilgi etiketi için ürünün kendi adediyle fiyatı (yalnızca adet farklıysa gerekir).
        decimal? ownPrice = null;
        if (product.Inputs.Quantity != line.Quantity)
            ownPrice = ProductPricingService.Price(product, catalog, assumptions).Cost?.PriceInclVat;

        return new QuoteLinePricing(
            line, values, pricing.Margin, null, pricing.Bom.Summary.UnpricedCount,
            product.Inputs.Quantity, ownPrice)
        {
            Tiers = line.IncludeTierTable ? TierPrices(product, catalog, assumptions, line.Quantity) : [],
            ManualShippingAtOtherQuantity = product.Inputs.MaterialShippingManual is not null && product.Inputs.Quantity != line.Quantity,
        };
    }

    /// <summary>
    /// Kademe fiyatları: ayarlardaki kademeler + satırın kendi adedi. Ürün tablosuyla aynı yol
    /// (<see cref="QuantityPriceTable"/>, adet override), formül kopyalanmaz.
    /// </summary>
    public static IReadOnlyList<TierPrice> TierPrices(Product product, PartCatalog catalog, Assumptions assumptions, int lineQuantity) =>
        QuantityPriceTable.Build(product, catalog, assumptions, [.. assumptions.QuantityTiers.Values, lineQuantity])
            .Select(r => new TierPrice(r.Quantity, r.PriceInclVat)).ToList();

    private static QuoteLinePricing PriceFrozen(QuoteLine line, QuoteSnapshot snapshot)
    {
        if (!snapshot.Lines.TryGetValue(line.Id, out var values))
            return new QuoteLinePricing(line, null, null, "Bu satırın dondurulmuş fiyatı yok.");

        var margin = MarginAnalysis.Analyze(values.UnitCost, values.DiscountedUnitPrice, values.Quantity, snapshot.Assumptions);
        return new QuoteLinePricing(line, values, margin, null)
        {
            Tiers = line.IncludeTierTable ? snapshot.TiersOf(line.Id) : [],
        };
    }

    /// <summary>
    /// Sepet toplamları. Hesaplanamayan satırlar toplama girmez ve <see cref="QuoteTotals.IsComplete"/> false olur.
    /// </summary>
    public static QuoteTotals CalculateTotals(IReadOnlyList<QuoteLinePricing> lines, DiscountSetting basketDiscount, Assumptions a)
    {
        var priced = lines.Where(l => l.Values is not null).Select(l => l.Values!).ToList();

        var subtotal = priced.Sum(v => v.LineTotalInclVat);                        // Ara_toplam_KDVdahil = Σ İskontolu_birim × Adet
        var discount = DiscountCalculator.Calculate(subtotal, basketDiscount.Mode, basketDiscount.Value);
        var grandInclVat = discount.DiscountedPrice;                                // Genel_toplam_KDVdahil = Ara_toplam − Sepet_indirim
        var grandExclVat = grandInclVat / (1 + a.VatRate);                          // Genel_toplam_KDVhariç = Genel / (1 + KDV)
        var vat = grandInclVat - grandExclVat;                                      // KDV_tutarı = fark
        var totalCost = priced.Sum(v => v.LineCost);                                // Toplam_maliyet = Σ birim maliyet × Adet
        var profit = grandExclVat - totalCost;                                      // Sepet_kârı
        decimal? profitRate = totalCost == 0 ? null : profit / totalCost;           // Kâr_oranı (maliyet üzerinden)

        // Minimum marj uyarısı, marj yöntemiyle aynı tanımla karşılaştırılır (bölüm 16).
        decimal? effectiveMargin = a.MarginMethod switch
        {
            MarginMethod.OnCost => profitRate,
            MarginMethod.OnPrice when grandExclVat != 0 => profit / grandExclVat,
            _ => null,
        };

        var level = profit < 0 ? MarginLevel.Loss
            : effectiveMargin < a.MinimumMarginWarning ? MarginLevel.BelowMinimum
            : MarginLevel.Ok;

        // En düşük satır kâr oranı (maliyet üzerinden, satır iskontosu sonrası). Sepet iskontosu yoksa
        // sepet oranı satırların ağırlıklı ortalamasıdır ve bu sınırın altına inemez.
        var lowestLineRate = priced
            .Where(v => v.UnitCost != 0)
            .Select(v => (decimal?)(v.DiscountedUnitPrice / (1 + a.VatRate) / v.UnitCost - 1))
            .Min();
        var belowLines = profitRate is { } rate && lowestLineRate is { } lowest && rate < lowest && discount.Amount > 0;

        return new QuoteTotals(subtotal, discount, grandInclVat, grandExclVat, vat, totalCost, profit,
            profitRate, effectiveMargin, level, belowLines, priced.Count == lines.Count);
    }

    /// <summary>
    /// Teklifin anlık görüntüsünü alır (taslaktan çıkarken). Tüm satırlar hesaplanabilir olmalıdır.
    /// </summary>
    /// <exception cref="InvalidOperationException">Hesaplanamayan satır varsa (mesaj kullanıcıya gösterilebilir).</exception>
    public static QuoteSnapshot TakeSnapshot(Quote quote, Func<Guid, Product?> findProduct, PartCatalog catalog,
        Assumptions assumptions, DateTime now)
    {
        var lines = quote.Lines.Select(l => PriceLive(l, findProduct(l.ProductId), catalog, assumptions)).ToList();
        var failed = lines.Where(l => l.Values is null).ToList();
        if (failed.Count > 0)
            throw new InvalidOperationException(
                "Hesaplanamayan satırlar var, fiyatlar dondurulamaz: " + string.Join(" ", failed.Select(f => f.Error)));

        return new QuoteSnapshot(now, assumptions,
            lines.ToDictionary(l => l.Line.Id, l => l.Values!),
            lines.Where(l => l.Tiers.Count > 0).ToDictionary(l => l.Line.Id, l => l.Tiers));
    }
}

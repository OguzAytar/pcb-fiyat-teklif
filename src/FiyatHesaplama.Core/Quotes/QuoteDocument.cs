using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Core.Quotes;

/// <summary>Müşteri belgesinin bir satırı. Bilerek maliyet, kâr ve marj alanı YOKTUR (bölüm 11).</summary>
/// <param name="DiscountPercent">Satır iskontosu oranı (0 = iskonto yok).</param>
/// <param name="Tiers">"Kademeli fiyat ekle" işaretliyse adet / birim fiyat tablosu; değilse boş.</param>
public sealed record QuoteDocumentLine(
    int No,
    string ProductName,
    int Quantity,
    decimal UnitPriceInclVat,
    decimal DiscountPercent,
    decimal DiscountedUnitPrice,
    decimal LineTotalInclVat,
    string Note,
    IReadOnlyList<TierPrice> Tiers)
{
    public bool HasDiscount => DiscountedUnitPrice != UnitPriceInclVat;
}

/// <summary>
/// Müşteriye giden belgenin (teklif PDF'i, fiyat özeti) içeriği: biçimden bağımsız, yalnızca müşterinin
/// görebileceği değerler. Maliyet ve kâr bu modelde hiç bulunmadığından hiçbir yazıcı onları basamaz.
/// </summary>
/// <param name="Title">Ör. "TEKLİF" ya da "FİYAT ÖZETİ".</param>
/// <param name="Number">Teklif numarası; fiyat özetinde boş.</param>
public sealed record QuoteDocument(
    string Title,
    string Number,
    string Customer,
    DateOnly Date,
    DateOnly? ValidUntil,
    string Note,
    IReadOnlyList<QuoteDocumentLine> Lines,
    decimal SubtotalInclVat,
    decimal BasketDiscountAmount,
    decimal BasketDiscountPercent,
    decimal GrandTotalExclVat,
    decimal VatRate,
    decimal Vat,
    decimal GrandTotalInclVat)
{
    public bool HasBasketDiscount => BasketDiscountAmount != 0;

    public bool HasLineDiscount => Lines.Any(l => l.HasDiscount);

    /// <summary>
    /// Tekliften belge. Taslakta güncel, gönderilmişte donmuş değerler kullanılır (<see cref="QuotePricing"/> zaten öyledir).
    /// </summary>
    /// <exception cref="InvalidOperationException">Hesaplanamayan satır varsa: eksik toplamlı teklif müşteriye gitmemeli.</exception>
    public static QuoteDocument FromQuote(QuotePricing pricing)
    {
        if (!pricing.Totals.IsComplete)
            throw new InvalidOperationException(
                "Teklifte hesaplanamayan satırlar var; toplamlar eksik olacağı için belge oluşturulmadı. " +
                string.Join(" ", pricing.Lines.Where(l => !l.IsPriced).Select(l => l.Error)));

        var q = pricing.Quote;
        var lines = pricing.Lines.Select((l, i) => new QuoteDocumentLine(
            i + 1, l.Values!.ProductName, l.Values.Quantity, l.Values.UnitPriceInclVat, l.Values.DiscountPercent,
            l.Values.DiscountedUnitPrice, l.Values.LineTotalInclVat, l.Line.Note, l.Tiers)).ToList();

        var t = pricing.Totals;
        return new QuoteDocument("TEKLİF", q.Number, q.Customer, q.Date, q.ValidUntil, q.Note, lines,
            t.SubtotalInclVat, t.BasketDiscount.Amount, t.BasketDiscount.Percent,
            t.GrandTotalExclVat, pricing.Assumptions.VatRate, t.Vat, t.GrandTotalInclVat);
    }

    /// <summary>
    /// Ürün ekranından "fiyat özeti" (bölüm 9): her ürün kendi adediyle ve ürün ekranındaki iskontosuyla bir satır.
    /// Hesaplanamayan ürünler belgeye girmez.
    /// </summary>
    public static QuoteDocument FromProducts(IEnumerable<ProductPricing> products, Assumptions assumptions, DateOnly date)
    {
        var lines = products
            .Where(p => p.Cost is not null && p.Discount is not null)
            .Select((p, i) => new QuoteDocumentLine(
                i + 1, p.Product.Name, p.Quantity, p.Cost!.PriceInclVat, p.Discount!.Percent,
                p.Discount.DiscountedPrice, p.Discount.DiscountedPrice * p.Quantity, "", []))
            .ToList();

        var total = lines.Sum(l => l.LineTotalInclVat);
        var exclVat = total / (1 + assumptions.VatRate);
        return new QuoteDocument("FİYAT ÖZETİ", "", "", date, null, "", lines,
            total, 0m, 0m, exclVat, assumptions.VatRate, total - exclVat, total);
    }
}

using System.Globalization;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Quotes;

/// <summary>
/// Teklif durum akışı (prompt.md bölüm 11): Taslak → Gönderildi → Onaylandı → Üretildi;
/// her aşamadan İptal'e geçilebilir. Geri dönüş yoktur; gönderilmiş teklif "Kopyala → yeni taslak" ile yeniden açılır.
/// Stok etkileri (Onaylandı = rezervasyon, Üretildi = tüketim) bölüm 12'dedir ve stok servisinde uygulanır.
/// </summary>
public static class QuoteWorkflow
{
    public static string DisplayName(QuoteStatus status) => status switch
    {
        QuoteStatus.Draft => "Taslak",
        QuoteStatus.Sent => "Gönderildi",
        QuoteStatus.Approved => "Onaylandı",
        QuoteStatus.Produced => "Üretildi",
        QuoteStatus.Cancelled => "İptal",
        _ => status.ToString(),
    };

    /// <summary>Bir sonraki ileri adım (İptal hariç). Son aşamada veya iptalde null.</summary>
    public static QuoteStatus? NextStep(QuoteStatus status) => status switch
    {
        QuoteStatus.Draft => QuoteStatus.Sent,
        QuoteStatus.Sent => QuoteStatus.Approved,
        QuoteStatus.Approved => QuoteStatus.Produced,
        _ => null,
    };

    public static bool CanTransition(QuoteStatus from, QuoteStatus to) =>
        to == QuoteStatus.Cancelled ? from != QuoteStatus.Cancelled : NextStep(from) == to;

    /// <summary>
    /// Durumu değiştirir. Taslaktan çıkarken (Gönderildi ya da İptal) fiyatlar dondurulur.
    /// </summary>
    /// <exception cref="InvalidOperationException">Geçiş izinli değilse veya satırlar hesaplanamıyorsa.</exception>
    public static Quote Transition(Quote quote, QuoteStatus to, Func<Guid, Product?> findProduct,
        PartCatalog catalog, Assumptions assumptions, DateTime now)
    {
        if (!CanTransition(quote.Status, to))
            throw new InvalidOperationException(
                $"{DisplayName(quote.Status)} durumundaki teklif {DisplayName(to)} durumuna geçemez.");

        if (quote.Snapshot is not null) return quote with { Status = to };

        if (to != QuoteStatus.Cancelled && quote.Lines.Count == 0)
            throw new InvalidOperationException("Teklifte en az bir satır olmalı.");

        // İptal edilen taslağın hesaplanamayan satırı olabilir; o durumda dondurmadan iptal edilir.
        var canFreeze = to != QuoteStatus.Cancelled
            || quote.Lines.All(l => QuotePricingService.PriceLive(l, findProduct(l.ProductId), catalog, assumptions).IsPriced);

        return quote with
        {
            Status = to,
            Snapshot = canFreeze ? QuotePricingService.TakeSnapshot(quote, findProduct, catalog, assumptions, now) : null,
        };
    }

    /// <summary>
    /// "Kopyala → yeni taslak": satırlar, iskontolar, müşteri ve not kopyalanır; fiyatlar güncel verilerle yeniden hesaplanır.
    /// Geçerlilik süresi (gün olarak) korunur.
    /// </summary>
    public static Quote CopyAsDraft(Quote source, string newNumber, DateOnly today) => source with
    {
        Id = Guid.NewGuid(),
        Number = newNumber,
        Date = today,
        ValidUntil = source.ValidUntil is { } until ? today.AddDays(until.DayNumber - source.Date.DayNumber) : null,
        Status = QuoteStatus.Draft,
        Snapshot = null,
        Lines = source.Lines.Select(l => l with { Id = Guid.NewGuid() }).ToList(),
    };
}

/// <summary>Teklif numarası: "TKL-{yıl}-{sıra:0000}", sıra her yıl 1'den başlar.</summary>
public static class QuoteNumbering
{
    public const string Prefix = "TKL";

    /// <summary>Varsayılan geçerlilik süresi.</summary>
    public const int DefaultValidityDays = 30;

    public static string Next(IEnumerable<string> existingNumbers, int year)
    {
        var yearPrefix = $"{Prefix}-{year}-";
        var max = existingNumbers
            .Where(n => n.StartsWith(yearPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(n => int.TryParse(n[yearPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : 0)
            .DefaultIfEmpty(0)
            .Max();
        return $"{yearPrefix}{max + 1:0000}";
    }

    /// <summary>Yeni boş taslak teklif.</summary>
    public static Quote NewDraft(IEnumerable<string> existingNumbers, DateOnly today) => new()
    {
        Number = Next(existingNumbers, today.Year),
        Date = today,
        ValidUntil = today.AddDays(DefaultValidityDays),
    };
}

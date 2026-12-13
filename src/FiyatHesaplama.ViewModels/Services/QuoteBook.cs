using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Quotes;

namespace FiyatHesaplama.ViewModels.Services;

public enum QuoteChangeKind
{
    /// <summary>Tek bir teklifin içeriği veya durumu değişti (QuoteId dolu).</summary>
    Quote,

    /// <summary>Teklif eklendi, silindi ya da tüm liste yeniden yüklendi.</summary>
    List,

    /// <summary>Ürün, BOM, parça veya varsayımlar değişti: taslakların fiyatı değişmiş olabilir.</summary>
    Prices,
}

public sealed record QuoteChangedEventArgs(QuoteChangeKind Kind, Guid? QuoteId = null, object? Source = null);

/// <summary>
/// Tekliflerin bellekteki tek doğruluk kaynağı (Workspace'in teklif karşılığı).
/// <list type="bullet">
/// <item>Fiyatlar burada saklanmaz: <see cref="Price"/> taslağı güncel Workspace verisiyle, gönderilmişi snapshot'la hesaplar.</item>
/// <item>Durum geçişleri ve dondurma kuralları Core'daki <see cref="QuoteWorkflow"/>'dadır; burası yalnızca uygular ve kaydeder.</item>
/// <item>Ürün, BOM, parça veya varsayım değişince taslaklar canlı olduğu için <see cref="Changed"/> yeniden tetiklenir.</item>
/// </list>
/// </summary>
public sealed class QuoteBook
{
    private readonly IQuoteStore _store;
    private readonly IPersistenceScheduler _persistence;
    private readonly Workspace _workspace;
    private readonly TimeProvider _clock;
    private readonly List<Quote> _quotes = [];

    public QuoteBook(IQuoteStore store, IPersistenceScheduler persistence, Workspace workspace, TimeProvider clock)
    {
        _store = store;
        _persistence = persistence;
        _workspace = workspace;
        _clock = clock;

        // Taslaklar canlıdır: ürün verisi değişince fiyatları da değişir.
        _workspace.Changed += (_, _) => Raise(QuoteChangeKind.Prices);
    }

    /// <summary>Tarihe göre yeniden eskiye.</summary>
    public IReadOnlyList<Quote> Quotes => _quotes;

    public event EventHandler<QuoteChangedEventArgs>? Changed;

    private DateTime Now => _clock.GetLocalNow().DateTime;

    private DateOnly Today => DateOnly.FromDateTime(Now);

    public void Load()
    {
        _quotes.Clear();
        _quotes.AddRange(_store.LoadQuotes());
        Raise(QuoteChangeKind.List);
    }

    public Quote? Find(Guid id) => _quotes.FirstOrDefault(q => q.Id == id);

    /// <summary>Teklifi hesaplar (taslak: güncel veriler; gönderilmiş: snapshot).</summary>
    public QuotePricing Price(Quote quote) =>
        QuotePricingService.Price(quote, _workspace.FindProduct, _workspace.Catalog, _workspace.Assumptions);

    public Quote Create()
    {
        var quote = QuoteNumbering.NewDraft(_quotes.Select(q => q.Number), Today);
        Insert(quote);
        return quote;
    }

    /// <summary>"Kopyala → yeni taslak": güncel fiyatlarla yeni numaralı taslak.</summary>
    public Quote? CopyAsDraft(Guid id)
    {
        if (Find(id) is not { } source) return null;
        var copy = QuoteWorkflow.CopyAsDraft(source, QuoteNumbering.Next(_quotes.Select(q => q.Number), Today.Year), Today);
        Insert(copy);
        return copy;
    }

    /// <summary>
    /// Taslağı günceller. <paramref name="update"/> her zaman en güncel kaydı alır.
    /// Dondurulmuş teklif değiştirilemez (durum değişikliği için <see cref="ChangeStatus"/>).
    /// </summary>
    public void Update(Guid id, Func<Quote, Quote> update, object? source = null)
    {
        var index = _quotes.FindIndex(q => q.Id == id);
        if (index < 0 || !_quotes[index].IsEditable) return;

        var updated = update(_quotes[index]);
        if (updated == _quotes[index]) return;
        Replace(index, updated, source);
    }

    /// <exception cref="InvalidOperationException">Geçiş izinli değilse veya satırlar hesaplanamıyorsa.</exception>
    public Quote ChangeStatus(Guid id, QuoteStatus to)
    {
        var index = _quotes.FindIndex(q => q.Id == id);
        if (index < 0) throw new InvalidOperationException("Teklif bulunamadı.");

        var updated = QuoteWorkflow.Transition(
            _quotes[index], to, _workspace.FindProduct, _workspace.Catalog, _workspace.Assumptions, Now);
        Replace(index, updated, source: null);
        return updated;
    }

    public void Delete(Guid id)
    {
        if (_quotes.RemoveAll(q => q.Id == id) == 0) return;
        _persistence.Schedule($"quote:{id}", () => _store.DeleteQuote(id));
        Raise(QuoteChangeKind.List, id);
    }

    private void Insert(Quote quote)
    {
        _quotes.Insert(0, quote);
        _persistence.Schedule($"quote:{quote.Id}", () => _store.SaveQuote(quote));
        Raise(QuoteChangeKind.List, quote.Id);
    }

    private void Replace(int index, Quote updated, object? source)
    {
        _quotes[index] = updated;
        _persistence.Schedule($"quote:{updated.Id}", () => _store.SaveQuote(updated));
        Raise(QuoteChangeKind.Quote, updated.Id, source);
    }

    private void Raise(QuoteChangeKind kind, Guid? id = null, object? source = null) =>
        Changed?.Invoke(this, new QuoteChangedEventArgs(kind, id, source));
}

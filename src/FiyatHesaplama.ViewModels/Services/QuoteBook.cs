using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Inventory;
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
/// <item>Stok etkileri (bölüm 12): "Üretildi" → tüketim hareketleri; üretilmiş teklif iptal edilirse ters kayıt.
/// "Onaylandı" için kayıt yazılmaz; rezerve, onaylı tekliflerden formülle hesaplanır.</item>
/// </list>
/// </summary>
public sealed class QuoteBook
{
    private readonly IQuoteStore _store;
    private readonly IPersistenceScheduler _persistence;
    private readonly Workspace _workspace;
    private readonly InventoryBook _inventory;
    private readonly TimeProvider _clock;
    private readonly List<Quote> _quotes = [];

    public QuoteBook(IQuoteStore store, IPersistenceScheduler persistence, Workspace workspace, InventoryBook inventory,
        TimeProvider clock)
    {
        _store = store;
        _persistence = persistence;
        _workspace = workspace;
        _inventory = inventory;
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

    /// <summary>
    /// Teklife özel alternatif parça onayı: <paramref name="lineId"/> satırında <paramref name="partId"/> yerine
    /// <paramref name="substituteId"/> kullanılır (null = onayı kaldır). Müşteri fiyatı ve donmuş değerler değişmez;
    /// rezervasyon, malzeme ihtiyacı ve üretimde stok düşümü değişir. <see cref="Quote.AllowsSubstitution"/> gerekir.
    /// </summary>
    /// <returns>Değişiklik yapıldıysa true.</returns>
    public bool SetSubstitution(Guid quoteId, Guid lineId, Guid partId, Guid? substituteId)
    {
        var index = _quotes.FindIndex(q => q.Id == quoteId);
        if (index < 0 || !_quotes[index].AllowsSubstitution) return false;

        var quote = _quotes[index];
        var lines = quote.Lines.Select(l =>
        {
            if (l.Id != lineId) return l;
            var map = l.Substitutions.Where(kv => kv.Key != partId).ToDictionary();
            if (substituteId is { } s && s != partId) map[partId] = s;
            return l with { Substitutions = map.Count == 0 ? QuoteLine.NoSubstitutions : map };
        }).ToList();

        if (lines.SequenceEqual(quote.Lines, ReferenceEqualityComparer.Instance)) return false;
        Replace(index, quote with { Lines = lines }, source: null);
        return true;
    }

    /// <summary>
    /// Parça birleştirme: teklif satırlarındaki alternatif onaylarında kaynak parçalar hedefe çevrilir. Tüm durumlarda
    /// (gönderilmiş/üretilmiş dahil) yapılır: müşteri fiyatı ve donmuş değerler parça kimliği tutmaz, yalnızca
    /// rezervasyon ve stok düşümü hangi kaydın kullanılacağını bilmelidir.
    /// </summary>
    public void RemapParts(IReadOnlySet<Guid> sources, Guid target)
    {
        for (var index = 0; index < _quotes.Count; index++)
        {
            var quote = _quotes[index];
            var changed = false;
            var lines = quote.Lines.Select(l =>
            {
                if (PartMerge.RemapSubstitutions(l.Substitutions, sources, target) is not { } map) return l;
                changed = true;
                return l with { Substitutions = map.Count == 0 ? QuoteLine.NoSubstitutions : map };
            }).ToList();
            if (changed) Replace(index, quote with { Lines = lines }, source: null);
        }
    }

    /// <exception cref="InvalidOperationException">Geçiş izinli değilse veya satırlar hesaplanamıyorsa.</exception>
    public Quote ChangeStatus(Guid id, QuoteStatus to)
    {
        var index = _quotes.FindIndex(q => q.Id == id);
        if (index < 0) throw new InvalidOperationException("Teklif bulunamadı.");

        var previous = _quotes[index];
        var updated = QuoteWorkflow.Transition(
            previous, to, _workspace.FindProduct, _workspace.Catalog, _workspace.Assumptions, Now);

        // Önce stok, sonra teklif: ikisi aynı kayıt kuyruğundan sırayla yazılır.
        if (to == QuoteStatus.Produced)
            _inventory.Add(MaterialRequirementService.ProductionConsumption(updated, _workspace.FindProduct, _workspace.Catalog, Now));
        else if (previous.Status == QuoteStatus.Produced)
            _inventory.Add(StockLedger.ReverseProduction(_inventory.Movements, id, updated.Number, Now));

        Replace(index, updated, source: null);
        return updated;
    }

    /// <summary>
    /// "Üretildi" öncesi kontrol: kullanılabilir stoğun yetmediği parçalar (bölüm 12). Boşsa stok yeterli.
    /// Teklifin kendi rezervasyonu düşülmez (zaten ihtiyacın kendisidir).
    /// </summary>
    public IReadOnlyList<RequirementLine> ProductionShortages(Guid id)
    {
        if (Find(id) is not { } quote) return [];
        var demands = Demand.FromQuote(quote, _workspace.FindProduct).ToList();
        var reservations = MaterialRequirementService.Reservations(_quotes, _workspace.FindProduct, _workspace.Catalog);
        return MaterialRequirementService
            .Calculate(demands, _workspace.Catalog, _inventory.OnHand, reservations, _workspace.Assumptions)
            .Lines.Where(l => l.Net > 0).ToList();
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

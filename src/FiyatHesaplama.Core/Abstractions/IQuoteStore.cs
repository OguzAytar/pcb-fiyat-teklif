using FiyatHesaplama.Core.Quotes;

namespace FiyatHesaplama.Core.Abstractions;

/// <summary>
/// Tekliflerin kalıcı deposu (satırlar ve snapshot dahil). Uygulama: FiyatHesaplama.Data (SQLite).
/// Ürün deposundan ayrıdır: teklif satırları ürünü kimlikle anar, ürün silinse de teklif (snapshot'ıyla) yaşar.
/// </summary>
public interface IQuoteStore
{
    IReadOnlyList<Quote> LoadQuotes();

    /// <summary>Teklifi, satırlarını ve snapshot'ını tek işlemde kaydeder (ekle veya güncelle).</summary>
    void SaveQuote(Quote quote);

    void DeleteQuote(Guid quoteId);
}

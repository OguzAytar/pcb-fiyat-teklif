using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Rates;

namespace FiyatHesaplama.Interop.Rates;

/// <summary>
/// TCMB günlük kur dosyası (prompt.md bölüm 18). Hafta sonu ve tatillerde dosya son iş gününün kurunu verir;
/// tarih dosyanın içinden okunur. Çözümleme Core'daki <see cref="TcmbRateParser"/>'dadır (test edilebilir).
/// </summary>
public sealed class TcmbExchangeRateSource(HttpClient http) : IExchangeRateSource
{
    public static readonly Uri TodayUrl = new("https://www.tcmb.gov.tr/kurlar/today.xml");

    public async Task<FetchedRate> FetchUsdTryAsync(ExchangeRateKind kind, CancellationToken cancellationToken = default)
    {
        string xml;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            xml = await http.GetStringAsync(TodayUrl, timeout.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new ExchangeRateException($"TCMB'ye bağlanılamadı: {ex.Message}", ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ExchangeRateException("TCMB 15 saniye içinde yanıt vermedi.", ex);
        }

        return TcmbRateParser.ParseUsd(xml, kind);
    }
}

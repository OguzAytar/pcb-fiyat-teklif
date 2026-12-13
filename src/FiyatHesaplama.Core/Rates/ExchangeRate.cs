using System.Globalization;
using System.Xml.Linq;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Rates;

/// <summary>Kur geçmişi kaydı: her "Kuru güncelle" onayı bir satır.</summary>
public sealed record ExchangeRateRecord(Guid Id, DateOnly Date, decimal Rate, ExchangeRateKind Kind, string Source, DateTimeOffset RecordedAt);

/// <summary>Kaynaktan okunan kur (henüz uygulanmadı).</summary>
public sealed record FetchedRate(DateOnly Date, decimal Rate, ExchangeRateKind Kind, string Source);

/// <summary>Kur okunamadı (internet yok, dosya bozuk…). Mesaj kullanıcıya gösterilir.</summary>
public sealed class ExchangeRateException(string message, Exception? inner = null) : Exception(message, inner);

public static class ExchangeRates
{
    public static string DisplayName(ExchangeRateKind kind) => kind switch
    {
        ExchangeRateKind.ForexBuying => "Döviz Alış",
        ExchangeRateKind.ForexSelling => "Döviz Satış",
        ExchangeRateKind.BanknoteBuying => "Efektif Alış",
        ExchangeRateKind.BanknoteSelling => "Efektif Satış",
        _ => kind.ToString(),
    };

    /// <summary>Kur tarihi eşikten eski mi? Tarih bilinmiyorsa eski sayılır (güncellenmesi önerilir).</summary>
    public static bool IsStale(DateOnly? rateDate, DateOnly today, int warningDays) =>
        rateDate is not { } d || today.DayNumber - d.DayNumber > warningDays;
}

/// <summary>
/// TCMB today.xml çözümleyici. Biçim:
/// &lt;Tarih_Date Tarih="13.12.2026" Date="12/13/2026"&gt;&lt;Currency Kod="USD"&gt;&lt;Unit&gt;1&lt;/Unit&gt;
/// &lt;ForexBuying&gt;34.6123&lt;/ForexBuying&gt;… Sayılar nokta ondalıklıdır; Unit &gt; 1 ise birime bölünür.
/// </summary>
public static class TcmbRateParser
{
    public const string Source = "TCMB today.xml";

    public static FetchedRate ParseUsd(string xml, ExchangeRateKind kind)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new ExchangeRateException("TCMB kur dosyası okunamadı (geçersiz XML).", ex);
        }

        var root = doc.Root ?? throw new ExchangeRateException("TCMB kur dosyası boş.");
        var dateText = (string?)root.Attribute("Tarih");
        if (!DateOnly.TryParseExact(dateText, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new ExchangeRateException($"TCMB kur dosyasında tarih okunamadı ('{dateText}').");

        var usd = root.Elements("Currency").FirstOrDefault(c => (string?)c.Attribute("Kod") == "USD")
                  ?? throw new ExchangeRateException("TCMB kur dosyasında USD bulunamadı.");

        var valueText = ((string?)usd.Element(kind.ToString()))?.Trim();
        if (!decimal.TryParse(valueText, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ExchangeRateException($"TCMB dosyasında USD {ExchangeRates.DisplayName(kind)} kuru yok.");

        var unitText = ((string?)usd.Element("Unit"))?.Trim();
        var unit = int.TryParse(unitText, NumberStyles.None, CultureInfo.InvariantCulture, out var u) && u > 0 ? u : 1;

        return new FetchedRate(date, value / unit, kind, Source);
    }
}

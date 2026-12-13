namespace FiyatHesaplama.Core.Models;

/// <summary>TCMB günlük bültenindeki kur türleri (bölüm 18). Adlar XML öğe adlarıyla aynıdır.</summary>
public enum ExchangeRateKind
{
    ForexBuying,
    ForexSelling,
    BanknoteBuying,
    BanknoteSelling,
}

namespace FiyatHesaplama.Core.Pricing;

/// <summary>İskonto girdi türü: kullanıcının yazdığı ("sabitlenen") alan. Diğer ikisi hesaplanır.</summary>
public enum DiscountMode
{
    /// <summary>"İskonto %": değer kesir (0.10 = %10).</summary>
    Percent,

    /// <summary>"İskonto tutarı (TL)".</summary>
    Amount,

    /// <summary>"İskontolu fiyat (TL)" — sepet genelinde "Hedef genel toplam".</summary>
    TargetPrice,
}

/// <param name="Amount">İndirim_tutarı (KDV dahil).</param>
/// <param name="DiscountedPrice">İskontolu_fiyat (KDV dahil).</param>
/// <param name="Percent">İskonto_% (kesir).</param>
public sealed record DiscountResult(decimal Amount, decimal DiscountedPrice, decimal Percent);

/// <summary>
/// KDV dahil fiyat üzerinden iskonto (prompt.md bölüm 6). Üç mod aynı zincire düşer:
/// önce İndirim_tutarı bulunur, sonra İskontolu_fiyat ve İskonto_% ondan hesaplanır.
/// Bu sayede modlar arasında geçiş yapıldığında değerler karşılıklı tutarlıdır.
/// Sepet geneli iskontosu (bölüm 11) da aynı sınıfı ara toplam üzerinden kullanır.
/// </summary>
public static class DiscountCalculator
{
    public static DiscountResult None(decimal priceInclVat) => new(0m, priceInclVat, 0m);

    public static DiscountResult Calculate(decimal priceInclVat, DiscountMode mode, decimal value)
    {
        var amount = mode switch
        {
            DiscountMode.Percent => priceInclVat * value,        // İndirim = Fiyat_KDVdahil × Değer
            DiscountMode.Amount => value,                        // İndirim = Değer
            DiscountMode.TargetPrice => priceInclVat - value,    // İndirim = Fiyat_KDVdahil − Değer
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

        var discounted = priceInclVat - amount;                  // İskontolu_fiyat = Fiyat_KDVdahil − İndirim
        var percent = priceInclVat == 0 ? 0m : amount / priceInclVat; // İskonto_% (fiyat 0 ise 0)
        return new DiscountResult(amount, discounted, percent);
    }
}

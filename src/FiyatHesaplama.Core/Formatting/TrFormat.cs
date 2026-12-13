using System.Globalization;

namespace FiyatHesaplama.Core.Formatting;

/// <summary>
/// tr-TR gösterim ve ayrıştırma (prompt.md bölüm 9). Hesap asla yuvarlanmaz;
/// buradaki yuvarlama yalnızca ekrana/rapora yazarken ve test karşılaştırmalarında kullanılır.
/// </summary>
public static class TrFormat
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Excel'in ROUND davranışı: .5 sıfırdan uzağa (bankacı yuvarlaması değil).</summary>
    public static decimal Round(decimal value, int decimals = 2) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    /// <summary>Para: #,##0.00, negatif parantezli. 1495.9 → "1.495,90", −231.14 → "(231,14)".</summary>
    public static string Money(decimal value) =>
        Round(value).ToString("#,##0.00;(#,##0.00)", Culture);

    /// <summary>Yüzde, Türkçe yazımla işaret başta: 0.0715 → "%7,2", −0.05 → "(%5,0)".</summary>
    public static string Percent(decimal fraction)
    {
        var p = Round(fraction * 100m, 1);
        var text = "%" + Math.Abs(p).ToString("0.0", Culture);
        return p < 0 ? $"({text})" : text;
    }

    /// <summary>Kur: 0.000. 51.097 → "51,097".</summary>
    public static string Rate(decimal value) => Round(value, 3).ToString("#,##0.000", Culture);

    /// <summary>Parça birim fiyatı: en az 2, en çok 4 ondalık (0,6283 · 12,50).</summary>
    public static string UnitPrice(decimal value) => Round(value, 4).ToString("#,##0.00##", Culture);

    /// <summary>
    /// Kullanıcı girdisini tr-TR kurallarıyla okur ("1.500,25", "1500,25", "%20" ya da "20%").
    /// Yüzde işareti varsa sonuç kesir olarak döner (%20 → 0.20).
    /// </summary>
    /// <param name="allowThousands">
    /// false ise binlik ayracı (nokta) kabul edilmez. Kur gibi alanlarda "51.097" yazımının
    /// sessizce 51097 olarak okunmasını engeller; kullanıcı hata görür ve virgülle yazar.
    /// </param>
    public static bool TryParseDecimal(string? text, out decimal value, bool allowThousands = true)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var s = text.Trim();
        var isPercent = s.StartsWith('%') || s.EndsWith('%');
        s = s.Trim('%').Trim();

        var negative = s.StartsWith('(') && s.EndsWith(')');
        if (negative) s = s[1..^1];

        var styles = allowThousands ? NumberStyles.Number : NumberStyles.Number & ~NumberStyles.AllowThousands;
        if (!decimal.TryParse(s, styles, Culture, out var parsed)) return false;
        if (negative) parsed = -parsed;
        value = isPercent ? parsed / 100m : parsed;
        return true;
    }
}

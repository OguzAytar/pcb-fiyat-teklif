using System.Globalization;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.ViewModels.Parts;

/// <summary>
/// Kademeli fiyatların tek satırlık metin biçimi (prompt.md bölüm 17): <c>"1:0,85; 10:0,40; 100:0,25"</c>
/// = "1+ adet 0,85 · 10+ adet 0,40 · 100+ adet 0,25" (USD değil, TRY/adet, KDV hariç).
/// Tablo hücresinde düzenlenebilsin diye metin; ayrıştırma burada, tek yerde.
/// </summary>
public static class PriceBreakText
{
    public static string Format(IReadOnlyList<PriceBreak> breaks) =>
        string.Join("; ", breaks.OrderBy(b => b.MinQuantity)
            .Select(b => $"{b.MinQuantity}:{b.UnitPrice.ToString("0.#####", TrFormat.Culture)}"));

    /// <returns>Başarılıysa sıralı kademeler; boş metin = kademe yok.</returns>
    public static bool TryParse(string? text, out IReadOnlyList<PriceBreak> breaks, out string? error)
    {
        breaks = [];
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var result = new List<PriceBreak>();
        foreach (var raw in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var qty)
                || qty < 1
                || !TrFormat.TryParseDecimal(parts[1], out var price, allowThousands: false)
                || price < 0)
            {
                error = $"'{raw}' okunamadı. Biçim: adet:fiyat; adet:fiyat (ör. 1:0,85; 10:0,40).";
                return false;
            }

            if (result.Any(b => b.MinQuantity == qty))
            {
                error = $"{qty} adet kademesi iki kez yazılmış.";
                return false;
            }

            result.Add(new PriceBreak(qty, price));
        }

        breaks = [.. result.OrderBy(b => b.MinQuantity)];
        return true;
    }
}

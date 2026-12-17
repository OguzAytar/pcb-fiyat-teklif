namespace FiyatHesaplama.ViewModels.Presentation;

/// <summary>
/// Bir oran çubuğunun dilimi (maliyet dağılımı, kâr/maliyet, teklif durumları). Renk burada yoktur: <see cref="Tone"/> bir
/// addır, rengi View katmanı seçer (ViewModel'de Brush olmaz).
/// </summary>
/// <param name="Value">Dilimin büyüklüğü; çubuktaki genişliği bununla orantılıdır. Negatif değer dilim açmaz.</param>
/// <param name="ShareText">Toplam içindeki payı, ör. "%24,3".</param>
public sealed record ChartSegment(string Label, decimal Value, string ValueText, string ShareText, string Tone)
{
    public double Weight => Value > 0 ? (double)Value : 0;

    /// <summary>Verilen kalemlerden dilimleri kurar: sıfır ve negatifler atılır, pay toplam üzerinden hesaplanır.</summary>
    public static IReadOnlyList<ChartSegment> Build(IEnumerable<(string Label, decimal Value, string Tone)> items,
        Func<decimal, string> format)
    {
        var positive = items.Where(i => i.Value > 0).ToList();
        var total = positive.Sum(i => i.Value);
        return [.. positive.Select(i => new ChartSegment(i.Label, i.Value, format(i.Value),
            total > 0 ? Core.Formatting.TrFormat.Percent(i.Value / total) : "", i.Tone))];
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Bom;

namespace FiyatHesaplama.Wpf.Converters;

/// <summary>
/// Renk kararları yalnızca burada (View katmanı). ViewModel durum enum'u verir, renk buradan gelir;
/// böylece ViewModel'de Brush olmaz (prompt.md bölüm 1, Avalonia taşınabilirliği).
/// </summary>
public static class Palette
{
    public static readonly Brush None = Freeze(Color.FromRgb(0xF8, 0xD7, 0xDA));        // Yok: kırmızı
    public static readonly Brush Estimated = Freeze(Color.FromRgb(0xFF, 0xF3, 0xCD));   // Tahmini: sarı
    public static readonly Brush Approximate = Freeze(Color.FromRgb(0xFF, 0xE0, 0xB2)); // Yaklaşık: turuncu
    public static readonly Brush Exact = Freeze(Color.FromRgb(0xD4, 0xED, 0xDA));       // Tam: yeşil
    public static readonly Brush Ok = Freeze(Color.FromRgb(0x1E, 0x7E, 0x34));
    public static readonly Brush Warning = Freeze(Color.FromRgb(0xB2, 0x6A, 0x00));
    public static readonly Brush Loss = Freeze(Color.FromRgb(0xC6, 0x28, 0x28));
    public static readonly Brush Info = Freeze(Color.FromRgb(0xD6, 0xE4, 0xF7));        // Gönderildi: mavi
    public static readonly Brush Muted = Freeze(Color.FromRgb(0xE4, 0xE4, 0xE4));       // İptal: gri

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Eşleşme türü → satır/hücre zemin rengi.</summary>
public sealed class MatchTypeToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        PartMatchType.Exact => Palette.Exact,
        PartMatchType.Approximate => Palette.Approximate,
        PartMatchType.Estimated => Palette.Estimated,
        PartMatchType.None => Palette.None,
        PartMatchType.NotCosted => Palette.Muted,   // Maliyetsiz: gri
        _ => Brushes.Transparent,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Eşleşme türü → Türkçe ad (açılır listelerde).</summary>
public sealed class MatchTypeToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PartMatchType t ? BomLineViewModel.StatusName(t) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Marj seviyesi → yazı rengi (bölüm 16).</summary>
public sealed class MarginLevelToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        MarginLevel.Ok => Palette.Ok,
        MarginLevel.BelowMinimum => Palette.Warning,
        MarginLevel.Loss => Palette.Loss,
        _ => Brushes.Gray,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Teklif durumu → rozet zemin rengi.</summary>
public sealed class QuoteStatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        QuoteStatus.Draft => Palette.Estimated,
        QuoteStatus.Sent => Palette.Info,
        QuoteStatus.Approved or QuoteStatus.Produced => Palette.Exact,
        QuoteStatus.Cancelled => Palette.Muted,
        _ => Brushes.Transparent,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>null veya boş metin → Collapsed; aksi hâlde Visible. "Invert" parametresi tersini yapar.</summary>
public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var empty = value is null || value is string { Length: 0 } || value is false || value is 0;
        if (parameter is "Invert") empty = !empty;
        return empty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>BOM revizyon karşılaştırması (bölüm 19): eklenen yeşil, çıkan kırmızı, değişen turuncu, adet değişen sarı.</summary>
public sealed class BomChangeToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        BomChangeKind.Added => Palette.Exact,
        BomChangeKind.Removed => Palette.None,
        BomChangeKind.Changed => Palette.Approximate,
        BomChangeKind.QuantityChanged => Palette.Estimated,
        _ => Brushes.Transparent,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>bool → !bool (ör. IsReadOnly → IsEnabled).</summary>
public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

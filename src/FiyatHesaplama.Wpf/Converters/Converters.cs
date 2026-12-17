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

/// <summary>
/// Gezinme şeridindeki grup: sayfanın türünden bulunur (başlık metninden değil), böylece başlık değişse de grup değişmez.
/// </summary>
public sealed class NavGroupConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ViewModels.Products.ProductsPageViewModel or ViewModels.Comparison.ComparisonPageViewModel
            or ViewModels.Quotes.QuotesPageViewModel => "Fiyatlama",
        ViewModels.Dashboard.DashboardPageViewModel => "",
        ViewModels.Inventory.RequirementsPageViewModel or ViewModels.Inventory.StockPageViewModel
            or BomPageViewModel or ViewModels.Parts.PartsPageViewModel => "Malzeme",
        _ => "Sistem",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// Ton adı → fırça. Parametre: "Solid" (varsayılan, canlı renk), "Tint" (açık zemin) ya da "Text" (zemin üzerindeki koyu yazı).
/// ViewModel yalnızca ton adını verir (ör. grafik dilimi "profit", stok göstergesi "low"); renk burada seçilir.
/// </summary>
public sealed class ToneBrushConverter : IValueConverter
{
    private static readonly Dictionary<string, (Brush Solid, Brush Tint, Brush Text)> Tones = new()
    {
        ["violet"] = Make("#6C5CE7", "#EEEBFE", "#4332B8"),
        ["blue"] = Make("#2F80ED", "#E4EFFD", "#1558B8"),
        ["teal"] = Make("#0FA3A3", "#DDF4F3", "#0A6E6E"),
        ["green"] = Make("#1FA971", "#DEF4E9", "#12734B"),
        ["amber"] = Make("#F0A20B", "#FDF1D6", "#8A5A00"),
        ["rose"] = Make("#E5484D", "#FDE8E9", "#B3262B"),
        ["pink"] = Make("#D6409F", "#FBE6F3", "#9C2372"),
        ["slate"] = Make("#8A93A8", "#EBEEF4", "#4B5468"),
    };

    /// <summary>Alan adlarının (maliyet kalemi, stok durumu) hangi tona düştüğü.</summary>
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["material"] = "blue", ["pcb"] = "teal", ["labor"] = "violet", ["test"] = "pink", ["pack"] = "amber",
        ["hidden"] = "slate", ["profit"] = "green",
        ["low"] = "rose", ["warn"] = "amber", ["ok"] = "green", ["none"] = "slate",
    };

    private static (Brush, Brush, Brush) Make(string solid, string tint, string text) => (Freeze(solid), Freeze(tint), Freeze(text));

    private static Brush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = value as string ?? "slate";
        if (Aliases.TryGetValue(name, out var alias)) name = alias;
        var tone = Tones.GetValueOrDefault(name, Tones["slate"]);
        return parameter switch { "Tint" => tone.Tint, "Text" => tone.Text, _ => tone.Solid };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Sayfa türü ya da girdi grubu adı → simge (Segoe Fluent Icons). Gezinme şeridi ve form grup başlıkları kullanır.</summary>
public sealed class GlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ViewModels.Dashboard.DashboardPageViewModel => "",
        ViewModels.Products.ProductsPageViewModel => "",
        ViewModels.Comparison.ComparisonPageViewModel => "",
        ViewModels.Quotes.QuotesPageViewModel => "",
        ViewModels.Inventory.RequirementsPageViewModel => "",
        ViewModels.Inventory.StockPageViewModel => "",
        BomPageViewModel => "",
        ViewModels.Parts.PartsPageViewModel => "",
        ViewModels.Settings.AssumptionsPageViewModel => "",
        ViewModels.Import.ImportPageViewModel => "",
        ViewModels.Backups.BackupsPageViewModel => "",
        ViewModels.AiConnection.AiConnectionPageViewModel => "",
        "Fiyat ve adet" => "",
        "PCB" => "",
        "Üretim" => "",
        "Malzeme" => "",
        _ => "",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Ürün girdisinin (alan adı) formdaki grubu.</summary>
public sealed class InputGroupConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        nameof(Core.Models.ProductInputs.Margin) or nameof(Core.Models.ProductInputs.Quantity) => "Fiyat ve adet",
        nameof(Core.Models.ProductInputs.PcbUnitPriceUsd) or nameof(Core.Models.ProductInputs.PcbFixedCost)
            or nameof(Core.Models.ProductInputs.PcbShipping) => "PCB",
        nameof(Core.Models.ProductInputs.UnmatchedEstimatePerBoard) or nameof(Core.Models.ProductInputs.MaterialShippingManual) => "Malzeme",
        _ => "Üretim",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

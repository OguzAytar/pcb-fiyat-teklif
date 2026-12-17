using System.Windows;
using System.Windows.Media;

namespace FiyatHesaplama.Wpf.Behaviors;

/// <summary>
/// Ortak görünüm için eklenmiş özellikler. Düğme şablonu (Themes/Styles.xaml) bunları okur: bir düğmenin simgesi ve
/// üzerine gelince / basınca zemin rengi stil değiştirmeden verilebilir.
/// </summary>
public static class Ui
{
    /// <summary>Düğme metninin solundaki simge (Segoe Fluent Icons kod noktası). Boşsa simge yeri açılmaz.</summary>
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(Ui), new PropertyMetadata(""));

    public static string GetGlyph(DependencyObject element) => (string)element.GetValue(GlyphProperty);

    public static void SetGlyph(DependencyObject element, string value) => element.SetValue(GlyphProperty, value);

    public static readonly DependencyProperty HoverBackgroundProperty =
        DependencyProperty.RegisterAttached("HoverBackground", typeof(Brush), typeof(Ui), new PropertyMetadata(null));

    public static Brush? GetHoverBackground(DependencyObject element) => (Brush?)element.GetValue(HoverBackgroundProperty);

    public static void SetHoverBackground(DependencyObject element, Brush? value) => element.SetValue(HoverBackgroundProperty, value);

    public static readonly DependencyProperty PressedBackgroundProperty =
        DependencyProperty.RegisterAttached("PressedBackground", typeof(Brush), typeof(Ui), new PropertyMetadata(null));

    public static Brush? GetPressedBackground(DependencyObject element) => (Brush?)element.GetValue(PressedBackgroundProperty);

    public static void SetPressedBackground(DependencyObject element, Brush? value) => element.SetValue(PressedBackgroundProperty, value);
}

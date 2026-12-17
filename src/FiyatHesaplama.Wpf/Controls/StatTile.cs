using System.Windows;
using System.Windows.Controls;

namespace FiyatHesaplama.Wpf.Controls;

/// <summary>
/// Özet kutusu: renkli zemin üzerinde simge, etiket, büyük değer ve isteğe bağlı kısa not.
/// Görünümü Themes/Styles.xaml'deki şablondan gelir; rengi <see cref="Tone"/> adından (violet, blue, teal, green, amber, rose, slate…).
/// </summary>
public class StatTile : Control
{
    public static readonly DependencyProperty LabelProperty = Register(nameof(Label));
    public static readonly DependencyProperty ValueProperty = Register(nameof(Value));
    public static readonly DependencyProperty NoteProperty = Register(nameof(Note));
    public static readonly DependencyProperty GlyphProperty = Register(nameof(Glyph));
    public static readonly DependencyProperty ToneProperty =
        DependencyProperty.Register(nameof(Tone), typeof(string), typeof(StatTile), new PropertyMetadata("violet"));

    private static DependencyProperty Register(string name) =>
        DependencyProperty.Register(name, typeof(string), typeof(StatTile), new PropertyMetadata(""));

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Note { get => (string)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Tone { get => (string)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
}

using System.Windows;
using System.Windows.Controls;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.Wpf.Behaviors;

/// <summary>
/// Sayısal giriş kutusu davranışı: odak çıkınca <see cref="NumericInput.Normalize"/> ("1500" → "1.500,00"),
/// odak girince tüm metni seç (Excel'deki gibi üzerine yazmak kolay olsun).
/// Kullanım: <c>&lt;TextBox b:InputBehaviors.IsNumeric="True" DataContext="{Binding Input}" /&gt;</c>
/// </summary>
public static class InputBehaviors
{
    public static readonly DependencyProperty IsNumericProperty = DependencyProperty.RegisterAttached(
        "IsNumeric", typeof(bool), typeof(InputBehaviors), new PropertyMetadata(false, OnIsNumericChanged));

    public static bool GetIsNumeric(DependencyObject d) => (bool)d.GetValue(IsNumericProperty);

    public static void SetIsNumeric(DependencyObject d, bool value) => d.SetValue(IsNumericProperty, value);

    private static void OnIsNumericChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.LostFocus -= OnLostFocus;
        box.GotKeyboardFocus -= OnGotFocus;
        if (e.NewValue is true)
        {
            box.LostFocus += OnLostFocus;
            box.GotKeyboardFocus += OnGotFocus;
        }
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: NumericInput input }) input.Normalize();
    }

    private static void OnGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) box.Dispatcher.BeginInvoke(box.SelectAll);
    }
}

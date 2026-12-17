using System.Windows;
using System.Windows.Controls;

namespace FiyatHesaplama.Wpf.Controls;

/// <summary>
/// Çocuklarını yatayda, <see cref="WeightProperty"/> ağırlıklarıyla orantılı genişlikte dizer: oran çubuğunun (maliyet dağılımı,
/// kâr/maliyet) paneli. Grid'in yıldız sütunları ItemsControl'de kullanılamadığı için ayrı panel.
/// </summary>
public sealed class WeightPanel : Panel
{
    public static readonly DependencyProperty WeightProperty = DependencyProperty.RegisterAttached(
        "Weight", typeof(double), typeof(WeightPanel),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsParentArrange | FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static double GetWeight(DependencyObject element) => (double)element.GetValue(WeightProperty);

    public static void SetWeight(DependencyObject element, double value) => element.SetValue(WeightProperty, value);

    /// <summary>Dilimler arasındaki boşluk.</summary>
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(WeightPanel), new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private static double WeightOf(UIElement child) => Math.Max(0, GetWeight(child));

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(c => WeightOf(c) > 0).ToList();
        var total = visible.Sum(WeightOf);
        var usable = Math.Max(0, finalSize.Width - Gap * Math.Max(0, visible.Count - 1));
        var x = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            var weight = WeightOf(child);
            if (weight <= 0 || total <= 0)
            {
                child.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }
            var width = usable * weight / total;
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Gap;
        }
        return finalSize;
    }
}

using System.Windows;
using System.Windows.Media;

namespace FiyatHesaplama.Wpf.Controls;

/// <summary>
/// Tek değerli oran çubuğu: iz üzerinde <see cref="Ratio"/> kadar dolu. İsteğe bağlı <see cref="InnerRatio"/>, dolu kısmın
/// içinde ikinci bir payı (ör. fiyatın içindeki maliyet) <see cref="InnerFill"/> ile gösterir.
/// </summary>
public sealed class RatioBar : FrameworkElement
{
    private static DependencyProperty Number(string name, double value = 0) => DependencyProperty.Register(
        name, typeof(double), typeof(RatioBar), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty Paint(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(RatioBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RatioProperty = Number(nameof(Ratio));
    public static readonly DependencyProperty InnerRatioProperty = Number(nameof(InnerRatio));
    public static readonly DependencyProperty RadiusProperty = Number(nameof(Radius), 4);
    public static readonly DependencyProperty FillProperty = Paint(nameof(Fill));
    public static readonly DependencyProperty InnerFillProperty = Paint(nameof(InnerFill));
    public static readonly DependencyProperty TrackProperty = Paint(nameof(Track));

    public double Ratio { get => (double)GetValue(RatioProperty); set => SetValue(RatioProperty, value); }
    public double InnerRatio { get => (double)GetValue(InnerRatioProperty); set => SetValue(InnerRatioProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? InnerFill { get => (Brush?)GetValue(InnerFillProperty); set => SetValue(InnerFillProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    private static double Clamp(double value) => double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        var radius = Math.Min(Radius, height / 2);

        if (Track is not null) drawingContext.DrawRoundedRectangle(Track, null, new Rect(0, 0, width, height), radius, radius);

        var filled = width * Clamp(Ratio);
        if (filled <= 0) return;
        filled = Math.Max(filled, Math.Min(width, radius * 2));   // çok küçük oran da görünür bir nokta bıraksın
        if (Fill is not null) drawingContext.DrawRoundedRectangle(Fill, null, new Rect(0, 0, filled, height), radius, radius);

        var inner = filled * Clamp(InnerRatio);
        if (inner > 0 && InnerFill is not null)
            drawingContext.DrawRoundedRectangle(InnerFill, null, new Rect(0, 0, Math.Max(inner, radius * 2), height), radius, radius);
    }
}

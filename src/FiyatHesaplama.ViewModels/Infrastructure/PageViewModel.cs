using CommunityToolkit.Mvvm.ComponentModel;

namespace FiyatHesaplama.ViewModels.Infrastructure;

/// <summary>Ana penceredeki bir sekme/sayfa.</summary>
public abstract class PageViewModel(string title) : ObservableObject
{
    public string Title { get; } = title;

    /// <summary>Erişilebilirlik ve ekran okuyucular sekmeyi tür adıyla değil başlığıyla okusun.</summary>
    public override string ToString() => Title;
}

/// <summary>Etiketli sayısal giriş satırı (girdi panelleri bu listeden üretilir; XAML tekrarı olmaz).</summary>
/// <param name="Field">Hesap katmanındaki alan adı (ValidationIssue.Field ile eşleşir).</param>
public sealed partial class LabeledInput(string field, string label, string unit, NumericInput input) : ObservableObject
{
    public string Field { get; } = field;
    public string Label { get; } = label;
    public string Unit { get; } = unit;
    public NumericInput Input { get; } = input;

    /// <summary>Alanın altında gösterilen hesaplanmış bilgi (ör. PCB USD girdisinin altında TRY karşılığı).</summary>
    [ObservableProperty]
    private string? _hint;
}

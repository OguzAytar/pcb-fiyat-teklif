using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FiyatHesaplama.ViewModels.Comparison;

namespace FiyatHesaplama.Wpf.Views;

/// <summary>
/// Karşılaştırma tablosu: ürün sayısı değişken olduğu için sütunlar XAML'de değil burada kurulur.
/// Yalnızca görünüm mantığı içerir (sütun üretimi); veri ViewModel'den gelir.
/// </summary>
public partial class ComparisonView : UserControl
{
    private ComparisonPageViewModel? _viewModel;

    public ComparisonView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as ComparisonPageViewModel);
    }

    private void Attach(ComparisonPageViewModel? viewModel)
    {
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = viewModel;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        BuildColumns();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComparisonPageViewModel.Columns)) BuildColumns();
    }

    private void BuildColumns()
    {
        Grid.Columns.Clear();
        if (_viewModel is null) return;

        Grid.Columns.Add(Text("Kalem", nameof(ComparisonRow.Label), alignRight: false, width: 280));
        Grid.Columns.Add(Text("Birim", nameof(ComparisonRow.Unit), alignRight: false, width: 100));
        for (var i = 0; i < _viewModel.Columns.Count; i++)
            Grid.Columns.Add(Text(_viewModel.Columns[i], $"{nameof(ComparisonRow.Cells)}[{i}]", alignRight: true, width: 140));
        Grid.Columns.Add(Text(ComparisonPageViewModel.TotalColumnTitle, nameof(ComparisonRow.Total), alignRight: true, width: 170, bold: true));
    }

    private static DataGridTextColumn Text(string header, string path, bool alignRight, double width, bool bold = false)
    {
        var style = new Style(typeof(TextBlock));
        if (alignRight) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        if (bold) style.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        style.Setters.Add(new Setter(MarginProperty, new Thickness(6, 2, 6, 2)));

        return new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding(path),
            Width = new DataGridLength(width),
            ElementStyle = style,
        };
    }
}

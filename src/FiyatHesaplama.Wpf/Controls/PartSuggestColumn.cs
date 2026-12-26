using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FiyatHesaplama.Wpf.Controls;

/// <summary>
/// Düzenleme şablonunda <see cref="PartSuggestBox"/> olan sütun. DataGridTemplateColumn'un eksiklerini kapatır:
/// hücrede yazmaya başlamak düzenlemeyi açar ve basılan harf kaybolmaz (metin sütunu gibi); onayda değer yazılır,
/// Esc ile iptalde eski değer geri gelir.
/// </summary>
public sealed class PartSuggestColumn : DataGridTemplateColumn
{
    /// <summary>
    /// Şablon sütunu yazmaya tepki vermez (DataGridColumn.OnInput dışarıya kapalı). Hücreye gelen harf burada düzenlemeyi
    /// başlatır, metin sütunu gibi; harf PrepareCellForEdit'e gider. Düzenlemedeki kutu harfi kendisi işler, buraya gelmez.
    /// </summary>
    static PartSuggestColumn() =>
        EventManager.RegisterClassHandler(typeof(DataGridCell), UIElement.TextInputEvent, new TextCompositionEventHandler(OnCellTextInput));

    private static void OnCellTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not DataGridCell { Column: PartSuggestColumn, IsEditing: false, IsReadOnly: false } cell
            || e.Text is not { Length: > 0 } text || char.IsControl(text[0])) return;
        if (FindGrid(cell) is { } grid && grid.BeginEdit(e)) e.Handled = true;
    }

    private static DataGrid? FindGrid(DependencyObject? node)
    {
        while (node is not null and not DataGrid) node = VisualTreeHelper.GetParent(node);
        return node as DataGrid;
    }

    protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs editingEventArgs)
    {
        var result = base.PrepareCellForEdit(editingElement, editingEventArgs);
        var typed = (editingEventArgs as TextCompositionEventArgs)?.Text;
        if (Find(editingElement) is { } box) box.BeginEdit(typed);
        else editingElement.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Find(editingElement)?.BeginEdit(typed));
        return result;
    }

    protected override bool CommitCellEdit(FrameworkElement editingElement)
    {
        Find(editingElement)?.Commit();
        return base.CommitCellEdit(editingElement);
    }

    protected override void CancelCellEdit(FrameworkElement editingElement, object uneditedValue)
    {
        Find(editingElement)?.Revert();
        base.CancelCellEdit(editingElement, uneditedValue);
    }

    private static PartSuggestBox? Find(DependencyObject? node)
    {
        if (node is null) return null;
        if (node is PartSuggestBox box) return box;
        (node as FrameworkElement)?.ApplyTemplate();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Find(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }
}

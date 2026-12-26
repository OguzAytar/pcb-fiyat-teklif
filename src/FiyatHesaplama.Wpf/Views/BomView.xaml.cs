using System.Windows.Controls;
using System.Windows.Threading;
using FiyatHesaplama.ViewModels.Bom;

namespace FiyatHesaplama.Wpf.Views;

public partial class BomView : UserControl
{
    public BomView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is BomPageViewModel old) old.LineAdded -= OnLineAdded;
            if (e.NewValue is BomPageViewModel page) page.LineAdded += OnLineAdded;
        };
    }

    /// <summary>"Satır ekle": yeni satırın Value hücresi düzenlemeye açılır, boş hücrede parça listesi hemen çıkar.</summary>
    private void OnLineAdded(object? sender, BomLineViewModel line) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!LinesGrid.Items.Contains(line)) return;
            LinesGrid.ScrollIntoView(line, ValueColumn);
            LinesGrid.CurrentCell = new DataGridCellInfo(line, ValueColumn);
            LinesGrid.Focus();
            LinesGrid.BeginEdit();
        });
}

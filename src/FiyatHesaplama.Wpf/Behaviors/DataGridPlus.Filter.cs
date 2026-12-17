using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.Wpf.Behaviors;

// Sütun filtresi penceresi: başlıktaki huniye basınca açılır (Excel'deki değer listesi gibi).
public static partial class DataGridPlus
{
    /// <summary>Filtre listesindeki bir değer.</summary>
    public sealed class FilterOption(string value, int count, bool isChecked) : INotifyPropertyChanged
    {
        private bool _isChecked = isChecked;

        public string Value => value;

        public string Label => value.Length == 0 ? "(boş)" : value;

        public string CountText => $"  ({count})";

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static void ShowFilter(DataGrid grid, DataGridColumn column, FrameworkElement anchor)
    {
        var view = View(grid);
        if (ColumnValue.From(column) is not { } value || StateOf(view) is not { } state || view is null) return;

        // Değerler: diğer sütunların filtresinden geçen satırlardan (bu sütunun kendi filtresi yok sayılır).
        var counts = new Dictionary<string, int>();
        foreach (var item in view.SourceCollection)
        {
            if (item is null || !state.Matches(item, value.Path)) continue;
            var text = value.Display(item);
            counts[text] = counts.GetValueOrDefault(text) + 1;
        }
        var current = state.Filters.GetValueOrDefault(value.Path)?.Allowed;
        var options = counts.Keys.OrderBy(k => k, TableValueComparer.Instance)
            .Select(k => new FilterOption(k, counts[k], current?.Contains(k) ?? true)).ToList();
        var optionsView = new ListCollectionView(options);

        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };

        var search = new TextBox { Margin = new Thickness(0, 0, 0, 6), MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
        AutomationProperties.SetName(search, "Değerlerde ara");
        search.ToolTip = "Listeyi daraltmak için yazın. Tamam, listede görünen işaretli değerleri uygular.";

        var all = new CheckBox
        {
            Content = "(Tümünü seç)",
            IsThreeState = false,
            Margin = new Thickness(3, 2, 2, 4),
            FontWeight = FontWeights.SemiBold,
            Style = Application.Current.TryFindResource("TableCheckBox") as Style,
        };
        var list = new ListBox
        {
            ItemsSource = optionsView,
            ItemTemplate = Application.Current.TryFindResource("TableFilterOptionTemplate") as DataTemplate,
            Style = Application.Current.TryFindResource("TableFilterList") as Style,
            Height = Math.Clamp(options.Count * 22 + 6, 60, 264),
        };
        AutomationProperties.SetName(list, "Değerler");

        var updating = false;
        void RefreshAll()
        {
            var visible = optionsView.Cast<FilterOption>().ToList();
            var checkedCount = visible.Count(o => o.IsChecked);
            updating = true;
            all.IsChecked = checkedCount == 0 ? false : checkedCount == visible.Count ? true : null;
            updating = false;
        }
        foreach (var option in options)
            option.PropertyChanged += (_, _) =>
            {
                if (!updating) RefreshAll();
            };
        all.Click += (_, _) =>
        {
            // Üç durumlu görünüm yalnızca gösterge: tıklama hepsini seçer ya da hepsini bırakır.
            var check = all.IsChecked != false;
            updating = true;
            foreach (FilterOption option in optionsView) option.IsChecked = check;
            updating = false;
            RefreshAll();
        };
        search.TextChanged += (_, _) =>
        {
            var text = search.Text.Trim();
            optionsView.Filter = text.Length == 0
                ? null
                : o => Culture.CompareInfo.IndexOf(((FilterOption)o).Label, text, CompareOptions.IgnoreCase) >= 0;
            RefreshAll();
        };
        RefreshAll();
        search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Apply();
            e.Handled = true;
        };

        void Apply()
        {
            var visible = optionsView.Cast<FilterOption>().ToList();
            var allowed = visible.Where(o => o.IsChecked).Select(o => o.Value).ToHashSet();
            if (allowed.Count == 0) return;   // hiçbir satır kalmaz: anlamlı değil
            if (search.Text.Trim().Length == 0 && allowed.Count == options.Count) state.Filters.Remove(value.Path);
            else state.Filters[value.Path] = new ColumnFilter(value, HeaderText(column), allowed);
            popup.IsOpen = false;
            ApplyFilter(grid);
        }

        var ok = new Button { Content = "Tamam", IsDefault = true, MinWidth = 76, Padding = new Thickness(10, 3, 10, 3) };
        ok.Click += (_, _) => Apply();
        var clear = new Button { Content = "Filtreyi kaldır", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsEnabled = current is not null };
        clear.Click += (_, _) =>
        {
            state.Filters.Remove(value.Path);
            popup.IsOpen = false;
            ApplyFilter(grid);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(clear);

        var panel = new DockPanel();
        void Place(UIElement element, Dock dock)
        {
            DockPanel.SetDock(element, dock);
            panel.Children.Add(element);
        }

        var title = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
        title.Inlines.Add(new Run(HeaderText(column)));
        title.Inlines.Add(new Run($"  ·  {options.Count} değer") { FontWeight = FontWeights.Normal, Foreground = Brushes.Gray });
        Place(title, Dock.Top);

        if (grid.CanUserSortColumns && column.CanUserSort && !string.IsNullOrEmpty(column.SortMemberPath) && view is ListCollectionView)
        {
            var sorts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            Button SortButton(string text, ListSortDirection direction, Thickness margin)
            {
                var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = margin };
                button.Click += (_, _) =>
                {
                    popup.IsOpen = false;
                    SortBy(grid, column, direction, append: false);
                };
                return button;
            }
            sorts.Children.Add(SortButton("↑ Artan sırala", ListSortDirection.Ascending, default));
            sorts.Children.Add(SortButton("↓ Azalan sırala", ListSortDirection.Descending, new Thickness(6, 0, 0, 0)));
            Place(sorts, Dock.Top);
        }
        Place(search, Dock.Top);
        Place(all, Dock.Top);
        Place(buttons, Dock.Bottom);
        panel.Children.Add(list);

        var frame = new Border
        {
            Width = 290,
            Margin = new Thickness(10, 2, 10, 12),   // gölge payı
            Padding = new Thickness(10),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xCE, 0xD6)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.22 },
            Child = panel,
        };
        // Açılır pencere özellikleri bağlandığı başlıktan devralır (kalın yazı dahil): tablonun yazı tipine çek.
        TextElement.SetFontFamily(frame, grid.FontFamily);
        TextElement.SetFontSize(frame, grid.FontSize);
        TextElement.SetFontWeight(frame, FontWeights.Normal);
        TextElement.SetForeground(frame, Brushes.Black);
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            popup.IsOpen = false;
            e.Handled = true;
        };

        popup.Child = frame;
        popup.Opened += (_, _) => popup.Dispatcher.BeginInvoke(() =>
        {
            search.Focus();
            Keyboard.Focus(search);
        }, DispatcherPriority.Input);
        popup.IsOpen = true;
    }
}

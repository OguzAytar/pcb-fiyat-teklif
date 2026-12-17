using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.Wpf.Behaviors;

/// <summary>
/// Uygulamadaki bütün tablolara ortak "gelişmiş tablo" davranışı. Görünümlerde tek satır yazmak gerekmez:
/// Themes/Tables.xaml'deki örtük DataGrid stili <see cref="IsEnabledProperty"/>'yi açar.
/// <list type="bullet">
/// <item><b>Sütun filtresi:</b> başlıktaki huni → değer listesi (Excel'deki gibi). Birden çok sütun birlikte süzülür.</item>
/// <item><b>Arama:</b> Ctrl+F → yazılan metni herhangi bir sütununda içeren satırlar.</item>
/// <item><b>Akıllı sıralama:</b> "1.234,56", "%80,0", "13.12.2026", "10K" metinleri değerine göre sıralanır;
/// Shift+tık ikinci ölçüt ekler, Ctrl+tık sıralamayı kaldırır.</item>
/// <item><b>Başlık menüsü (sağ tık):</b> sırala, grupla, filtrele, sığdır, gizle/göster, sabitle, düzeni sıfırla.</item>
/// <item><b>Hücre menüsü (sağ tık):</b> hücreyi/satırı/tabloyu kopyala, bu değere göre filtrele.</item>
/// <item><b>Düzen kaydı:</b> sütun genişliği, sırası, gizliliği ve sabit sütun sayısı kalıcıdır (<see cref="TableLayoutStore"/>).</item>
/// <item><b>Tekerlek:</b> tablo sonuna gelince sayfa kaymaya devam eder; Shift+tekerlek yatay kaydırır.</item>
/// </list>
/// Filtre, arama, sıralama ve gruplama durumu tabloda değil verinin görünümünde (<see cref="ICollectionView"/>) yaşar:
/// sekme değişip tablo yeniden kurulduğunda kaybolmaz, veri kaynağı değişince (başka ürün, başka parça) sıfırlanır.
/// </summary>
public static partial class DataGridPlus
{
    private static readonly CultureInfo Culture = TrFormat.Culture;

    // ------------------------------------------------------------------ eklenmiş özellikler

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DataGridPlus), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    /// <summary>Arama şeridi açık mı (Ctrl+F).</summary>
    public static readonly DependencyProperty IsSearchVisibleProperty = DependencyProperty.RegisterAttached(
        "IsSearchVisible", typeof(bool), typeof(DataGridPlus), new PropertyMetadata(false));

    public static bool GetIsSearchVisible(DependencyObject d) => (bool)d.GetValue(IsSearchVisibleProperty);

    public static void SetIsSearchVisible(DependencyObject d, bool value) => d.SetValue(IsSearchVisibleProperty, value);

    public static readonly DependencyProperty SearchTextProperty = DependencyProperty.RegisterAttached(
        "SearchText", typeof(string), typeof(DataGridPlus),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSearchTextChanged));

    public static string GetSearchText(DependencyObject d) => (string)d.GetValue(SearchTextProperty);

    public static void SetSearchText(DependencyObject d, string value) => d.SetValue(SearchTextProperty, value);

    /// <summary>Filtre şeridindeki metin: "34 / 121 satır · Filtre: Kılıf".</summary>
    public static readonly DependencyProperty StatusTextProperty = DependencyProperty.RegisterAttached(
        "StatusText", typeof(string), typeof(DataGridPlus), new PropertyMetadata(""));

    public static string GetStatusText(DependencyObject d) => (string)d.GetValue(StatusTextProperty);

    public static void SetStatusText(DependencyObject d, string value) => d.SetValue(StatusTextProperty, value);

    public static readonly DependencyProperty HasActiveFilterProperty = DependencyProperty.RegisterAttached(
        "HasActiveFilter", typeof(bool), typeof(DataGridPlus), new PropertyMetadata(false));

    public static bool GetHasActiveFilter(DependencyObject d) => (bool)d.GetValue(HasActiveFilterProperty);

    public static void SetHasActiveFilter(DependencyObject d, bool value) => d.SetValue(HasActiveFilterProperty, value);

    /// <summary>Sütunda (DataGridColumn) filtre var: başlıktaki huni mavi ve sürekli görünür.</summary>
    public static readonly DependencyProperty IsFilteredProperty = DependencyProperty.RegisterAttached(
        "IsFiltered", typeof(bool), typeof(DataGridPlus), new PropertyMetadata(false));

    public static bool GetIsFiltered(DependencyObject d) => (bool)d.GetValue(IsFilteredProperty);

    public static void SetIsFiltered(DependencyObject d, bool value) => d.SetValue(IsFilteredProperty, value);

    /// <summary>Sütunun (DataGridColumn) satırdan okunabilen bir değeri var: filtrelenebilir.</summary>
    public static readonly DependencyProperty CanFilterProperty = DependencyProperty.RegisterAttached(
        "CanFilter", typeof(bool), typeof(DataGridPlus), new PropertyMetadata(false));

    public static bool GetCanFilter(DependencyObject d) => (bool)d.GetValue(CanFilterProperty);

    public static void SetCanFilter(DependencyObject d, bool value) => d.SetValue(CanFilterProperty, value);

    // ------------------------------------------------------------------ komutlar (şablondaki düğmeler)

    public static readonly RoutedCommand ShowFilterCommand = new(nameof(ShowFilterCommand), typeof(DataGridPlus));
    public static readonly RoutedCommand ClearFiltersCommand = new(nameof(ClearFiltersCommand), typeof(DataGridPlus));
    public static readonly RoutedCommand CloseSearchCommand = new(nameof(CloseSearchCommand), typeof(DataGridPlus));

    /// <summary>Uygulama açılışında bir kez çağrılır (App.OnStartup).</summary>
    public static void Register()
    {
        CommandManager.RegisterClassCommandBinding(typeof(DataGrid), new CommandBinding(ShowFilterCommand, (sender, e) =>
        {
            if (sender is DataGrid grid && e.Parameter is DataGridColumnHeader { Column: { } column } header) ShowFilter(grid, column, header);
        }));
        CommandManager.RegisterClassCommandBinding(typeof(DataGrid), new CommandBinding(ClearFiltersCommand, (sender, _) =>
        {
            if (sender is DataGrid grid) ClearFilters(grid);
        }));
        CommandManager.RegisterClassCommandBinding(typeof(DataGrid), new CommandBinding(CloseSearchCommand, (sender, _) =>
        {
            if (sender is DataGrid grid) CloseSearch(grid);
        }));

        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown));
        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));
        EventManager.RegisterClassHandler(typeof(DataGridColumnHeader), FrameworkElement.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(OnHeaderContextMenu));
        EventManager.RegisterClassHandler(typeof(DataGridCell), FrameworkElement.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(OnCellContextMenu));
    }

    // ------------------------------------------------------------------ tablo başına durum

    private sealed record ColumnOriginal(DataGridColumn Column, DataGridLength Width, double MinWidth, int Index, Visibility Visibility);

    private sealed class GridState
    {
        public bool Prepared;
        public bool Syncing;
        public bool SyncQueued;
        public string? LayoutKey;
        public List<ColumnOriginal> Originals = [];
        public int OriginalFrozen;
    }

    private static readonly ConditionalWeakTable<DataGrid, GridState> Grids = new();

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || e.NewValue is not true || Grids.TryGetValue(grid, out _)) return;
        Grids.Add(grid, new GridState());

        grid.Sorting += OnSorting;
        grid.ColumnReordered += (_, _) => NotifyLayoutChanged(grid);
        grid.Loaded += (_, _) =>
        {
            PrepareColumns(grid, persist: false);   // sütunları sonradan kurulan tablo (Karşılaştırma)
            Sync(grid);
        };
        // Satır eklenip çıkınca ya da veri kaynağı değişince: başlık göstergeleri ve "34 / 121 satır" yenilenir.
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => QueueSync(grid);

        if (grid.IsInitialized) Setup(grid);
        else grid.Initialized += (_, _) => Setup(grid);
    }

    private static void Setup(DataGrid grid) => PrepareColumns(grid, persist: true);

    /// <summary>
    /// Grup başlığı stili yalnızca gruplama etkinken tabloda durur. Baştan eklenirse WPF, liste BOŞKEN satır panelini
    /// GroupStyle'dan alır (DataGridRowsPresenter yerine düz panel): tablo görünür genişliğini bulamaz ve "*" sütunlar
    /// en dar hâlinde kalır.
    /// </summary>
    private static void EnsureGroupStyle(DataGrid grid, bool grouped)
    {
        if (Application.Current?.TryFindResource("TableGroupStyle") is not GroupStyle style) return;
        var present = grid.GroupStyle.Contains(style);
        if (grouped && !present) grid.GroupStyle.Add(style);
        else if (!grouped && present) grid.GroupStyle.Remove(style);
    }

    /// <summary>
    /// Sütunların XAML'deki hâlini saklar (düzeni sıfırlamak için) ve kayıtlı kullanıcı düzenini uygular.
    /// İlk ölçümden önce çalışır: tablo doğrudan kullanıcının bıraktığı genişliklerle açılır.
    /// </summary>
    private static void PrepareColumns(DataGrid grid, bool persist)
    {
        if (!Grids.TryGetValue(grid, out var state) || state.Prepared || grid.Columns.Count == 0) return;
        state.Prepared = true;
        state.OriginalFrozen = grid.FrozenColumnCount;
        state.Originals = [.. grid.Columns.Select((c, i) => new ColumnOriginal(c, c.Width, c.MinWidth, c.DisplayIndex >= 0 ? c.DisplayIndex : i, c.Visibility))];
        // Sütunları koddan, veriye göre kurulan tablonun başlıkları değişkendir: düzeni kaydedilmez.
        state.LayoutKey = persist ? LayoutKey(grid) : null;
        if (state.LayoutKey is not null && TableLayoutStore.Get(state.LayoutKey) is { } layout) ApplyLayout(grid, layout);
    }

    private static GridState? State(DataGrid grid) => Grids.TryGetValue(grid, out var state) ? state : null;

    // ------------------------------------------------------------------ görünüm başına durum (filtre + arama)

    /// <summary>Sütunun satırdan okunan değeri: bağlama yolu + dönüştürücü + biçim. Ekranda olmayan satırlar için de çalışır.</summary>
    internal sealed class ColumnValue(string path, IValueConverter? converter, object? parameter, string? format)
    {
        public string Path => path;

        public object? Raw(object item) => ValuePath.Get(item, path);

        /// <summary>Hücrede görünen metin (filtre listesi, arama ve kopyalama bunu kullanır).</summary>
        public string Display(object item)
        {
            var value = Raw(item);
            if (converter is not null)
            {
                try
                {
                    value = converter.Convert(value, typeof(string), parameter, Culture);
                }
                catch (Exception ex) when (ex is InvalidCastException or FormatException or NotSupportedException or ArgumentException)
                {
                    value = null;
                }
                if (ReferenceEquals(value, DependencyProperty.UnsetValue) || ReferenceEquals(value, Binding.DoNothing)) value = null;
            }
            return value switch
            {
                null => "",
                string s => s,
                bool flag => flag ? "Evet" : "Hayır",
                IFormattable formattable when !string.IsNullOrEmpty(format) =>
                    format.Contains('{') ? string.Format(Culture, format, formattable) : formattable.ToString(format, Culture),
                IFormattable formattable => formattable.ToString(null, Culture),
                _ => value.ToString() ?? "",
            };
        }

        /// <summary>
        /// Öncelik: panoya kopyalama bağlaması (şablon sütunlarda görünen metni vermek için XAML'de yazılır;
        /// metin sütunlarında zaten hücre bağlamasıdır) → sıralama yolu. İkisi de yoksa sütun düğme sütunudur.
        /// </summary>
        public static ColumnValue? From(DataGridColumn column)
        {
            var binding = column.ClipboardContentBinding as Binding ?? (column as DataGridBoundColumn)?.Binding as Binding;
            if (binding is { Source: null, RelativeSource: null, ElementName: null, Path.Path: { Length: > 0 } path })
                return new ColumnValue(path, binding.Converter, binding.ConverterParameter, binding.StringFormat);
            return string.IsNullOrEmpty(column.SortMemberPath) ? null : new ColumnValue(column.SortMemberPath, null, null, null);
        }
    }

    private sealed record ColumnFilter(ColumnValue Column, string Caption, HashSet<string> Allowed);

    private sealed class ViewState
    {
        public readonly Dictionary<string, ColumnFilter> Filters = [];
        public string Search = "";
        public ColumnValue[] SearchColumns = [];
        public readonly Predicate<object> Predicate;

        public ViewState() => Predicate = item => Matches(item);

        public bool IsActive => Filters.Count > 0 || Search.Length > 0;

        /// <param name="exceptPath">Bu sütunun filtresi yok sayılır: filtre penceresi kendi sütununun bütün değerlerini listeler.</param>
        public bool Matches(object item, string? exceptPath = null)
        {
            if (ReferenceEquals(item, CollectionView.NewItemPlaceholder)) return true;
            foreach (var filter in Filters.Values)
                if (filter.Column.Path != exceptPath && !filter.Allowed.Contains(filter.Column.Display(item))) return false;
            if (Search.Length == 0) return true;
            foreach (var column in SearchColumns)
                if (Culture.CompareInfo.IndexOf(column.Display(item), Search, CompareOptions.IgnoreCase) >= 0) return true;
            return false;
        }
    }

    private static readonly ConditionalWeakTable<ICollectionView, ViewState> Views = new();

    private static ICollectionView? View(DataGrid grid) =>
        grid.ItemsSource is null ? null : CollectionViewSource.GetDefaultView(grid.ItemsSource);

    private static ViewState? StateOf(ICollectionView? view) => view is null ? null : Views.GetValue(view, _ => new ViewState());

    /// <summary>Düzenleme yarıdayken görünüm filtre/sıralama değişikliğini reddeder: önce satırı kaydet.</summary>
    private static void CommitEdits(DataGrid grid, ICollectionView view)
    {
        if (view is IEditableCollectionView { IsAddingNew: false, IsEditingItem: false }) return;
        grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
    }

    /// <summary>Filtre ve arama durumunu görünüme uygular.</summary>
    private static void ApplyFilter(DataGrid grid)
    {
        var view = View(grid);
        if (StateOf(view) is not { } state || view is not { CanFilter: true }) return;
        state.SearchColumns = [.. grid.Columns.Where(c => c.Visibility == Visibility.Visible).Select(ColumnValue.From).OfType<ColumnValue>()];
        CommitEdits(grid, view);
        try
        {
            if (!state.IsActive)
            {
                if (view.Filter == state.Predicate) view.Filter = null;
            }
            else if (view.Filter == state.Predicate) view.Refresh();
            else view.Filter = state.Predicate;
        }
        catch (InvalidOperationException)
        {
            // Düzenleme kapatılamadı (ör. geçersiz hücre): filtre bir sonraki değişiklikte uygulanır.
        }
        Sync(grid);
    }

    private static void ClearFilters(DataGrid grid)
    {
        if (StateOf(View(grid)) is not { } state) return;
        state.Filters.Clear();
        state.Search = "";
        SetIsSearchVisible(grid, false);
        ApplyFilter(grid);
    }

    // ------------------------------------------------------------------ ekranı duruma eşitle

    private static void QueueSync(DataGrid grid)
    {
        if (State(grid) is not { SyncQueued: false } state) return;
        state.SyncQueued = true;
        grid.Dispatcher.BeginInvoke(() =>
        {
            state.SyncQueued = false;
            Sync(grid);
        }, DispatcherPriority.Background);
    }

    /// <summary>Başlıktaki huni ve sıralama oklarını, arama kutusunu ve filtre şeridini görünümün durumuna eşitler.</summary>
    private static void Sync(DataGrid grid)
    {
        if (State(grid) is not { } gridState) return;
        var view = View(grid);
        var state = StateOf(view);
        EnsureGroupStyle(grid, view?.GroupDescriptions?.OfType<ColumnGroupDescription>().Any() == true);

        foreach (var column in grid.Columns)
        {
            var value = ColumnValue.From(column);
            SetCanFilter(column, value is not null);
            SetIsFiltered(column, value is not null && state?.Filters.ContainsKey(value.Path) == true);
        }

        // Sıralama bu sınıfta (ListCollectionView.CustomSort): tablo yeniden kurulunca oklar görünümden geri okunur.
        if (view is ListCollectionView list)
        {
            var sort = list.CustomSort as TableSort;
            foreach (var column in grid.Columns)
            {
                var key = sort?.Keys.FirstOrDefault(k => k.Path == column.SortMemberPath);
                var direction = string.IsNullOrEmpty(column.SortMemberPath) ? null : key?.Direction;
                if (column.SortDirection != direction) column.SortDirection = direction;
            }
        }

        gridState.Syncing = true;
        try
        {
            var search = state?.Search ?? "";
            if (GetSearchText(grid) != search) SetSearchText(grid, search);
            if (search.Length > 0) SetIsSearchVisible(grid, true);
        }
        finally
        {
            gridState.Syncing = false;
        }

        var active = state is { IsActive: true };
        SetHasActiveFilter(grid, active);
        SetStatusText(grid, active ? StatusText(grid, view!, state!) : "");
    }

    private static string StatusText(DataGrid grid, ICollectionView view, ViewState state)
    {
        var shown = grid.Items.Cast<object>().Count(item => !ReferenceEquals(item, CollectionView.NewItemPlaceholder));
        var total = view.SourceCollection is ICollection collection ? collection.Count : view.SourceCollection.Cast<object>().Count();
        var text = $"{shown} / {total} satır";
        if (state.Filters.Count > 0) text += " · Filtre: " + string.Join(", ", state.Filters.Values.Select(f => f.Caption));
        if (state.Search.Length > 0) text += $" · Arama: “{state.Search}”";
        return text;
    }

    // ------------------------------------------------------------------ arama (Ctrl+F)

    private static void OnSearchTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || State(grid) is not { Syncing: false } || StateOf(View(grid)) is not { } state) return;
        var text = ((string?)e.NewValue ?? "").Trim();
        if (state.Search == text) return;
        state.Search = text;
        ApplyFilter(grid);
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid || State(grid) is null) return;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OpenSearch(grid);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.OriginalSource is TextBox { Name: "PART_SearchBox" })
        {
            CloseSearch(grid);
            e.Handled = true;
        }
    }

    private static void OpenSearch(DataGrid grid)
    {
        SetIsSearchVisible(grid, true);
        grid.Dispatcher.BeginInvoke(() =>
        {
            if (grid.Template?.FindName("PART_SearchBox", grid) is not TextBox box) return;
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Input);
    }

    private static void CloseSearch(DataGrid grid)
    {
        SetIsSearchVisible(grid, false);
        if (StateOf(View(grid)) is { Search.Length: > 0 } state)
        {
            state.Search = "";
            ApplyFilter(grid);
        }
        grid.Focus();
    }

    // ------------------------------------------------------------------ sıralama

    internal sealed record SortKey(string Path, ListSortDirection Direction);

    /// <summary>Görünümün sıralayıcısı: önce grup (varsa), sonra seçilen sütunlar; değerler <see cref="TableValueComparer"/> ile.</summary>
    /// <remarks>
    /// Eşit değerli satırlar kaynaktaki sıralarını korur (kararlı sıralama): görünümün kendi sıralaması kararsızdır,
    /// tek değerli bir sütuna (ör. hepsi işaretsiz) tıklamak satırları karıştırırdı.
    /// </remarks>
    internal sealed class TableSort(ColumnValue? group, IReadOnlyList<SortKey> keys, IEnumerable source) : IComparer
    {
        private Dictionary<object, int>? _order;

        public IReadOnlyList<SortKey> Keys => keys;

        private int Order(object item)
        {
            if (_order is not null && _order.TryGetValue(item, out var index)) return index;
            // Sonradan eklenen satır: sıra tablosunu yenile.
            _order = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            var i = 0;
            foreach (var entry in source)
                if (entry is not null) _order.TryAdd(entry, i++);
            return _order.TryGetValue(item, out index) ? index : int.MaxValue;
        }

        public int Compare(object? x, object? y)
        {
            var result = CompareValues(x, y);
            return result != 0 || x is null || y is null ? result : Order(x).CompareTo(Order(y));
        }

        private int CompareValues(object? x, object? y)
        {
            if (x is null || y is null) return x is null ? (y is null ? 0 : -1) : 1;
            if (group is not null)
            {
                var byGroup = TableValueComparer.Instance.Compare(group.Display(x), group.Display(y));
                if (byGroup != 0) return byGroup;
            }
            foreach (var key in keys)
            {
                var result = TableValueComparer.Instance.Compare(ValuePath.Get(x, key.Path), ValuePath.Get(y, key.Path));
                if (result != 0) return key.Direction == ListSortDirection.Ascending ? result : -result;
            }
            return 0;
        }
    }

    private static void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        var grid = (DataGrid)sender;
        // Liste görünümü değilse (nadir) WPF'in kendi sıralaması çalışır.
        if (View(grid) is not ListCollectionView || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SetSort(grid, [.. SortKeys(grid).Where(k => k.Path != e.Column.SortMemberPath)]);
            return;
        }
        var direction = e.Column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        SortBy(grid, e.Column, direction, append: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    private static IReadOnlyList<SortKey> SortKeys(DataGrid grid) =>
        (View(grid) as ListCollectionView)?.CustomSort is TableSort sort ? sort.Keys : [];

    private static void SortBy(DataGrid grid, DataGridColumn column, ListSortDirection direction, bool append)
    {
        var key = new SortKey(column.SortMemberPath, direction);
        SetSort(grid, append ? [.. SortKeys(grid).Where(k => k.Path != key.Path), key] : [key]);
    }

    private static void SetSort(DataGrid grid, IReadOnlyList<SortKey> keys)
    {
        if (View(grid) is not ListCollectionView view) return;
        var group = view.GroupDescriptions.OfType<ColumnGroupDescription>().FirstOrDefault()?.Column;
        CommitEdits(grid, view);
        try
        {
            view.CustomSort = keys.Count == 0 && group is null ? null : new TableSort(group, keys, view.SourceCollection);
        }
        catch (InvalidOperationException)
        {
        }
        Sync(grid);
    }

    // ------------------------------------------------------------------ gruplama

    /// <summary>Sütunun görünen metnine göre grup: "Kılıf: R_0805".</summary>
    private sealed class ColumnGroupDescription(ColumnValue column, string caption) : GroupDescription
    {
        public ColumnValue Column => column;

        public override object GroupNameFromItem(object item, int level, CultureInfo culture)
        {
            var text = column.Display(item);
            return $"{caption}: {(text.Length == 0 ? "(boş)" : text)}";
        }
    }

    private static void GroupBy(DataGrid grid, DataGridColumn? column)
    {
        if (View(grid) is not ListCollectionView { CanGroup: true } view) return;
        CommitEdits(grid, view);
        if (column is not null) EnsureGroupStyle(grid, grouped: true);
        try
        {
            using (view.DeferRefresh())
            {
                view.GroupDescriptions.Clear();
                if (column is not null && ColumnValue.From(column) is { } value)
                    view.GroupDescriptions.Add(new ColumnGroupDescription(value, HeaderText(column)));
            }
        }
        catch (InvalidOperationException)
        {
            return;
        }
        SetSort(grid, SortKeys(grid));   // grup sırası sıralayıcının ilk ölçütüdür
    }

    // ------------------------------------------------------------------ tekerlek

    /// <summary>
    /// Sayfa içindeki tablo tekerleği yutmasın: tablo kayamıyorsa (kısa ya da sona gelmiş) olay dıştaki sayfaya geçer.
    /// Shift+tekerlek tabloyu yatay kaydırır.
    /// </summary>
    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not DataGrid grid || grid.Template?.FindName("DG_ScrollViewer", grid) is not ScrollViewer inner) return;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            if (inner.ScrollableWidth <= 0) return;
            inner.ScrollToHorizontalOffset(inner.HorizontalOffset - e.Delta);
            e.Handled = true;
            return;
        }
        var atEdge = inner.ScrollableHeight <= 0
            || (e.Delta > 0 ? inner.VerticalOffset <= 0 : inner.VerticalOffset >= inner.ScrollableHeight);
        if (!atEdge || FindAncestor<ScrollViewer>(VisualTreeHelper.GetParent(grid)) is not { } outer) return;
        e.Handled = true;
        outer.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = grid });
    }

    // ------------------------------------------------------------------ yardımcılar

    internal static string HeaderText(DataGridColumn column) => column.Header switch
    {
        null => "",
        string s => s,
        TextBlock t => t.Text,
        var other => other.ToString() ?? "",
    };

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null and not T)
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }
}

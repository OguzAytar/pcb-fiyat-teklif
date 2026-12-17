using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace FiyatHesaplama.Wpf.Behaviors;

// Sağ tık menüleri (başlık + hücre), panoya kopyalama ve kalıcı sütun düzeni.
public static partial class DataGridPlus
{
    // ------------------------------------------------------------------ başlık menüsü

    private static void OnHeaderContextMenu(object sender, ContextMenuEventArgs e)
    {
        if (sender is not DataGridColumnHeader { Column: { } column } header || FindAncestor<DataGrid>(header) is not { } grid || State(grid) is null) return;
        var view = View(grid);
        var state = StateOf(view);
        var value = ColumnValue.From(column);
        var menu = new ContextMenu();

        var sortable = grid.CanUserSortColumns && column.CanUserSort && !string.IsNullOrEmpty(column.SortMemberPath) && view is ListCollectionView;
        if (sortable)
        {
            Add(menu, "Artan sırala", () => SortBy(grid, column, ListSortDirection.Ascending, append: false),
                isChecked: column.SortDirection == ListSortDirection.Ascending);
            Add(menu, "Azalan sırala", () => SortBy(grid, column, ListSortDirection.Descending, append: false),
                isChecked: column.SortDirection == ListSortDirection.Descending);
        }
        if (grid.CanUserSortColumns && SortKeys(grid).Count > 0) Add(menu, "Sıralamayı kaldır", () => SetSort(grid, []));

        // Gruplama satırların yerini değiştirir: sıralaması kapalı (sırası anlamlı) tablolarda sunulmaz.
        if (grid.CanUserSortColumns && view is ListCollectionView { CanGroup: true } list)
        {
            Separate(menu);
            if (value is not null) Add(menu, "Bu sütuna göre grupla", () => GroupBy(grid, column));
            if (list.GroupDescriptions.Count > 0) Add(menu, "Gruplamayı kaldır", () => GroupBy(grid, null));
        }

        Separate(menu);
        if (value is not null)
        {
            Add(menu, "Filtrele…", () => ShowFilter(grid, column, header));
            if (state?.Filters.ContainsKey(value.Path) == true)
                Add(menu, "Bu sütunun filtresini kaldır", () =>
                {
                    state.Filters.Remove(value.Path);
                    ApplyFilter(grid);
                });
        }
        if (state is { IsActive: true }) Add(menu, "Tüm filtreleri kaldır", () => ClearFilters(grid));
        Add(menu, "Tabloda ara…", () => OpenSearch(grid), gesture: "Ctrl+F");

        Separate(menu);
        if (column.CanUserResize && !column.Width.IsStar)
            Add(menu, "Sütunu sığdır", () => DataGridColumnSizing.AutoFit(grid, column));
        Add(menu, "Tüm sütunları sığdır", () =>
        {
            foreach (var c in grid.Columns.Where(c => c.Visibility == Visibility.Visible && c.CanUserResize)) DataGridColumnSizing.AutoFit(grid, c);
        });

        Separate(menu);
        var visibleCount = grid.Columns.Count(c => c.Visibility == Visibility.Visible);
        if (HeaderText(column).Length > 0 && visibleCount > 1)
            Add(menu, "Bu sütunu gizle", () => SetColumnVisible(grid, column, false));
        var chooser = new MenuItem { Header = "Sütunlar" };
        foreach (var c in grid.Columns.OrderBy(c => c.DisplayIndex))
        {
            var caption = HeaderText(c);
            if (caption.Length == 0) continue;   // başlıksız düğme sütunları gizlenemez
            var target = c;
            var visible = c.Visibility == Visibility.Visible;
            var item = new MenuItem { Header = caption, IsCheckable = true, IsChecked = visible, StaysOpenOnClick = true, IsEnabled = !visible || visibleCount > 1 };
            item.Click += (_, _) => SetColumnVisible(grid, target, item.IsChecked);
            chooser.Items.Add(item);
        }
        if (chooser.Items.Count > 0) menu.Items.Add(chooser);

        Add(menu, "Buraya kadar sabitle", () =>
        {
            grid.FrozenColumnCount = column.DisplayIndex + 1;
            NotifyLayoutChanged(grid);
        }, isChecked: grid.FrozenColumnCount == column.DisplayIndex + 1);
        if (grid.FrozenColumnCount > 0)
            Add(menu, "Sabitlemeyi kaldır", () =>
            {
                grid.FrozenColumnCount = 0;
                NotifyLayoutChanged(grid);
            });

        Separate(menu);
        Add(menu, "Düzeni sıfırla", () => ResetLayout(grid));

        Open(menu, header, e);
    }

    private static void SetColumnVisible(DataGrid grid, DataGridColumn column, bool visible)
    {
        if (!visible && grid.Columns.Count(c => c.Visibility == Visibility.Visible) <= 1) return;
        column.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        NotifyLayoutChanged(grid);
        // Gizlenen sütundaki filtre görünmez kalmasın.
        if (!visible && ColumnValue.From(column) is { } value && StateOf(View(grid)) is { } state && state.Filters.Remove(value.Path)) ApplyFilter(grid);
    }

    // ------------------------------------------------------------------ hücre menüsü

    private static void OnCellContextMenu(object sender, ContextMenuEventArgs e)
    {
        if (sender is not DataGridCell { Column: { } column } cell || FindAncestor<DataGrid>(cell) is not { } grid || State(grid) is null) return;
        var item = cell.DataContext;
        if (item is null || ReferenceEquals(item, CollectionView.NewItemPlaceholder)) return;
        var state = StateOf(View(grid));
        var value = ColumnValue.From(column);
        var menu = new ContextMenu();

        if (value is not null) Add(menu, "Hücreyi kopyala", () => Copy(value.Display(item)));
        Add(menu, "Satırı kopyala", () => Copy(RowText(grid, item)));
        Add(menu, "Tabloyu kopyala (başlıklarla)", () => Copy(TableText(grid)));

        Separate(menu);
        if (value is not null && state is not null)
        {
            var text = value.Display(item);
            Add(menu, $"Yalnızca “{Shorten(text.Length == 0 ? "(boş)" : text)}” olanlar", () =>
            {
                state.Filters[value.Path] = new ColumnFilter(value, HeaderText(column), [text]);
                ApplyFilter(grid);
            });
        }
        if (state is { IsActive: true }) Add(menu, "Tüm filtreleri kaldır", () => ClearFilters(grid));
        Add(menu, "Tabloda ara…", () => OpenSearch(grid), gesture: "Ctrl+F");

        Open(menu, cell, e);
    }

    private static string Shorten(string text) => text.Length <= 28 ? text : text[..27] + "…";

    // ------------------------------------------------------------------ kopyalama

    /// <summary>Görünen, değeri okunabilen sütunlar; ekrandaki sırayla.</summary>
    private static List<(string Caption, ColumnValue Value)> CopyColumns(DataGrid grid) =>
        [.. grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex)
            .Select(c => (HeaderText(c), ColumnValue.From(c))).Where(p => p.Item2 is not null).Select(p => (p.Item1, p.Item2!))];

    private static string RowText(DataGrid grid, object item) =>
        string.Join('\t', CopyColumns(grid).Select(c => Clean(c.Value.Display(item))));

    /// <summary>Tablonun o anki hâli (filtre ve sıralama uygulanmış): sekmeyle ayrılmış, Excel'e yapıştırılabilir.</summary>
    private static string TableText(DataGrid grid)
    {
        var columns = CopyColumns(grid);
        var text = new StringBuilder().AppendLine(string.Join('\t', columns.Select(c => Clean(c.Caption))));
        foreach (var item in grid.Items)
        {
            if (ReferenceEquals(item, CollectionView.NewItemPlaceholder)) continue;
            text.AppendLine(string.Join('\t', columns.Select(c => Clean(c.Value.Display(item)))));
        }
        return text.ToString();
    }

    private static string Clean(string text) => text.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' ');

    private static void Copy(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true);
        }
        catch (COMException)
        {
            // Pano başka bir uygulamada kilitli: sessizce geç, kullanıcı yeniden dener.
        }
    }

    // ------------------------------------------------------------------ menü yardımcıları

    private static void Add(ContextMenu menu, string header, Action action, bool isChecked = false, string? gesture = null)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked, InputGestureText = gesture ?? "" };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private static void Separate(ContextMenu menu)
    {
        if (menu.Items.Count > 0 && menu.Items[^1] is not Separator) menu.Items.Add(new Separator());
    }

    private static void Open(ContextMenu menu, FrameworkElement target, ContextMenuEventArgs e)
    {
        if (menu.Items.Count > 0 && menu.Items[^1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1);
        if (menu.Items.Count == 0) return;
        e.Handled = true;
        menu.PlacementTarget = target;
        // Klavyeden (Shift+F10) açıldıysa imleç konumu yoktur: öğenin altına.
        menu.Placement = e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ kalıcı düzen

    /// <summary>
    /// Tablonun kimliği: veri bağlaması + başlıklar. Aynı görünüm her kurulduğunda aynıdır; görünümlere ad vermek gerekmez.
    /// (string.GetHashCode süreçten sürece değişir: FNV-1a.)
    /// </summary>
    private static string LayoutKey(DataGrid grid)
    {
        var source = BindingOperations.GetBinding(grid, ItemsControl.ItemsSourceProperty)?.Path?.Path ?? "";
        var hash = 2166136261u;
        foreach (var ch in string.Join('|', grid.Columns.Select(HeaderText)))
            hash = (hash ^ ch) * 16777619u;
        return $"{source}#{hash:x8}";
    }

    private static string ColumnKey(DataGrid grid, DataGridColumn column)
    {
        var caption = HeaderText(column);
        return caption.Length > 0 ? caption : "#" + grid.Columns.IndexOf(column);
    }

    /// <summary>Kullanıcı düzeni değiştirdi (sürükleme, sığdırma, taşıma, gizleme, sabitleme): kaydet.</summary>
    public static void NotifyLayoutChanged(DataGrid grid)
    {
        if (State(grid) is not { LayoutKey: { } key }) return;
        TableLayoutStore.Set(key, new TableLayout
        {
            Frozen = grid.FrozenColumnCount,
            Columns = [.. grid.Columns.Select(c => new ColumnLayout
            {
                Key = ColumnKey(grid, c),
                // Boyutlandırılamayan sütunun (düğme sütunu) genişliği kullanıcının değil XAML'in: kaydedilmez.
                Width = c.Width.IsStar || !c.CanUserResize ? null : Math.Round(c.ActualWidth > 0 ? c.ActualWidth : c.Width.DisplayValue),
                Index = c.DisplayIndex,
                Visible = c.Visibility == Visibility.Visible,
            })],
        });
    }

    private static void ApplyLayout(DataGrid grid, TableLayout layout)
    {
        var saved = new Dictionary<string, ColumnLayout>();
        foreach (var column in layout.Columns) saved.TryAdd(column.Key, column);

        // Kayıtta olmayan (sonradan eklenen) sütun XAML'deki yerinde kalır.
        var order = grid.Columns
            .Select((c, i) => (Column: c, Saved: saved.GetValueOrDefault(ColumnKey(grid, c)), Xaml: i))
            .OrderBy(p => p.Saved?.Index ?? p.Xaml).ThenBy(p => p.Saved is null ? 0 : 1).ThenBy(p => p.Xaml)
            .ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var (column, layoutOf, _) = order[i];
            if (column.DisplayIndex != i) column.DisplayIndex = i;
            if (layoutOf is null) continue;
            column.Visibility = layoutOf.Visible ? Visibility.Visible : Visibility.Collapsed;
            if (layoutOf.Width is { } width and > 0 && !column.Width.IsStar && column.CanUserResize) DataGridColumnSizing.SetWidth(column, width);
        }
        if (grid.Columns.All(c => c.Visibility != Visibility.Visible)) grid.Columns[0].Visibility = Visibility.Visible;
        if (layout.Frozen is { } frozen and >= 0 && frozen <= grid.Columns.Count) grid.FrozenColumnCount = frozen;
    }

    private static void ResetLayout(DataGrid grid)
    {
        if (State(grid) is not { } state) return;
        if (state.LayoutKey is not null) TableLayoutStore.Remove(state.LayoutKey);
        foreach (var original in state.Originals.OrderBy(o => o.Index))
        {
            if (!grid.Columns.Contains(original.Column)) continue;
            original.Column.Visibility = original.Visibility;
            if (original.Index < grid.Columns.Count) original.Column.DisplayIndex = original.Index;
            DataGridColumnSizing.Restore(original.Column, original.Width, original.MinWidth);
        }
        grid.FrozenColumnCount = state.OriginalFrozen;
    }
}

using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace FiyatHesaplama.Wpf.Behaviors;

/// <summary>
/// Uygulamadaki bütün tablolar için sütun genişliği kuralları. Her görünümde tek tek yazmamak için sınıf düzeyinde
/// bağlanır; <see cref="Register"/> uygulama açılışında bir kez çağrılır.
/// <list type="bullet">
/// <item><b>Sıkışma yok:</b> tabloda "*" (kalan yeri dolduran) sütun varken sütunlar sığmazsa WPF diğer sütunları
/// MinWidth'e kadar daraltır ("Birim fiyat" → "Bi"). Bu yüzden her sütunun MinWidth'i amaçlanan genişliğine eşitlenir:
/// açılışta XAML'deki genişlik, sığdırınca ölçülen, elle sürükleyince bırakılan genişlik. Sığmayan tablo yatay kayar.</item>
/// <item><b>Başlık her zaman okunur:</b> hiçbir sütun başlık metninden (+ kenar boşluğu ve sıralama oku) dar olamaz.</item>
/// <item><b>Çift tık = sığdır:</b> başlığa ya da kenar tutamağına çift tıklama sütunu ekrandaki hücrelere göre ayarlar.
/// Çift tıklamanın ilk tıkı başlığı sıralar; o sıralama geri alınır.</item>
/// </list>
/// </summary>
public static class DataGridColumnSizing
{
    /// <summary>Sıralama oku ve sütun kenarı tutamağı için ayrılan pay (px).</summary>
    private const double SortGlyphReserve = 22;

    /// <summary>Hücre içeriği ile kenar arasında bırakılan pay (px).</summary>
    private const double CellReserve = 12;

    /// <summary>Sütunun başlığa göre en dar hâli; sürüklerken alt sınır budur.</summary>
    private static readonly ConditionalWeakTable<DataGridColumn, StrongBox<double>> HeaderMins = new();

    public static void Register()
    {
        // Başlık ilk boyutlandığında sütunu ayarla (sonradan görünür olan sütunlar ve sekmeler de kapsanır).
        // Loaded değil: WPF Loaded'ı yalnızca örnek düzeyinde dinleyicisi olan öğelere yayar, sınıf kancasına gelmez.
        EventManager.RegisterClassHandler(typeof(DataGridColumnHeader), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnHeaderSized));
        EventManager.RegisterClassHandler(typeof(DataGridColumnHeader), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnHeaderMouseDown));
        EventManager.RegisterClassHandler(typeof(Thumb), Control.MouseDoubleClickEvent, new MouseButtonEventHandler(OnGripperDoubleClick));
        EventManager.RegisterClassHandler(typeof(Thumb), Thumb.DragStartedEvent, new DragStartedEventHandler(OnGripperDragStarted));
        EventManager.RegisterClassHandler(typeof(Thumb), Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnGripperDragCompleted));
    }

    // ------------------------------------------------------------------ açılış: başlık + amaçlanan genişlik

    private static void OnHeaderSized(object sender, SizeChangedEventArgs e)
    {
        if (sender is not DataGridColumnHeader { Column: { } column } header || HeaderMins.TryGetValue(column, out _)) return;
        var headerMin = MeasureHeader(header, column);
        HeaderMins.Add(column, new StrongBox<double>(headerMin));
        if (!column.Width.IsAbsolute && !column.Width.IsStar)
        {
            // Auto / SizeToCells: genişliği hücreler belirler. Başlığa göre sabitlemek hücreyi keserdi
            // (başlıksız "Sil" sütunu 20 px'e kilitleniyordu); yalnızca başlık okunur kalsın.
            column.MinWidth = Math.Max(column.MinWidth, headerMin);
            return;
        }
        // Width.Value XAML'de yazılan genişliktir; sıkıştırma yalnızca görüntülenen değeri (DisplayValue) değiştirir.
        var intended = column.Width.IsAbsolute ? column.Width.Value : 0;
        Pin(column, Math.Max(headerMin, intended));
    }

    private static double MeasureHeader(DataGridColumnHeader header, DataGridColumn column)
    {
        var text = HeaderText(column.Header);
        if (string.IsNullOrWhiteSpace(text)) return column.MinWidth;
        var typeface = new Typeface(header.FontFamily, header.FontStyle, header.FontWeight, header.FontStretch);
        var width = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, header.FontSize,
            Brushes.Black, VisualTreeHelper.GetDpi(header).PixelsPerDip).WidthIncludingTrailingWhitespace;
        return Math.Max(column.MinWidth, Math.Ceiling(width + header.Padding.Left + header.Padding.Right + SortGlyphReserve));
    }

    private static string? HeaderText(object? header) => header switch
    {
        null => null,
        string s => s,
        TextBlock t => t.Text,
        ContentControl { Content: var c } => HeaderText(c),
        _ => header.ToString(),
    };

    /// <summary>Sütunu bu genişlikte sabitler: "*" sütunlu tabloda bile daralmaz. "*" sütunun kendisine dokunulmaz.</summary>
    private static void Pin(DataGridColumn column, double width)
    {
        if (column.Width.IsStar)
        {
            column.MinWidth = Math.Max(column.MinWidth, HeaderMin(column));
            return;
        }
        column.MinWidth = HeaderMin(column);    // önce alt sınırı indir: daraltmak da mümkün olsun
        column.Width = new DataGridLength(width);
        column.MinWidth = width;
    }

    /// <summary>Kayıtlı kullanıcı düzeninden gelen genişlik (DataGridPlus): sürüklenip bırakılmış gibi sabitlenir.</summary>
    public static void SetWidth(DataGridColumn column, double width) => Pin(column, Math.Max(HeaderMin(column), width));

    /// <summary>Sütunu XAML'deki genişliğine döndürür ("Düzeni sıfırla").</summary>
    public static void Restore(DataGridColumn column, DataGridLength width, double minWidth)
    {
        if (width.IsAbsolute)
        {
            Pin(column, Math.Max(HeaderMin(column), width.Value));
            return;
        }
        column.MinWidth = Math.Max(minWidth, HeaderMin(column));
        column.Width = width;
    }

    private static double HeaderMin(DataGridColumn column) =>
        HeaderMins.TryGetValue(column, out var box) ? box.Value : column.MinWidth;

    // ------------------------------------------------------------------ elle sürükleme

    private static void OnGripperDragStarted(object sender, DragStartedEventArgs e)
    {
        if (GripperColumn(sender) is { } column && !column.Width.IsStar) column.MinWidth = HeaderMin(column);
    }

    private static void OnGripperDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (GripperColumn(sender) is not { ActualWidth: > 0 } column) return;
        Pin(column, Math.Max(HeaderMin(column), column.ActualWidth));
        if (FindAncestor<DataGrid>(sender as DependencyObject) is { } grid) DataGridPlus.NotifyLayoutChanged(grid);
    }

    /// <summary>Kenar tutamağının boyutlandırdığı sütun: sol tutamak bir önceki görünen sütunun sağ kenarıdır.</summary>
    private static DataGridColumn? GripperColumn(object sender)
    {
        if (sender is not Thumb { TemplatedParent: DataGridColumnHeader { Column: { } column } header } thumb) return null;
        if (thumb.Name != "PART_LeftHeaderGripper") return column;
        if (FindAncestor<DataGrid>(header) is not { } grid) return null;
        for (var i = column.DisplayIndex - 1; i >= 0; i--)
            if (grid.ColumnFromDisplayIndex(i) is { Visibility: Visibility.Visible } previous) return previous;
        return null;
    }

    // ------------------------------------------------------------------ çift tık: sığdır

    private static void OnGripperDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GripperColumn(sender) is not { } column || FindAncestor<DataGrid>((Thumb)sender) is not { } grid) return;
        AutoFit(grid, column);
        e.Handled = true;
    }

    /// <summary>İlk tıkta sıralama durumu saklanır; ikinci tıkta sütun sığdırılır ve sıralama ilk tıktan önceki hâline döner.</summary>
    private static readonly ConditionalWeakTable<DataGrid, SortSnapshot> Snapshots = new();

    /// <remarks>Liste görünümlerinde sıralamayı DataGridPlus yapar (CustomSort); diğerlerinde WPF (SortDescriptions).</remarks>
    private sealed record SortSnapshot(SortDescription[] Descriptions, System.Collections.IComparer? Custom, (DataGridColumn Column, ListSortDirection? Direction)[] Columns)
    {
        private static ListCollectionView? ListView(DataGrid grid) =>
            grid.ItemsSource is null ? null : CollectionViewSource.GetDefaultView(grid.ItemsSource) as ListCollectionView;

        public static SortSnapshot Take(DataGrid grid) =>
            new([.. grid.Items.SortDescriptions], ListView(grid)?.CustomSort, [.. grid.Columns.Select(c => (c, c.SortDirection))]);

        public void Restore(DataGrid grid)
        {
            if (ListView(grid) is { } list)
            {
                try
                {
                    list.CustomSort = Custom;
                }
                catch (InvalidOperationException)
                {
                    // satır düzenleniyor: sıralama olduğu gibi kalır
                }
                foreach (var (column, direction) in Columns) column.SortDirection = direction;
                return;
            }
            using (grid.Items.DeferRefresh())
            {
                grid.Items.SortDescriptions.Clear();
                foreach (var d in Descriptions) grid.Items.SortDescriptions.Add(d);
            }
            foreach (var (column, direction) in Columns) column.SortDirection = direction;
        }
    }

    private static void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridColumnHeader { Column: { } column } header) return;
        if (FindAncestor<Thumb>(e.OriginalSource as DependencyObject) is not null) return;   // kenar tutamağı: kendi işleyicisi var
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null) return;  // başlıktaki filtre düğmesi
        if (FindAncestor<DataGrid>(header) is not { } grid) return;

        if (e.ClickCount == 1)
        {
            Snapshots.AddOrUpdate(grid, SortSnapshot.Take(grid));
            return;
        }
        if (e.ClickCount != 2) return;
        e.Handled = true;                                    // ikinci tık sıralamayı bir daha çevirmesin
        if (Snapshots.TryGetValue(grid, out var snapshot)) snapshot.Restore(grid);
        // Sıralama satırları yeniden oluşturur: hücreler ancak yeniden çizimden sonra ölçülebilir.
        if (column.CanUserResize)
            grid.Dispatcher.BeginInvoke(() => AutoFit(grid, column), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Sütunu ekranda oluşturulmuş hücrelerin içeriğine göre boyutlar; başlıktan dar olmaz. Ölçüm burada yapılır:
    /// <see cref="DataGridLength.Auto"/> hücreleri sonradan ölçtüğü için ilk anda yalnızca başlığı görür.
    /// </summary>
    public static void AutoFit(DataGrid grid, DataGridColumn column)
    {
        if (column.Width.IsStar) return;                     // "*" sütun zaten kalan yeri doldurur
        var widest = 0.0;
        foreach (var item in grid.Items)
        {
            if (column.GetCellContent(item) is not { } content) continue;          // ekranda değil (sanallaştırılmış)
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var chrome = content.Parent is DataGridCell cell
                ? cell.Padding.Left + cell.Padding.Right + cell.BorderThickness.Left + cell.BorderThickness.Right
                : 0;
            widest = Math.Max(widest, content.DesiredSize.Width + chrome);
        }
        Pin(column, Math.Ceiling(Math.Max(widest + CellReserve, HeaderMin(column))));
        DataGridPlus.NotifyLayoutChanged(grid);
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null and not T)
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }
}

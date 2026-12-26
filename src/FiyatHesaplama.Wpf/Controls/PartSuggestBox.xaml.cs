using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FiyatHesaplama.ViewModels.Bom;

namespace FiyatHesaplama.Wpf.Controls;

/// <summary>
/// BOM Value hücresinin düzenleme kutusu: yazdıkça altında parça veritabanından öneriler çıkar. ↓/↑ ile gezilir, Enter
/// (ya da tık) seçili parçayı uygular (<see cref="PickCommand"/>), Esc listeyi kapatır ve yazılanı bırakır. Boş hücrede
/// açılınca tüm liste gelir: "Satır ekle"den sonra doğrudan parça seçilir.
/// <see cref="Text"/> bağlaması Explicit olmalıdır; değer hücre onaylanınca yazılır, iptalde geri alınır (<see cref="PartSuggestColumn"/>).
/// </summary>
public partial class PartSuggestBox : UserControl
{
    private const int MaxShown = 60;
    private bool _syncing;

    public PartSuggestBox()
    {
        InitializeComponent();
        Input.TextChanged += OnInputTextChanged;
        Input.PreviewKeyDown += OnInputKeyDown;
        Input.LostKeyboardFocus += OnInputLostFocus;
        List.PreviewMouseLeftButtonUp += OnListClick;
        Unloaded += (_, _) => Dropdown.IsOpen = false;
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(PartSuggestBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((PartSuggestBox)d).OnTextChanged()));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly DependencyProperty SuggestionsProperty = DependencyProperty.Register(nameof(Suggestions), typeof(IEnumerable),
        typeof(PartSuggestBox), new PropertyMetadata(null, (d, _) => ((PartSuggestBox)d).RefreshIfOpen()));

    /// <summary>Tüm öneriler (<see cref="PartSuggestion"/>); süzme burada yapılır.</summary>
    public IEnumerable? Suggestions
    {
        get => (IEnumerable?)GetValue(SuggestionsProperty);
        set => SetValue(SuggestionsProperty, value);
    }

    public static readonly DependencyProperty PickCommandProperty =
        DependencyProperty.Register(nameof(PickCommand), typeof(ICommand), typeof(PartSuggestBox));

    /// <summary>Seçilen <see cref="PartSuggestion"/> ile çalışır (satırın Value ve ayak izini doldurur).</summary>
    public ICommand? PickCommand
    {
        get => (ICommand?)GetValue(PickCommandProperty);
        set => SetValue(PickCommandProperty, value);
    }

    // ------------------------------------------------------------------ düzenleme akışı (PartSuggestColumn çağırır)

    /// <summary>Hücre düzenlemeye açıldı. <paramref name="typed"/>: düzenlemeyi başlatan tuş (hücrede yazmaya başlandıysa).</summary>
    public void BeginEdit(string? typed)
    {
        if (!IsLoaded)
        {
            // Hücre yeni kuruldu: odak ancak görsel ağaca girince alınabilir.
            RoutedEventHandler? once = null;
            once = (_, _) =>
            {
                Loaded -= once;
                BeginEdit(typed);
            };
            Loaded += once;
            return;
        }

        Input.Focus();
        if (typed is { Length: > 0 })
        {
            Input.Text = typed;
            Input.CaretIndex = Input.Text.Length;
        }
        else
        {
            Input.SelectAll();
            if (Input.Text.Trim().Length == 0) Open();   // boş satır: parça listesinden seç
        }
    }

    public void Commit() => GetBindingExpression(TextProperty)?.UpdateSource();

    public void Revert()
    {
        Dropdown.IsOpen = false;
        GetBindingExpression(TextProperty)?.UpdateTarget();
    }

    // ------------------------------------------------------------------ metin

    private void OnTextChanged()
    {
        if (_syncing || Input.Text == Text) return;
        _syncing = true;
        Input.Text = Text ?? "";
        _syncing = false;
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        SetCurrentValue(TextProperty, Input.Text);
        _syncing = false;
        if (Input.IsKeyboardFocusWithin) Open();   // kullanıcı yazıyor
    }

    // ------------------------------------------------------------------ liste

    private void Open()
    {
        Refresh();
        Dropdown.IsOpen = true;
    }

    private void RefreshIfOpen()
    {
        if (Dropdown.IsOpen) Refresh();
    }

    private void Refresh()
    {
        var all = Suggestions?.OfType<PartSuggestion>().ToList() ?? [];
        var matches = PartSuggestion.Filter(all, Input.Text, int.MaxValue);
        List.ItemsSource = matches.Take(MaxShown).ToList();

        // Yazılmışsa en iyi eşleşme seçili gelir (Enter onu uygular); boş kutuda seçim yok, ↓ ile başlanır.
        List.SelectedIndex = matches.Count > 0 && Input.Text.Trim().Length > 0 ? 0 : -1;
        if (List.SelectedItem is not null) List.ScrollIntoView(List.SelectedItem);

        const string keys = "↓↑ seç · Enter uygula · Esc kapat (yazdığınız kalır)";
        var typed = Input.Text.Trim().Length > 0;
        var count = typed ? $"{matches.Count} parça uyuyor" : $"{all.Count} parça";
        Footer.Text = all.Count == 0 ? "Parça veritabanı boş. Parçaları Parça Veritabanı ekranından ekleyin."
            : matches.Count == 0 ? "Eşleşen parça yok: yazdığınız değer olduğu gibi kalır (satır \"Yok\" görünür). Esc kapat"
            : matches.Count > MaxShown ? $"{count}, ilk {MaxShown} tanesi gösteriliyor: değer, kılıf, üretici ya da kodla daraltın. " + keys
            : $"{count}. " + keys;
    }

    private void Move(int step)
    {
        if (List.Items.Count == 0) return;
        var index = List.SelectedIndex < 0 ? (step > 0 ? 0 : List.Items.Count - 1) : Math.Clamp(List.SelectedIndex + step, 0, List.Items.Count - 1);
        List.SelectedIndex = index;
        List.ScrollIntoView(List.SelectedItem);
    }

    /// <param name="commitCell">Hücre onaylanıp düzenlemeden çıkılır (Enter, tık). Tab'da DataGrid kendisi onaylar.</param>
    private void Pick(PartSuggestion suggestion, bool commitCell)
    {
        Dropdown.IsOpen = false;
        _syncing = true;
        Input.Text = suggestion.Value;
        SetCurrentValue(TextProperty, suggestion.Value);
        _syncing = false;
        if (PickCommand?.CanExecute(suggestion) == true) PickCommand.Execute(suggestion);
        Commit();
        if (commitCell && FindAncestor<DataGrid>(this) is { } grid)
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.Focus();
        }
    }

    // ------------------------------------------------------------------ klavye ve fare

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var open = Dropdown.IsOpen;
        switch (key)
        {
            case Key.F4:
            case Key.Down when e.Key == Key.System:   // Alt+↓
                if (open) Dropdown.IsOpen = false;
                else Open();
                e.Handled = true;
                break;
            case Key.Down:
                if (open) Move(1);
                else Open();
                e.Handled = true;
                break;
            case Key.Up when open:
                Move(-1);
                e.Handled = true;
                break;
            case Key.PageDown when open:
                Move(8);
                e.Handled = true;
                break;
            case Key.PageUp when open:
                Move(-8);
                e.Handled = true;
                break;
            case Key.Enter when open && List.SelectedItem is PartSuggestion enterPick:
                Pick(enterPick, commitCell: true);
                e.Handled = true;
                break;
            case Key.Tab when open && List.SelectedItem is PartSuggestion tabPick:
                Pick(tabPick, commitCell: false);   // Tab sonraki hücreye geçer; DataGrid onaylar
                break;
            case Key.Escape when open:
                Dropdown.IsOpen = false;
                e.Handled = true;
                break;
            case Key.Enter or Key.Tab:
                Dropdown.IsOpen = false;   // seçim yok: yazılan değer kalır
                break;
        }
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { DataContext: PartSuggestion suggestion })
        {
            Pick(suggestion, commitCell: true);
            e.Handled = true;
        }
    }

    /// <summary>Odak kutudan çıkınca liste kapanır; listenin kaydırma çubuğuna tıklamak odağı almaz, liste açık kalır.</summary>
    private void OnInputLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject target && Dropdown.Child is { } child && child.IsAncestorOf(target)) return;
        Dropdown.IsOpen = false;
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null and not T)
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }
}

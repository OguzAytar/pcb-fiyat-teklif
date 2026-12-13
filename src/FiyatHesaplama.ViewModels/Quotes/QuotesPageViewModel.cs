using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Quotes;

/// <summary>Soldaki teklif listesindeki bir satır.</summary>
public sealed partial class QuoteListItem(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;

    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _customer = "";
    [ObservableProperty] private QuoteStatus _status;
    [ObservableProperty] private string _statusText = "";

    /// <summary>"13.12.2026 · 2 satır · 45.000,00 TL".</summary>
    [ObservableProperty] private string _summary = "";

    /// <summary>Toplam eksik ya da zarar var.</summary>
    [ObservableProperty] private bool _hasWarning;
}

/// <summary>Durum filtresi seçeneği; <see cref="Status"/> null = tümü.</summary>
public sealed record QuoteStatusFilter(QuoteStatus? Status, string Name)
{
    public override string ToString() => Name;
}

/// <summary>"Teklifler" sayfası (prompt.md bölüm 11): liste, arama, yeni / kopyala / sil ve seçili teklifin editörü.</summary>
public sealed partial class QuotesPageViewModel : PageViewModel
{
    private readonly QuoteBook _book;
    private readonly Workspace _workspace;
    private readonly IDialogService _dialogs;
    private readonly DocumentExports? _exports;
    private readonly MaterialPlanner? _planner;
    private bool _suppressRebuild;

    public QuotesPageViewModel(QuoteBook book, Workspace workspace, IDialogService dialogs, DocumentExports? exports = null,
        MaterialPlanner? planner = null)
        : base("Teklifler")
    {
        _planner = planner;
        _exports = exports;
        _book = book;
        _workspace = workspace;
        _dialogs = dialogs;

        StatusFilters =
        [
            new QuoteStatusFilter(null, "Tüm durumlar"),
            .. Enum.GetValues<QuoteStatus>().Select(s => new QuoteStatusFilter(s, QuoteWorkflow.DisplayName(s))),
        ];
        _statusFilter = StatusFilters[0];

        _book.Changed += (_, e) => OnBookChanged(e);
        RebuildList();
    }

    public ObservableCollection<QuoteListItem> Quotes { get; } = [];

    public IReadOnlyList<QuoteStatusFilter> StatusFilters { get; }

    /// <summary>Müşteri adı veya teklif no içinde arama.</summary>
    [ObservableProperty] private string _searchText = "";

    [ObservableProperty] private QuoteStatusFilter _statusFilter;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand), nameof(DeleteCommand))]
    private QuoteListItem? _selectedQuote;

    [ObservableProperty] private QuoteEditorViewModel? _editor;

    public bool IsEmpty => _book.Quotes.Count == 0;

    /// <summary>"3 / 12 teklif".</summary>
    public string CountText => $"{Quotes.Count} / {_book.Quotes.Count} teklif";

    partial void OnSearchTextChanged(string value)
    {
        if (!_suppressRebuild) RebuildList();
    }

    partial void OnStatusFilterChanged(QuoteStatusFilter value)
    {
        if (!_suppressRebuild) RebuildList();
    }

    partial void OnSelectedQuoteChanged(QuoteListItem? value)
    {
        if (Editor?.QuoteId == value?.Id) return;     // aynı teklif: editörü koru (yazma sırasında odak kaybolmasın)
        Editor?.Dispose();
        Editor = value is null || _book.Find(value.Id) is null
            ? null
            : new QuoteEditorViewModel(value.Id, _book, _workspace, _dialogs, _exports, _planner);
    }

    [RelayCommand]
    private void New()
    {
        if (_workspace.Products.Count == 0)
        {
            _dialogs.ShowInfo("Yeni teklif", "Teklif oluşturmak için önce en az bir ürün tanımlayın.");
            return;
        }
        ClearFiltersFor(_book.Create().Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Copy()
    {
        if (_book.CopyAsDraft(SelectedQuote!.Id) is { } copy) ClearFiltersFor(copy.Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        var item = SelectedQuote!;
        var extra = item.Status is QuoteStatus.Approved or QuoteStatus.Produced
            ? " Onaylanmış/üretilmiş teklifin kaydı da silinir."
            : "";
        if (!_dialogs.Confirm("Teklifi sil", $"{item.Number} ({item.Customer}) silinsin mi? Bu işlem geri alınamaz.{extra}")) return;

        var index = Quotes.IndexOf(item);
        _book.Delete(item.Id);
        if (Quotes.Count > 0) SelectedQuote = Quotes[Math.Min(index, Quotes.Count - 1)];
    }

    private bool HasSelection() => SelectedQuote is not null;

    /// <summary>Yeni/kopyalanan teklif filtreye takılmasın: filtreleri temizleyip onu seç.</summary>
    private void ClearFiltersFor(Guid id)
    {
        _suppressRebuild = true;
        SearchText = "";
        StatusFilter = StatusFilters[0];
        _suppressRebuild = false;
        RebuildList(selectId: id);
    }

    private void OnBookChanged(QuoteChangedEventArgs e)
    {
        if (e.Kind == QuoteChangeKind.List) RebuildList();
        else RefreshSummaries();
    }

    private void RebuildList(Guid? selectId = null)
    {
        var keepId = selectId ?? SelectedQuote?.Id;
        var search = SearchText.Trim();

        Quotes.Clear();
        foreach (var q in _book.Quotes)
        {
            if (StatusFilter.Status is { } s && q.Status != s) continue;
            if (search.Length > 0
                && !q.Number.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                && !q.Customer.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                continue;
            Quotes.Add(new QuoteListItem(q.Id));
        }
        RefreshSummaries();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));

        // Liste öğeleri yeni nesneler; aynı teklif seçiliyse editör korunur (OnSelectedQuoteChanged).
        SelectedQuote = Quotes.FirstOrDefault(i => i.Id == keepId) ?? Quotes.FirstOrDefault();
    }

    private void RefreshSummaries()
    {
        foreach (var item in Quotes)
        {
            if (_book.Find(item.Id) is not { } quote) continue;
            var totals = _book.Price(quote).Totals;
            item.Number = quote.Number;
            item.Customer = string.IsNullOrWhiteSpace(quote.Customer) ? "(müşteri yok)" : quote.Customer;
            item.Status = quote.Status;
            item.StatusText = QuoteWorkflow.DisplayName(quote.Status);
            item.HasWarning = !totals.IsComplete || totals.IsCritical;
            item.Summary = $"{quote.Date.ToString("dd.MM.yyyy", TrFormat.Culture)} · {quote.Lines.Count} satır · " +
                           $"{TrFormat.Money(totals.GrandTotalInclVat)} TL";
        }
    }
}

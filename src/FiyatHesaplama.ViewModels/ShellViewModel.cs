using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Comparison;
using FiyatHesaplama.ViewModels.Dashboard;
using FiyatHesaplama.ViewModels.Import;
using FiyatHesaplama.ViewModels.Inventory;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Settings;
using FiyatHesaplama.ViewModels.Backups;
using FiyatHesaplama.ViewModels.AiConnection;

namespace FiyatHesaplama.ViewModels;

/// <summary>
/// Ana pencere: sayfa listesi (sekmeler), sayfalar arası gezinme ve kayıt hatası bildirimi.
/// Yeni bir sayfa eklemek = ViewModel'ini yazmak, DI'ya kaydetmek, buradaki listeye eklemek ve View'da DataTemplate tanımlamak.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IRecipient<NavigateMessage>
{
    public ShellViewModel(
        DashboardPageViewModel dashboard,
        ProductsPageViewModel products,
        ComparisonPageViewModel comparison,
        QuotesPageViewModel quotes,
        RequirementsPageViewModel requirements,
        StockPageViewModel stock,
        BomPageViewModel bom,
        PartsPageViewModel parts,
        AssumptionsPageViewModel assumptions,
        ImportPageViewModel import,
        BackupsPageViewModel backups,
        AiConnectionPageViewModel ai,
        Workspace workspace,
        IPersistenceScheduler persistence,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        ExternalChangeWatcher externalChanges)
    {
        Pages = [dashboard, products, comparison, quotes, requirements, stock, bom, parts, assumptions, import, backups, ai];
        _selectedPage = dashboard;
        dashboard.Activate();
        _workspace = workspace;
        _assumptionsPage = assumptions;

        workspace.Changed += (_, e) =>
        {
            if (e.Kind.HasFlag(WorkspaceChangeKind.Assumptions)) RefreshRateWarning();
        };
        RefreshRateWarning();

        messenger.RegisterAll(this);
        persistence.Failed += (_, ex) => dispatcher.Post(() => SaveError = $"Kaydedilemedi: {ex.Message}");
        externalChanges.Reloaded += (_, text) => ExternalChangeNotice = text;
    }

    private readonly Workspace _workspace;
    private readonly AssumptionsPageViewModel _assumptionsPage;

    public IReadOnlyList<PageViewModel> Pages { get; }

    [ObservableProperty]
    private PageViewModel _selectedPage;

    /// <summary>Genel Bakış yalnızca görünürken hesaplanır: açılınca tazelenir, kapanınca durur.</summary>
    partial void OnSelectedPageChanged(PageViewModel? oldValue, PageViewModel newValue)
    {
        (oldValue as DashboardPageViewModel)?.Deactivate();
        (newValue as DashboardPageViewModel)?.Activate();
    }

    /// <summary>Son kayıt hatası (durum çubuğunda kırmızı). Bir sonraki başarılı işlemde silinmez; kullanıcı kapatır.</summary>
    [ObservableProperty]
    private string? _saveError;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void DismissSaveError() => SaveError = null;

    /// <summary>Yapay zeka (MCP) veriyi değiştirdi ve ekran yenilendi: ne değiştiğinin kısa özeti. Kullanıcı kapatır.</summary>
    [ObservableProperty]
    private string? _externalChangeNotice;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void DismissExternalChangeNotice() => ExternalChangeNotice = null;

    /// <summary>Kur tarihi eşikten eskiyse üst çubuktaki uyarı (bölüm 18); değilse null.</summary>
    [ObservableProperty]
    private string? _rateWarning;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void GoToRateSettings() => SelectedPage = _assumptionsPage;

    /// <summary>Gezinme şeridinin altındaki kur özeti: güncel USD/TRY, tarihi ve eski olup olmadığı.</summary>
    [ObservableProperty]
    private string _rateText = "";

    [ObservableProperty]
    private string _rateDateText = "";

    [ObservableProperty]
    private bool _isRateStale;

    private void RefreshRateWarning()
    {
        var a = _workspace.Assumptions;
        var rate = TrFormat.Rate(a.UsdTry);
        RateText = rate;
        RateDateText = a.UsdTryDate is { } rateDate ? rateDate.ToString("dd.MM.yyyy", TrFormat.Culture) : "tarih bilinmiyor";
        IsRateStale = _workspace.IsRateStale;
        RateWarning = !_workspace.IsRateStale ? null
            : a.UsdTryDate is { } d
                ? $"USD/TRY kuru ({rate}) {_workspace.Today.DayNumber - d.DayNumber} gün önceki ({d.ToString("dd.MM.yyyy", TrFormat.Culture)}). Fiyatlar güncel olmayabilir."
                : $"USD/TRY kurunun ({rate}) tarihi bilinmiyor. Fiyatlar güncel olmayabilir.";
    }

    public void Receive(NavigateMessage message)
    {
        if (Pages.FirstOrDefault(p => p.GetType() == message.PageType) is { } page) SelectedPage = page;
    }
}

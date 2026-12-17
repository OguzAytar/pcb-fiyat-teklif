using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Inventory;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Presentation;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Settings;

namespace FiyatHesaplama.ViewModels.Dashboard;

/// <summary>Genel bakıştaki bir ürün çubuğu: birim fiyat (KDV dahil) ve içindeki maliyet payı.</summary>
/// <param name="PriceRatio">En pahalı ürüne oranla çubuğun uzunluğu (0–1).</param>
/// <param name="CostRatio">Çubuğun maliyet olan kısmı, fiyata oranla (0–1).</param>
public sealed record ProductBar(Guid Id, string Name, string PriceText, string MarginText, MarginLevel? Level,
    double PriceRatio, double CostRatio, string QuantityText);

/// <summary>Genel bakıştaki son teklif satırı.</summary>
public sealed record RecentQuote(Guid Id, string Number, string Customer, QuoteStatus Status, string StatusText,
    string DateText, string TotalText);

/// <summary>İlgilenilmesi gereken bir durum: metin, ton ve tıklanınca açılacak sayfa.</summary>
public sealed record DashboardAlert(string Text, string Detail, string Tone, Type PageType);

/// <summary>
/// "Genel Bakış": uygulama açılınca görülen özet. Hiçbir şey kaydetmez; diğer sayfaların verisini okur ve o sayfalara götürür.
/// Hesap pahalı olabileceği için (her ürün ve teklif fiyatlanır) yalnızca sayfa görünürken yenilenir: veri değişince
/// "kirli" işaretlenir, sayfa açıldığında ya da açıkken <see cref="Activate"/> ile tazelenir.
/// </summary>
public sealed partial class DashboardPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;
    private readonly QuoteBook _quotes;
    private readonly MaterialPlanner _planner;
    private readonly IMessenger _messenger;
    private bool _dirty = true;
    private bool _isActive;

    public DashboardPageViewModel(Workspace workspace, QuoteBook quotes, MaterialPlanner planner, IMessenger messenger)
        : base("Genel Bakış")
    {
        _workspace = workspace;
        _quotes = quotes;
        _planner = planner;
        _messenger = messenger;

        workspace.Changed += (_, _) => Invalidate();
        quotes.Changed += (_, _) => Invalidate();
        planner.Changed += (_, _) => Invalidate();
    }

    // --- Özet kutuları
    [ObservableProperty] private string _productCountText = "0";
    [ObservableProperty] private string _productNote = "";
    [ObservableProperty] private string _openQuoteTotalText = "0,00";
    [ObservableProperty] private string _openQuoteNote = "";
    [ObservableProperty] private string _approvedTotalText = "0,00";
    [ObservableProperty] private string _approvedNote = "";
    [ObservableProperty] private string _partCountText = "0";
    [ObservableProperty] private string _partNote = "";
    [ObservableProperty] private string _rateText = "";
    [ObservableProperty] private string _rateNote = "";
    [ObservableProperty] private bool _isRateStale;

    [ObservableProperty] private bool _hasProducts;
    [ObservableProperty] private bool _hasQuotes;
    [ObservableProperty] private bool _hasAlerts;

    /// <summary>Tekliflerin duruma göre dağılımı (adet).</summary>
    public ObservableCollection<ChartSegment> QuoteStatuses { get; } = [];

    /// <summary>Etkin ürünler, birim fiyata göre büyükten küçüğe.</summary>
    public ObservableCollection<ProductBar> Products { get; } = [];

    public ObservableCollection<RecentQuote> RecentQuotes { get; } = [];

    public ObservableCollection<DashboardAlert> Alerts { get; } = [];

    /// <summary>Sayfa görünür oldu (ShellViewModel çağırır): veri değiştiyse yenile.</summary>
    public void Activate()
    {
        _isActive = true;
        if (_dirty) Refresh();
    }

    public void Deactivate() => _isActive = false;

    private void Invalidate()
    {
        _dirty = true;
        if (_isActive) Refresh();
    }

    [RelayCommand]
    private void Open(Type? pageType)
    {
        if (pageType is not null) _messenger.Send(new NavigateMessage(pageType));
    }

    [RelayCommand] private void OpenProducts() => Open(typeof(ProductsPageViewModel));
    [RelayCommand] private void OpenQuotes() => Open(typeof(QuotesPageViewModel));
    [RelayCommand] private void OpenParts() => Open(typeof(PartsPageViewModel));
    [RelayCommand] private void OpenStock() => Open(typeof(StockPageViewModel));
    [RelayCommand] private void OpenAssumptions() => Open(typeof(AssumptionsPageViewModel));

    public void Refresh()
    {
        _dirty = false;
        var assumptions = _workspace.Assumptions;

        // --- Ürünler
        var active = _workspace.ActiveProducts;
        var priced = active.Select(p => (Product: p, Pricing: _workspace.Price(p))).ToList();
        var unpricedLines = priced.Sum(x => x.Pricing.Bom.Summary.UnpricedCount);
        var failing = priced.Count(x => x.Pricing.HasErrors);
        ProductCountText = active.Count.ToString(TrFormat.Culture);
        ProductNote = _workspace.Products.Count > active.Count
            ? $"{_workspace.Products.Count - active.Count} arşivde"
            : "etkin ürün";
        HasProducts = active.Count > 0;

        Products.Clear();
        var withCost = priced.Where(x => x.Pricing.Cost is not null).OrderByDescending(x => x.Pricing.Cost!.PriceInclVat).ToList();
        var maxPrice = withCost.Count > 0 ? withCost[0].Pricing.Cost!.PriceInclVat : 0m;
        foreach (var (product, pricing) in withCost.Take(8))
        {
            var cost = pricing.Cost!;
            Products.Add(new ProductBar(product.Id, product.Inputs.Name, TrFormat.Money(cost.PriceInclVat),
                pricing.Margin?.EffectiveMargin is { } m ? TrFormat.Percent(m) : "—", pricing.Margin?.Level,
                maxPrice > 0 ? (double)(cost.PriceInclVat / maxPrice) : 0,
                cost.PriceExclVat > 0 ? Math.Clamp((double)(cost.TotalCost / cost.PriceExclVat), 0, 1) : 1,
                $"{pricing.Quantity} adet"));
        }

        // --- Teklifler
        var quotes = _quotes.Quotes;
        var totals = quotes.ToDictionary(q => q.Id, q => _quotes.Price(q).Totals);
        decimal Sum(params QuoteStatus[] statuses) =>
            quotes.Where(q => statuses.Contains(q.Status)).Sum(q => totals[q.Id].GrandTotalInclVat);
        int Count(params QuoteStatus[] statuses) => quotes.Count(q => statuses.Contains(q.Status));

        OpenQuoteTotalText = TrFormat.Money(Sum(QuoteStatus.Draft, QuoteStatus.Sent));
        OpenQuoteNote = $"{Count(QuoteStatus.Draft)} taslak, {Count(QuoteStatus.Sent)} gönderildi";
        ApprovedTotalText = TrFormat.Money(Sum(QuoteStatus.Approved, QuoteStatus.Produced));
        ApprovedNote = $"{Count(QuoteStatus.Approved)} onaylı, {Count(QuoteStatus.Produced)} üretildi";
        HasQuotes = quotes.Count > 0;

        QuoteStatuses.Clear();
        foreach (var segment in ChartSegment.Build(
                     Enum.GetValues<QuoteStatus>().Select(s => (QuoteWorkflow.DisplayName(s), (decimal)Count(s), StatusTone(s))),
                     v => v.ToString("0", TrFormat.Culture)))
            QuoteStatuses.Add(segment);

        RecentQuotes.Clear();
        foreach (var q in quotes.OrderByDescending(q => q.Date).ThenByDescending(q => q.Number).Take(6))
            RecentQuotes.Add(new RecentQuote(q.Id, q.Number, string.IsNullOrWhiteSpace(q.Customer) ? "(müşteri yok)" : q.Customer,
                q.Status, QuoteWorkflow.DisplayName(q.Status), q.Date.ToString("dd.MM.yyyy", TrFormat.Culture),
                TrFormat.Money(totals[q.Id].GrandTotalInclVat)));

        // --- Parçalar ve stok
        var parts = _workspace.Parts;
        var stale = parts.Count(_workspace.IsPriceStale);
        var status = _planner.StockStatus();
        var belowCritical = parts.Count(p => p.CriticalLevel is { } level
                                             && (status.GetValueOrDefault(p.Id)?.Available ?? 0) < level);
        var negative = status.Values.Count(s => s.Available < 0);
        PartCountText = parts.Count.ToString(TrFormat.Culture);
        PartNote = stale > 0 ? $"{stale} parçanın fiyatı eski" : "fiyatlar güncel";

        // --- Kur
        RateText = TrFormat.Rate(assumptions.UsdTry);
        IsRateStale = _workspace.IsRateStale;
        RateNote = assumptions.UsdTryDate is { } d
            ? d.ToString("dd.MM.yyyy", TrFormat.Culture) + (IsRateStale ? " · eski" : "")
            : "tarih bilinmiyor";

        // --- İlgilenilecekler
        Alerts.Clear();
        if (IsRateStale)
            Alerts.Add(new DashboardAlert("USD/TRY kuru eski", "Fiyatlar güncel olmayabilir; kuru güncelleyin.", "amber", typeof(AssumptionsPageViewModel)));
        if (failing > 0)
            Alerts.Add(new DashboardAlert($"{failing} ürün hesaplanamıyor", "Girdilerde eksik ya da geçersiz değer var.", "rose", typeof(ProductsPageViewModel)));
        if (unpricedLines > 0)
            Alerts.Add(new DashboardAlert($"{unpricedLines} BOM satırı fiyatsız", "Bu ürünlerin maliyeti eksik hesaplanıyor.", "rose", typeof(BomPageViewModel)));
        if (stale > 0)
            Alerts.Add(new DashboardAlert($"{stale} parçanın fiyatı {assumptions.PriceAgeWarningDays} günden eski", "Güncel fiyatları kontrol edin.", "amber", typeof(PartsPageViewModel)));
        if (negative > 0)
            Alerts.Add(new DashboardAlert($"{negative} parçada stok yetmiyor", "Onaylı tekliflerin ihtiyacı eldeki stoktan fazla.", "rose", typeof(RequirementsPageViewModel)));
        if (belowCritical > 0)
            Alerts.Add(new DashboardAlert($"{belowCritical} parça kritik seviyenin altında", "Sipariş vermeniz gerekebilir.", "amber", typeof(StockPageViewModel)));
        HasAlerts = Alerts.Count > 0;
    }

    private static string StatusTone(QuoteStatus status) => status switch
    {
        QuoteStatus.Draft => "amber",
        QuoteStatus.Sent => "blue",
        QuoteStatus.Approved => "green",
        QuoteStatus.Produced => "teal",
        _ => "slate",
    };
}

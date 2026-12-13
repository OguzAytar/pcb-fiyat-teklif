using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Rates;
using CoreAssumptions = FiyatHesaplama.Core.Models.Assumptions;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Settings;

public sealed record MarginMethodOption(string Name, MarginMethod Method);

public sealed record RateKindOption(string Name, ExchangeRateKind Kind);

/// <summary>Kur geçmişi satırı (gösterim).</summary>
public sealed record RateHistoryRow(string Date, string Rate, string Kind, string Source, string RecordedAt);

/// <summary>
/// Genel varsayımlar (prompt.md bölüm 4, 15, 16, 18, 20): KDV, marj yöntemi, görünmeyen gider, kur, kargo eşiği,
/// minimum marj, fiyat/kur yaşı eşikleri, adet–fiyat tablosu ve yedek sayısı. Her geçerli değişiklik anında
/// tüm ürünlere yansır. "Kuru güncelle" TCMB'den okur, etkiyi gösterir, onaylanırsa uygular ve geçmişe yazar.
/// </summary>
public sealed partial class AssumptionsPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;
    private readonly IExchangeRateSource _rateSource;
    private readonly IExchangeRateStore _rateStore;
    private readonly IDialogService _dialogs;
    private readonly Dictionary<string, LabeledInput> _byField;
    private bool _isLoading;

    public AssumptionsPageViewModel(
        Workspace workspace, IExchangeRateSource rateSource, IExchangeRateStore rateStore, IDialogService dialogs)
        : base("Genel Varsayımlar")
    {
        _workspace = workspace;
        _rateSource = rateSource;
        _rateStore = rateStore;
        _dialogs = dialogs;

        Inputs =
        [
            Field(nameof(CoreAssumptions.VatRate), "KDV oranı", "%", NumericKind.Percent),
            Field(nameof(CoreAssumptions.HiddenCostRate), "Görünmeyen gider oranı", "% · direkt maliyet üzerine", NumericKind.Percent),
            Field(nameof(CoreAssumptions.UsdTry), "USD/TRY kuru", "TRY · elle değiştirilirse kur tarihi bugün olur", NumericKind.Rate),
            Field(nameof(CoreAssumptions.FreeShippingThresholdInclVat), "Ücretsiz kargo eşiği", "TRY · KDV dahil sipariş tutarı", NumericKind.Money),
            Field(nameof(CoreAssumptions.MaterialShippingFee), "Malzeme kargo ücreti", "TRY/sipariş · eşik altında", NumericKind.Money),
            Field(nameof(CoreAssumptions.MinimumMarginWarning), "Minimum marj uyarısı", "% · efektif marj bunun altındaysa uyarı", NumericKind.Percent),
        ];
        WarningInputs =
        [
            Field(nameof(CoreAssumptions.PriceAgeWarningDays), "Parça fiyatı eski sayılır", "gün · BOM'da saat simgesi", NumericKind.Integer),
            Field(nameof(CoreAssumptions.RateAgeWarningDays), "Kur eski sayılır", "gün · üst çubukta uyarı", NumericKind.Integer),
            Field(nameof(CoreAssumptions.BackupKeepCount), "Saklanacak yedek sayısı", "adet · eskileri silinir", NumericKind.Integer),
        ];
        _byField = Inputs.Concat(WarningInputs).ToDictionary(i => i.Field);

        _workspace.Changed += (_, e) =>
        {
            if (e.Kind.HasFlag(WorkspaceChangeKind.Assumptions) && !ReferenceEquals(e.Source, this)) Load();
        };
        Load();
        LoadHistory();
    }

    public IReadOnlyList<LabeledInput> Inputs { get; }

    /// <summary>Uyarı eşikleri ve yedek sayısı (ayrı bölüm).</summary>
    public IReadOnlyList<LabeledInput> WarningInputs { get; }

    public IReadOnlyList<MarginMethodOption> MarginMethods { get; } =
    [
        new("Maliyet üzerine (fiyat = maliyet × (1 + marj))", MarginMethod.OnCost),
        new("Satış üzerinden (fiyat = maliyet ÷ (1 − marj))", MarginMethod.OnPrice),
    ];

    public IReadOnlyList<RateKindOption> RateKinds { get; } =
        Enum.GetValues<ExchangeRateKind>().Select(k => new RateKindOption(ExchangeRates.DisplayName(k), k)).ToList();

    [ObservableProperty] private MarginMethodOption? _selectedMarginMethod;
    [ObservableProperty] private RateKindOption? _selectedRateKind;

    /// <summary>"Kur tarihi: 12.12.2026" ya da "Kur tarihi bilinmiyor".</summary>
    [ObservableProperty] private string _rateDateText = "";

    [ObservableProperty] private bool _isRateStale;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateRateCommand))]
    private bool _isFetchingRate;

    // ------------------------------------------------------------ adet–fiyat tablosu (bölüm 15)

    [ObservableProperty] private bool _showQuantityTable;
    [ObservableProperty] private string _quantityTiersText = "";
    [ObservableProperty] private string? _quantityTiersError;

    // ------------------------------------------------------------ teklif belgesi (bölüm 11): satıcı bilgileri

    [ObservableProperty] private string _companyName = "";
    [ObservableProperty] private string _companyAddress = "";
    [ObservableProperty] private string _companyContact = "";
    [ObservableProperty] private string _companyTaxInfo = "";
    [ObservableProperty] private string _quoteFooter = "";

    partial void OnCompanyNameChanged(string value) => Save();
    partial void OnCompanyAddressChanged(string value) => Save();
    partial void OnCompanyContactChanged(string value) => Save();
    partial void OnCompanyTaxInfoChanged(string value) => Save();
    partial void OnQuoteFooterChanged(string value) => Save();

    public ObservableCollection<RateHistoryRow> RateHistory { get; } = [];

    partial void OnSelectedMarginMethodChanged(MarginMethodOption? value) => Save();
    partial void OnSelectedRateKindChanged(RateKindOption? value) => Save();
    partial void OnShowQuantityTableChanged(bool value) => Save();
    partial void OnQuantityTiersTextChanged(string value) => Save();

    /// <summary>TCMB'den kuru okur; eski/yeni kur ve ürün fiyatlarına etkisi onaylanırsa uygular (bölüm 18).</summary>
    [RelayCommand(CanExecute = nameof(CanUpdateRate))]
    private async Task UpdateRateAsync()
    {
        var current = _workspace.Assumptions;
        FetchedRate fetched;
        IsFetchingRate = true;
        try
        {
            fetched = await _rateSource.FetchUsdTryAsync(current.RateKind);
        }
        catch (ExchangeRateException ex)
        {
            _dialogs.ShowError("Kur okunamadı", ex.Message + "\n\nMevcut kur korunuyor.");
            return;
        }
        finally
        {
            IsFetchingRate = false;
        }

        var impact = RateImpact.Compute(_workspace.ActiveProducts, _workspace.Catalog, current, fetched.Rate);
        var lines = impact.Take(12).Select(r =>
            $"• {r.Product}: {TrFormat.Money(r.OldPriceInclVat)} → {TrFormat.Money(r.NewPriceInclVat)} ({Signed(r.Difference)})");
        var message =
            $"TCMB {ExchangeRates.DisplayName(fetched.Kind)}, {fetched.Date.ToString("dd.MM.yyyy", TrFormat.Culture)}\n\n" +
            $"Eski kur: {TrFormat.Rate(current.UsdTry)}\nYeni kur: {TrFormat.Rate(fetched.Rate)}\n\n" +
            "Birim fiyatlar (KDV dahil):\n" + string.Join("\n", lines) +
            (impact.Count > 12 ? $"\n… ve {impact.Count - 12} ürün daha" : "") +
            "\n\nGönderilmiş teklifler etkilenmez (fiyatları dondurulmuştur). Yeni kur uygulansın mı?";
        if (!_dialogs.Confirm("Kuru güncelle", message)) return;

        _workspace.UpdateAssumptions(current with { UsdTry = fetched.Rate, UsdTryDate = fetched.Date });
        _rateStore.Add(new ExchangeRateRecord(Guid.NewGuid(), fetched.Date, fetched.Rate, fetched.Kind, fetched.Source,
            DateTimeOffset.Now));
        LoadHistory();
    }

    private bool CanUpdateRate() => !IsFetchingRate;

    private static string Signed(decimal value) => (value > 0 ? "+" : "") + TrFormat.Money(value);

    private LabeledInput Field(string field, string label, string unit, NumericKind kind)
    {
        var input = new NumericInput(kind);
        input.Edited += (_, _) => Save();
        return new LabeledInput(field, label, unit, input);
    }

    private void Load()
    {
        _isLoading = true;
        try
        {
            var a = _workspace.Assumptions;
            Show(nameof(a.VatRate), a.VatRate);
            Show(nameof(a.HiddenCostRate), a.HiddenCostRate);
            Show(nameof(a.UsdTry), a.UsdTry);
            Show(nameof(a.FreeShippingThresholdInclVat), a.FreeShippingThresholdInclVat);
            Show(nameof(a.MaterialShippingFee), a.MaterialShippingFee);
            Show(nameof(a.MinimumMarginWarning), a.MinimumMarginWarning);
            Show(nameof(a.PriceAgeWarningDays), a.PriceAgeWarningDays);
            Show(nameof(a.RateAgeWarningDays), a.RateAgeWarningDays);
            Show(nameof(a.BackupKeepCount), a.BackupKeepCount);
            SelectedMarginMethod = MarginMethods.First(m => m.Method == a.MarginMethod);
            SelectedRateKind = RateKinds.First(k => k.Kind == a.RateKind);
            ShowQuantityTable = a.ShowQuantityTable;
            QuantityTiersText = a.QuantityTiers.ToString();
            CompanyName = a.Company.Name;
            CompanyAddress = a.Company.Address;
            CompanyContact = a.Company.Contact;
            CompanyTaxInfo = a.Company.TaxInfo;
            QuoteFooter = a.Company.QuoteFooter;
            QuantityTiersError = null;
            RefreshRateDate();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void LoadHistory()
    {
        RateHistory.Clear();
        foreach (var r in _rateStore.LoadHistory().Take(30))
        {
            RateHistory.Add(new RateHistoryRow(
                r.Date.ToString("dd.MM.yyyy", TrFormat.Culture), TrFormat.Rate(r.Rate), ExchangeRates.DisplayName(r.Kind),
                r.Source, r.RecordedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", TrFormat.Culture)));
        }
    }

    private void RefreshRateDate()
    {
        var date = _workspace.Assumptions.UsdTryDate;
        RateDateText = date is { } d
            ? $"Kur tarihi: {d.ToString("dd.MM.yyyy", TrFormat.Culture)}"
            : "Kur tarihi bilinmiyor";
        IsRateStale = _workspace.IsRateStale;
    }

    private void Show(string field, decimal value) => _byField[field].Input.Show(value);

    private void Save()
    {
        if (_isLoading || _byField.Values.Any(i => !i.Input.IsValid) || SelectedMarginMethod is null || SelectedRateKind is null)
            return;

        if (!QuantityTiers.TryParse(QuantityTiersText, out var tiers, out var tiersError))
        {
            QuantityTiersError = tiersError;
            return;
        }
        QuantityTiersError = null;

        decimal V(string field) => _byField[field].Input.Value ?? 0m;
        int I(string field, int min) => Math.Max(min, (int)V(field));

        var current = _workspace.Assumptions;
        var updated = current with
        {
            VatRate = V(nameof(CoreAssumptions.VatRate)),
            HiddenCostRate = V(nameof(CoreAssumptions.HiddenCostRate)),
            UsdTry = V(nameof(CoreAssumptions.UsdTry)),
            FreeShippingThresholdInclVat = V(nameof(CoreAssumptions.FreeShippingThresholdInclVat)),
            MaterialShippingFee = V(nameof(CoreAssumptions.MaterialShippingFee)),
            MinimumMarginWarning = V(nameof(CoreAssumptions.MinimumMarginWarning)),
            MarginMethod = SelectedMarginMethod.Method,
            RateKind = SelectedRateKind.Kind,
            PriceAgeWarningDays = I(nameof(CoreAssumptions.PriceAgeWarningDays), 0),
            RateAgeWarningDays = I(nameof(CoreAssumptions.RateAgeWarningDays), 0),
            BackupKeepCount = I(nameof(CoreAssumptions.BackupKeepCount), 1),
            ShowQuantityTable = ShowQuantityTable,
            QuantityTiers = tiers,
            Company = new CompanyProfile(CompanyName.Trim(), CompanyAddress.Trim(), CompanyContact.Trim(),
                CompanyTaxInfo.Trim(), QuoteFooter.Trim()),
        };

        // Kur ≤ 0 tüm hesapları durdurur: kaydetmeden alanı işaretle (bölüm 9).
        var rate = _byField[nameof(CoreAssumptions.UsdTry)].Input;
        rate.SetDomainError(updated.UsdTry <= 0 ? "Kur 0'dan büyük olmalı." : null);
        if (updated.UsdTry <= 0) return;

        // Elle girilen kur bugünün kurudur (bölüm 18): tarih de güncellenir.
        if (updated.UsdTry != current.UsdTry) updated = updated with { UsdTryDate = _workspace.Today };

        _workspace.UpdateAssumptions(updated, this);
        RefreshRateDate();
    }
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Parts;

/// <summary>Tedarikçi fiyatları tablosunun bir satırı.</summary>
/// <param name="TryText">Güncel kurla TL karşılığı (KDV hariç).</param>
public sealed record SupplierPriceRow(
    string Supplier, decimal Price, PriceCurrency Currency, string PriceText, string TryText, string DateText,
    bool IsCost, bool IsCheapest, bool IsStale)
{
    public string Status => IsCost ? "✓ maliyette" : IsCheapest ? "en ucuz" : "";

    public bool CanUseForCost => !IsCost;
}

/// <summary>
/// Parça Veritabanı'nda seçili parçanın tedarikçi fiyatları (TRY ya da USD). Fiyatlar karşılaştırma içindir; maliyete
/// yalnızca "Maliyette kullan" denilen tedarikçi girer (yoksa birim fiyat sütunu). USD fiyat güncel kurla çevrilir,
/// bu yüzden kur değişince maliyet kendiliğinden güncellenir. Tarih, fiyat değiştiğinde damgalanır.
/// </summary>
public sealed partial class PartSupplierPricesViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    public PartSupplierPricesViewModel(Workspace workspace)
    {
        _workspace = workspace;
        NewPrice = new NumericInput(NumericKind.Number, allowEmpty: true);
        NewPrice.Edited += (_, _) => SaveCommand.NotifyCanExecuteChanged();
    }

    public ObservableCollection<SupplierPriceRow> Rows { get; } = [];

    /// <summary>Önerilen tedarikçi adları (yazarak yeni ad da girilebilir).</summary>
    public ObservableCollection<string> Suppliers { get; } = [];

    public IReadOnlyList<PriceCurrency> Currencies { get; } = Enum.GetValues<PriceCurrency>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _newSupplier = "";

    public NumericInput NewPrice { get; }

    [ObservableProperty] private PriceCurrency _newCurrency = PriceCurrency.USD;

    /// <summary>Tablodan seçilen satır formu doldurur (fiyat güncellemek için).</summary>
    [ObservableProperty] private SupplierPriceRow? _selectedRow;

    [ObservableProperty] private string _title = "Tedarikçi fiyatları";
    [ObservableProperty] private string _costText = "";
    [ObservableProperty] private string _rateText = "";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private string? _warning;
    [ObservableProperty] private bool _hasPart;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseMainPriceCommand))]
    private bool _hasCostSupplier;

    public Guid? PartId { get; private set; }

    public void Show(Guid? partId)
    {
        PartId = partId;
        ClearForm();
        Refresh();
    }

    partial void OnSelectedRowChanged(SupplierPriceRow? value)
    {
        if (value is null) return;
        NewSupplier = value.Supplier;
        NewPrice.Show(value.Price);
        NewCurrency = value.Currency;
    }

    public void Refresh()
    {
        var selected = SelectedRow?.Supplier;
        Rows.Clear();
        var assumptions = _workspace.Assumptions;
        RateText = $"Kur: 1 USD = {TrFormat.Rate(assumptions.UsdTry)} TL"
                   + (assumptions.UsdTryDate is { } d ? $" ({d.ToString("dd.MM.yyyy", TrFormat.Culture)})" : "")
                   + (_workspace.IsRateStale ? " ⚠ kur eski" : "");
        RebuildSuppliers();

        if (PartId is not { } id || _workspace.FindPart(id) is not { } part)
        {
            HasPart = false;
            HasCostSupplier = false;
            Title = "Tedarikçi fiyatları";
            CostText = "";
            Warning = null;
            EmptyText = "Tedarikçi fiyatlarını görmek için bir parça seçin.";
            return;
        }

        HasPart = true;
        Title = $"{part.Value} | {part.Package} için tedarikçi fiyatları";
        var cost = SupplierPricing.CostPrice(part);
        HasCostSupplier = !string.IsNullOrWhiteSpace(part.CostSupplier);
        var cheapest = part.SupplierPrices.Count > 1 ? part.SupplierPrices.Cheapest(assumptions.UsdTry) : null;
        var today = _workspace.Today;

        foreach (var p in part.SupplierPrices)
        {
            var stale = p.Date is { } date && today.DayNumber - date.DayNumber > assumptions.PriceAgeWarningDays;
            Rows.Add(new SupplierPriceRow(
                p.Supplier, p.Price, p.Currency, PriceText(p),
                p.ToTry(assumptions.UsdTry) is { } tl ? TrFormat.UnitPrice(tl) : "kur yok",
                (p.Date?.ToString("dd.MM.yyyy", TrFormat.Culture) ?? "") + (stale ? " ⚠" : ""),
                cost is not null && SupplierPriceList.SameSupplier(cost.Supplier, p.Supplier),
                cheapest is not null && SupplierPriceList.SameSupplier(cheapest.Supplier, p.Supplier),
                stale));
        }

        CostText = cost is not null && cost.ToTry(assumptions.UsdTry) is { } costTl
            ? $"Maliyette: {cost.Supplier} — {PriceText(cost)}" + (cost.Currency == PriceCurrency.USD ? $" × {TrFormat.Rate(assumptions.UsdTry)}" : "") + $" = {TrFormat.UnitPrice(costTl)} TL/adet"
            : "Maliyette: birim fiyat sütunu" + (part.HasPrice ? "" : " (boş: parça fiyatsız)");
        Warning = SupplierPricing.IsCostSupplierMissing(part)
            ? $"Maliyet için seçilen '{part.CostSupplier}' fiyatı yok; birim fiyat sütunu kullanılıyor."
            : null;
        EmptyText = Rows.Count == 0
            ? "Tedarikçi fiyatı yok. Aşağıdan tedarikçi, fiyat ve para birimi girip 'Kaydet'e basın (ör. LCSC · 0,0123 · USD)."
            : "";
        SelectedRow = selected is null ? null : Rows.FirstOrDefault(r => SupplierPriceList.SameSupplier(r.Supplier, selected));
    }

    private void RebuildSuppliers()
    {
        var names = Part.SuppliersIn(_workspace.Parts);
        if (Suppliers.SequenceEqual(names)) return;
        Suppliers.Clear();
        foreach (var name in names) Suppliers.Add(name);
    }

    private static string PriceText(SupplierPrice p) =>
        $"{p.Price.ToString("0.######", TrFormat.Culture)} {p.Currency}";

    // ------------------------------------------------------------------ komutlar

    /// <summary>Tedarikçinin fiyatını ekler ya da günceller. Fiyat değiştiyse tarihi bugün olur.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (!CanSave() || Current() is not { } part) return;
        var price = new SupplierPrice(NewSupplier.Trim(), NewPrice.Value!.Value, NewCurrency, null);
        _workspace.SavePart(part with { SupplierPrices = part.SupplierPrices.With(price) });
        ClearForm();
    }

    private bool CanSave() =>
        PartId is not null && SupplierPriceList.IsValidSupplierName(NewSupplier)
        && NewPrice is { IsValid: true, Value: > 0 };

    [RelayCommand]
    private void Remove(SupplierPriceRow? row)
    {
        if (row is null || Current() is not { } part) return;
        var removingCost = part.CostSupplier is { } c && SupplierPriceList.SameSupplier(c, row.Supplier);
        _workspace.SavePart(part with
        {
            SupplierPrices = part.SupplierPrices.Without(row.Supplier),
            CostSupplier = removingCost ? null : part.CostSupplier,   // maliyet ana fiyata döner
        });
    }

    [RelayCommand]
    private void UseForCost(SupplierPriceRow? row)
    {
        if (row is { CanUseForCost: true } && Current() is { } part)
            _workspace.SavePart(part with { CostSupplier = row.Supplier });
    }

    [RelayCommand(CanExecute = nameof(HasCostSupplier))]
    private void UseMainPrice()
    {
        if (Current() is { } part) _workspace.SavePart(part with { CostSupplier = null });
    }

    private Part? Current() => PartId is { } id ? _workspace.FindPart(id) : null;

    private void ClearForm()
    {
        SelectedRow = null;
        NewSupplier = "";
        NewPrice.Show(null);
        SaveCommand.NotifyCanExecuteChanged();
    }
}

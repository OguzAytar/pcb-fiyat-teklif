using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Models;
using CoreAssumptions = FiyatHesaplama.Core.Models.Assumptions;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Settings;

public sealed record MarginMethodOption(string Name, MarginMethod Method);

/// <summary>
/// Genel varsayımlar (prompt.md bölüm 4): KDV, marj yöntemi, görünmeyen gider, kur, kargo eşiği, minimum marj.
/// Her geçerli değişiklik anında tüm ürünlere yansır.
/// </summary>
public sealed partial class AssumptionsPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;
    private readonly Dictionary<string, LabeledInput> _byField;
    private bool _isLoading;

    public AssumptionsPageViewModel(Workspace workspace) : base("Genel Varsayımlar")
    {
        _workspace = workspace;
        Inputs =
        [
            Field(nameof(CoreAssumptions.VatRate), "KDV oranı", "%", NumericKind.Percent),
            Field(nameof(CoreAssumptions.HiddenCostRate), "Görünmeyen gider oranı", "% · direkt maliyet üzerine", NumericKind.Percent),
            Field(nameof(CoreAssumptions.UsdTry), "USD/TRY kuru", "TRY", NumericKind.Rate),
            Field(nameof(CoreAssumptions.FreeShippingThresholdInclVat), "Ücretsiz kargo eşiği", "TRY · KDV dahil sipariş tutarı", NumericKind.Money),
            Field(nameof(CoreAssumptions.MaterialShippingFee), "Malzeme kargo ücreti", "TRY/sipariş · eşik altında", NumericKind.Money),
            Field(nameof(CoreAssumptions.MinimumMarginWarning), "Minimum marj uyarısı", "% · efektif marj bunun altındaysa uyarı", NumericKind.Percent),
        ];
        _byField = Inputs.ToDictionary(i => i.Field);

        _workspace.Changed += (_, e) =>
        {
            if (e.Kind.HasFlag(WorkspaceChangeKind.Assumptions) && !ReferenceEquals(e.Source, this)) Load();
        };
        Load();
    }

    public IReadOnlyList<LabeledInput> Inputs { get; }

    public IReadOnlyList<MarginMethodOption> MarginMethods { get; } =
    [
        new("Maliyet üzerine (fiyat = maliyet × (1 + marj))", MarginMethod.OnCost),
        new("Satış üzerinden (fiyat = maliyet ÷ (1 − marj))", MarginMethod.OnPrice),
    ];

    [ObservableProperty]
    private MarginMethodOption? _selectedMarginMethod;

    partial void OnSelectedMarginMethodChanged(MarginMethodOption? value) => Save();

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
            SelectedMarginMethod = MarginMethods.First(m => m.Method == a.MarginMethod);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void Show(string field, decimal value) => _byField[field].Input.Show(value);

    private void Save()
    {
        if (_isLoading || Inputs.Any(i => !i.Input.IsValid) || SelectedMarginMethod is null) return;

        decimal V(string field) => _byField[field].Input.Value ?? 0m;
        var updated = _workspace.Assumptions with
        {
            VatRate = V(nameof(CoreAssumptions.VatRate)),
            HiddenCostRate = V(nameof(CoreAssumptions.HiddenCostRate)),
            UsdTry = V(nameof(CoreAssumptions.UsdTry)),
            FreeShippingThresholdInclVat = V(nameof(CoreAssumptions.FreeShippingThresholdInclVat)),
            MaterialShippingFee = V(nameof(CoreAssumptions.MaterialShippingFee)),
            MinimumMarginWarning = V(nameof(CoreAssumptions.MinimumMarginWarning)),
            MarginMethod = SelectedMarginMethod.Method,
        };

        // Kur ≤ 0 tüm hesapları durdurur: kaydetmeden alanı işaretle (bölüm 9).
        var rate = _byField[nameof(CoreAssumptions.UsdTry)].Input;
        rate.SetDomainError(updated.UsdTry <= 0 ? "Kur 0'dan büyük olmalı." : null);
        if (updated.UsdTry <= 0) return;

        _workspace.UpdateAssumptions(updated, this);
    }
}

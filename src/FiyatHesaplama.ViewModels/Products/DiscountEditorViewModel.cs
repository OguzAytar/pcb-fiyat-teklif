using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.ViewModels.Products;

/// <summary>
/// Üç alanlı iskonto editörü (prompt.md bölüm 6): İskonto %, İskonto tutarı, İskontolu fiyat.
/// Kullanıcı hangi alana yazarsa o alan "sabitlenen" olur; diğer ikisi ondan hesaplanır.
/// Fiyat değiştiğinde (ör. adet ya da marj değişti) sabitlenen alan korunur, diğerleri yeniden hesaplanır.
/// </summary>
public sealed partial class DiscountEditorViewModel : ObservableObject
{
    private decimal? _priceInclVat;
    private bool _isRefreshing;

    public DiscountEditorViewModel()
    {
        Percent = new NumericInput(NumericKind.Percent);
        Amount = new NumericInput(NumericKind.Money);
        DiscountedPrice = new NumericInput(NumericKind.Money);

        Percent.Edited += (_, _) => OnUserEdited(DiscountMode.Percent, Percent);
        Amount.Edited += (_, _) => OnUserEdited(DiscountMode.Amount, Amount);
        DiscountedPrice.Edited += (_, _) => OnUserEdited(DiscountMode.TargetPrice, DiscountedPrice);
        Refresh();
    }

    public NumericInput Percent { get; }
    public NumericInput Amount { get; }
    public NumericInput DiscountedPrice { get; }

    /// <summary>Kullanıcı iskontoyu değiştirdiğinde (kaydedilmesi için).</summary>
    public event EventHandler? SettingChanged;

    public DiscountSetting Setting { get; private set; } = DiscountSetting.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPercentPinned), nameof(IsAmountPinned), nameof(IsPricePinned))]
    private DiscountMode _pinnedMode = DiscountMode.Percent;

    public bool IsPercentPinned => PinnedMode == DiscountMode.Percent;
    public bool IsAmountPinned => PinnedMode == DiscountMode.Amount;
    public bool IsPricePinned => PinnedMode == DiscountMode.TargetPrice;

    /// <summary>Kayıtlı ayarı yükler (ürün seçildiğinde).</summary>
    public void Load(DiscountSetting setting)
    {
        Setting = setting;
        PinnedMode = setting.Mode;
        Refresh();
    }

    /// <summary>KDV dahil satış fiyatı değişti (veya hesaplanamıyor: null).</summary>
    public void UpdatePrice(decimal? priceInclVat)
    {
        _priceInclVat = priceInclVat;
        Refresh();
    }

    [RelayCommand]
    private void Clear()
    {
        Setting = DiscountSetting.None;
        PinnedMode = DiscountMode.Percent;
        Refresh();
        SettingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <remarks>Kullanıcının yazdığı alan yeniden hesaplamada atlanır (yazarken metni değişmesin).</remarks>
    private void OnUserEdited(DiscountMode mode, NumericInput input)
    {
        if (_isRefreshing || !input.IsValid) return;

        // Alan boşaltıldıysa iskonto yok sayılır.
        Setting = input.Value is { } v ? new DiscountSetting(mode, v) : DiscountSetting.None;
        PinnedMode = Setting.Mode;
        Refresh(skip: input);
        SettingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh(NumericInput? skip = null)
    {
        _isRefreshing = true;
        try
        {
            var result = _priceInclVat is { } price
                ? DiscountCalculator.Calculate(price, Setting.Mode, Setting.Value)
                : null;

            ShowUnlessSkipped(Percent, result?.Percent ?? (Setting.Mode == DiscountMode.Percent ? Setting.Value : null), skip);
            ShowUnlessSkipped(Amount, result?.Amount ?? (Setting.Mode == DiscountMode.Amount ? Setting.Value : null), skip);
            ShowUnlessSkipped(DiscountedPrice, result?.DiscountedPrice ?? (Setting.Mode == DiscountMode.TargetPrice ? Setting.Value : null), skip);

            // Negatif iskontolu fiyat ya da %100 üstü iskonto mantıksız: uyarı olarak göster.
            DiscountedPrice.SetDomainError(result is { DiscountedPrice: < 0 } ? "İskontolu fiyat negatif." : null);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private static void ShowUnlessSkipped(NumericInput input, decimal? value, NumericInput? skip)
    {
        if (!ReferenceEquals(input, skip)) input.Show(value);
    }
}

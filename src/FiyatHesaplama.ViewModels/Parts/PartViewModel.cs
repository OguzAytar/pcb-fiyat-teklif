using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.ViewModels.Parts;

/// <summary>
/// Parça veritabanı tablosunda bir satır (düzenlenebilir). Geçerli her düzenlemede <see cref="Changed"/> tetiklenir;
/// sayfa da <see cref="ToPart"/> ile kaydı Workspace'e yazar. Geçersiz metin (ör. "abc" fiyat) kaydedilmez, alan kırmızı olur.
/// </summary>
public sealed partial class PartViewModel : ObservableObject
{
    private bool _isLoading;

    public PartViewModel(Part part)
    {
        Id = part.Id;
        UnitPrice.Edited += (_, _) => RaiseChanged();
        MinimumOrderQuantity.Edited += (_, _) => RaiseChanged();
        OrderMultiple.Edited += (_, _) => RaiseChanged();
        Load(part);
    }

    public Guid Id { get; }

    public event EventHandler? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Key))]
    private string _value = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Key))]
    private string _package = "";

    [ObservableProperty] private string _ozdisanCode = "";
    [ObservableProperty] private string _manufacturer = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private PartMatchType _matchType;
    [ObservableProperty] private string _note = "";

    /// <summary>Tek fiyat (TRY/adet, KDV hariç). Kademe girilmişse kademe öncelikli (bölüm 17).</summary>
    public NumericInput UnitPrice { get; } = new(NumericKind.Number, allowEmpty: true);

    public NumericInput MinimumOrderQuantity { get; } = new(NumericKind.Integer);
    public NumericInput OrderMultiple { get; } = new(NumericKind.Integer);

    [ObservableProperty]
    private string _priceBreaksText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _priceBreaksError;

    /// <summary>Kaç BOM satırında kullanılıyor (tüm ürünler).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnused))]
    private int _usageCount;

    /// <summary>Aynı anahtar veritabanında birden çok kez var (yalnızca ilki eşleşir).</summary>
    [ObservableProperty]
    private bool _isDuplicateKey;

    public string Key => PartKey.Create(Value, Package);

    public bool IsUnused => UsageCount == 0;

    public bool HasError => PriceBreaksError is not null || !UnitPrice.IsValid
                            || !MinimumOrderQuantity.IsValid || !OrderMultiple.IsValid;

    public static IReadOnlyList<PartMatchType> MatchTypes { get; } = Enum.GetValues<PartMatchType>();

    public void Load(Part part)
    {
        _isLoading = true;
        try
        {
            Value = part.Value;
            Package = part.Package;
            OzdisanCode = part.OzdisanCode;
            Manufacturer = part.Manufacturer;
            Description = part.Description;
            MatchType = part.MatchType;
            Note = part.Note;
            UnitPrice.Show(part.UnitPrice);
            MinimumOrderQuantity.Show(part.MinimumOrderQuantity);
            OrderMultiple.Show(part.OrderMultiple);
            PriceBreaksText = PriceBreakText.Format(part.PriceBreaks);
            PriceBreaksError = null;
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>Geçerli alanlardan parça kaydı. Çağırmadan önce <see cref="HasError"/> kontrol edilmeli.</summary>
    public Part ToPart()
    {
        PriceBreakText.TryParse(PriceBreaksText, out var breaks, out _);
        return new Part
        {
            Id = Id,
            Value = Value.Trim(),
            Package = Package.Trim(),
            OzdisanCode = OzdisanCode.Trim(),
            Manufacturer = Manufacturer.Trim(),
            Description = Description.Trim(),
            MatchType = MatchType,
            Note = Note,
            UnitPrice = UnitPrice.Value,
            MinimumOrderQuantity = Math.Max(1, (int)(MinimumOrderQuantity.Value ?? 1)),
            OrderMultiple = Math.Max(1, (int)(OrderMultiple.Value ?? 1)),
            PriceBreaks = breaks,
        };
    }

    partial void OnValueChanged(string value) => RaiseChanged();
    partial void OnPackageChanged(string value) => RaiseChanged();
    partial void OnOzdisanCodeChanged(string value) => RaiseChanged();
    partial void OnManufacturerChanged(string value) => RaiseChanged();
    partial void OnDescriptionChanged(string value) => RaiseChanged();
    partial void OnMatchTypeChanged(PartMatchType value) => RaiseChanged();
    partial void OnNoteChanged(string value) => RaiseChanged();

    partial void OnPriceBreaksTextChanged(string value)
    {
        if (_isLoading) return;
        PriceBreaksError = PriceBreakText.TryParse(value, out _, out var error) ? null : error;
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (_isLoading) return;
        OnPropertyChanged(nameof(HasError));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

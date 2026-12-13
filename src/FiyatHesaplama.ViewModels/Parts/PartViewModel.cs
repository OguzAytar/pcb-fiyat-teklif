using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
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
    [ObservableProperty] private string _manufacturerPartNumber = "";
    [ObservableProperty] private string _tolerance = "";
    [ObservableProperty] private string _rating = "";

    /// <summary>"Ana" / "Alt." — yalnızca aynı Değer + Kılıf'ta birden çok kayıt varsa dolu.</summary>
    [ObservableProperty] private string _roleText = "";

    /// <summary>Kaç alternatifi var (aynı anahtar + elle bağlı, geçişli).</summary>
    [ObservableProperty] private int _alternativeCount;

    /// <summary>Tedarikçi fiyatı maliyette kullanılıyorsa etkin TL fiyatı ve kaynağı ("0,6283 · LCSC"); değilse boş.</summary>
    [ObservableProperty] private string _costText = "";

    [ObservableProperty] private PartMatchType _matchType;
    [ObservableProperty] private string _note = "";

    /// <summary>Eş değerler: aynı parçanın BOM'lardaki başka adları, "ARTI; OK; MENU".</summary>
    [ObservableProperty] private string _valueAliasesText = "";

    /// <summary>Bu kılıftaki, başka kayıtla eşleşmeyen her BOM satırı bu kayda bağlanır.</summary>
    [ObservableProperty] private bool _matchAnyValue;

    /// <summary>"13.12.2026" ya da boş (bölüm 18).</summary>
    [ObservableProperty] private string _priceDateText = "";

    /// <summary>Fiyat, yaş uyarı eşiğinden eski (saat simgesi).</summary>
    [ObservableProperty] private bool _isPriceStale;

    /// <summary>Tek fiyat (TRY/adet, KDV hariç). Kademe girilmişse kademe öncelikli (bölüm 17).</summary>
    public NumericInput UnitPrice { get; } = new(NumericKind.Number, allowEmpty: true);

    public NumericInput MinimumOrderQuantity { get; } = new(NumericKind.Integer);
    public NumericInput OrderMultiple { get; } = new(NumericKind.Integer);

    [ObservableProperty]
    private string _priceBreaksText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ErrorText))]
    private string? _priceBreaksError;

    /// <summary>Diğer tedarikçi kodları, tek hücrede: "LCSC: C25804; Mouser: 603-RC0805FR-071KL".</summary>
    [ObservableProperty]
    private string _supplierCodesText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ErrorText))]
    private string? _supplierCodesError;

    /// <summary>Kaç BOM satırında kullanılıyor (tüm ürünler).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnused))]
    private int _usageCount;

    /// <summary>Aynı anahtarda birden çok "ana" kayıt var (belirsiz: yalnızca ilki eşleşir).</summary>
    [ObservableProperty]
    private bool _isDuplicateKey;

    public string Key => PartKey.Create(Value, Package);

    public bool IsUnused => UsageCount == 0;

    public bool HasError => PriceBreaksError is not null || SupplierCodesError is not null || !UnitPrice.IsValid
                            || !MinimumOrderQuantity.IsValid || !OrderMultiple.IsValid;

    /// <summary>Satır kırmızıyken ipucu: hangi hücre neden kaydedilmedi.</summary>
    public string? ErrorText => string.Join("\n", new[] { PriceBreaksError, SupplierCodesError }.OfType<string>()) is { Length: > 0 } t
        ? t + "\nDüzeltilene kadar satır kaydedilmez."
        : null;

    /// <summary>Parça kaydı türleri ("Maliyetsiz" yalnızca BOM satırı durumudur, kayıtta seçilmez).</summary>
    public static IReadOnlyList<PartMatchType> MatchTypes { get; } = [.. Enum.GetValues<PartMatchType>().Where(t => t != PartMatchType.NotCosted)];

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
            ManufacturerPartNumber = part.ManufacturerPartNumber;
            Tolerance = part.Tolerance;
            Rating = part.Rating;
            MatchType = part.MatchType;
            Note = part.Note;
            UnitPrice.Show(part.UnitPrice);
            MinimumOrderQuantity.Show(part.MinimumOrderQuantity);
            OrderMultiple.Show(part.OrderMultiple);
            PriceBreaksText = PriceBreakText.Format(part.PriceBreaks);
            PriceBreaksError = null;
            SupplierCodesText = part.SupplierCodes.ToString();
            ValueAliasesText = part.ValueAliases.ToString();
            MatchAnyValue = part.MatchAnyValue;
            SupplierCodesError = null;
            PriceDateText = part.PriceDate?.ToString("dd.MM.yyyy", TrFormat.Culture) ?? "";
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>
    /// Bu tabloda düzenlenen alanlar <paramref name="original"/> kaydın üzerine yazılır. Başka ekranların alanları
    /// (kritik seviye, raf, fiyat tarihi) korunur. Çağırmadan önce <see cref="HasError"/> kontrol edilmeli.
    /// </summary>
    public Part ToPart(Part original)
    {
        PriceBreakText.TryParse(PriceBreaksText, out var breaks, out _);
        SupplierCodeList.TryParse(SupplierCodesText, out var codes, out _);
        return original with
        {
            Value = Value.Trim(),
            Package = Package.Trim(),
            OzdisanCode = OzdisanCode.Trim(),
            Manufacturer = Manufacturer.Trim(),
            Description = Description.Trim(),
            ManufacturerPartNumber = ManufacturerPartNumber.Trim(),
            Tolerance = Tolerance.Trim(),
            Rating = Rating.Trim(),
            MatchType = MatchType,
            Note = Note,
            UnitPrice = UnitPrice.Value,
            MinimumOrderQuantity = Math.Max(1, (int)(MinimumOrderQuantity.Value ?? 1)),
            OrderMultiple = Math.Max(1, (int)(OrderMultiple.Value ?? 1)),
            PriceBreaks = breaks,
            SupplierCodes = codes,
            ValueAliases = ValueAliasList.Parse(ValueAliasesText).Without(Value),
            MatchAnyValue = MatchAnyValue,
        };
    }

    partial void OnValueChanged(string value) => RaiseChanged();
    partial void OnPackageChanged(string value) => RaiseChanged();
    partial void OnOzdisanCodeChanged(string value) => RaiseChanged();
    partial void OnManufacturerChanged(string value) => RaiseChanged();
    partial void OnDescriptionChanged(string value) => RaiseChanged();
    partial void OnManufacturerPartNumberChanged(string value) => RaiseChanged();
    partial void OnToleranceChanged(string value) => RaiseChanged();
    partial void OnRatingChanged(string value) => RaiseChanged();
    partial void OnMatchTypeChanged(PartMatchType value) => RaiseChanged();
    partial void OnNoteChanged(string value) => RaiseChanged();
    partial void OnValueAliasesTextChanged(string value) => RaiseChanged();
    partial void OnMatchAnyValueChanged(bool value) => RaiseChanged();

    partial void OnSupplierCodesTextChanged(string value)
    {
        if (_isLoading) return;
        SupplierCodesError = SupplierCodeList.TryParse(value, out _, out var error) ? null : error;
        RaiseChanged();
    }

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

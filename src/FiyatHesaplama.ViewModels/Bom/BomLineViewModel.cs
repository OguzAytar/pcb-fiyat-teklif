using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.ViewModels.Bom;

/// <summary>
/// BOM tablosunda bir satır. Düzenlenebilir alanlar: Ref, Value, Ayak izi, Kartta adet, Not.
/// Diğerleri eşleştirme sonucundan gelir ve <see cref="ApplyResult"/> ile güncellenir.
/// Renk View'da <see cref="Status"/>'tan üretilir (ViewModel'de renk yok).
/// </summary>
public sealed partial class BomLineViewModel : ObservableObject
{
    private bool _isLoading;

    public BomLineViewModel(BomLine line)
    {
        Id = line.Id;
        Load(line);
    }

    public Guid Id { get; }

    /// <summary>Kullanıcı bir alanı değiştirdiğinde (yükleme sırasında tetiklenmez).</summary>
    public event EventHandler? Edited;

    // --- düzenlenebilir ---
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _ref = "";
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _footprint = "";
    [ObservableProperty] private int _quantityPerBoard;
    [ObservableProperty] private string _note = "";

    /// <summary>Maliyetsiz satır (test noktası, montaj deliği…): maliyete, ihtiyaca ve stoka girmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAddToParts))]
    private bool _isCostFree;

    /// <summary>Kullanıcı "Maliyetsiz" işaretini değiştirdi (sayfa aynı kılıftakileri de sorabilir). Yüklemede tetiklenmez.</summary>
    public event EventHandler? CostFreeToggled;

    // --- hesaplanan ---
    [ObservableProperty] private string _package = "";
    [ObservableProperty] private PartMatchType _status = PartMatchType.None;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _unitPriceText = "";
    [ObservableProperty] private string _tierText = "";
    [ObservableProperty] private string _lineTotalExclVatText = "";
    [ObservableProperty] private string _lineTotalInclVatText = "";
    [ObservableProperty] private string _partCode = "";
    [ObservableProperty] private string _manufacturer = "";
    [ObservableProperty] private string _description = "";

    /// <summary>Ürün düzeyinde onaylı alternatif (kalıcı). Değer ya da ayak izi elle değişirse temizlenir.</summary>
    public Guid? SubstitutePartId { get; set; }

    /// <summary>Satır, ana kayıt yerine onaylı bir alternatif kullanıyor.</summary>
    [ObservableProperty] private bool _isSubstitute;

    /// <summary>Ana kaydın kaç alternatifi var (0 ise alternatif seçilemez).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlternatives))]
    private int _alternativeCount;

    public bool HasAlternatives => AlternativeCount > 0;

    /// <summary>Eşleşen parça kaydı (fiyatsız olsa bile); yoksa null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAddToParts), nameof(CanOpenPart))]
    private Guid? _partId;

    /// <summary>Kayıt yok: "Parça veritabanına ekle" (Value ve Kılıf otomatik dolar).</summary>
    public bool CanAddToParts => PartId is null && !IsCostFree;

    /// <summary>Kayıt var ama fiyatsız/türsüz olabilir: "Parça kaydını aç".</summary>
    public bool CanOpenPart => PartId is not null;

    public BomLine ToBomLine() => new()
    {
        Id = Id,
        Number = Number,
        Ref = Ref.Trim(),
        Value = Value,
        Footprint = Footprint.Trim(),
        QuantityPerBoard = QuantityPerBoard,
        Note = Note,
        SubstitutePartId = SubstitutePartId,
        IsCostFree = IsCostFree,
    };

    public void Load(BomLine line)
    {
        _isLoading = true;
        try
        {
            Number = line.Number;
            Ref = line.Ref;
            Value = line.Value;
            Footprint = line.Footprint;
            QuantityPerBoard = line.QuantityPerBoard;
            Note = line.Note;
            SubstitutePartId = line.SubstitutePartId;
            IsCostFree = line.IsCostFree;
        }
        finally
        {
            _isLoading = false;
        }
    }

    public void ApplyResult(BomLineResult r)
    {
        PriceDateText = r.Part?.PriceDate is { } d ? $"Fiyat tarihi: {d.ToString("dd.MM.yyyy", TrFormat.Culture)}" : "";
        Package = r.Package;
        Status = r.Status;
        IsSubstitute = r.IsSubstitute;
        StatusText = StatusName(r.Status);
        PartId = r.Part?.Id;
        PartCode = r.Part?.OzdisanCode ?? "";
        Manufacturer = r.Part?.Manufacturer ?? "";
        Description = r.Part?.Description ?? "";

        var unitPrice = r.Price?.UnitPrice ?? r.Part?.UnitPrice;   // "Yok" satırda da kayıttaki fiyat bilgi olarak görünsün
        UnitPriceText = unitPrice is { } u ? TrFormat.Money(u) : "";
        TierText = r.Price switch
        {
            { Tier: { } t, BelowSmallestTier: true } => $"{t.MinQuantity}+ (altında!)",
            { Tier: { } t } => $"{t.MinQuantity}+",
            _ => "",
        };
        var noTotal = r.Status is PartMatchType.None or PartMatchType.NotCosted;
        LineTotalExclVatText = noTotal ? "" : TrFormat.Money(r.LineTotalExclVat);
        LineTotalInclVatText = noTotal ? "" : TrFormat.Money(r.LineTotalInclVat);
    }

    /// <summary>Eşleşen parçanın fiyatı yaş eşiğinden eski (saat simgesi, bölüm 18). Sayfa ayarlar.</summary>
    [ObservableProperty] private bool _isPriceStale;

    /// <summary>"Fiyat tarihi: 13.12.2026" (ipucu).</summary>
    [ObservableProperty] private string _priceDateText = "";

    public static string StatusName(PartMatchType status) => status.DisplayName();

    /// <summary>
    /// Önerilen parçayı satıra bağlar: Value kaydın değeri olur; ayak izinin kılıfı kayıtla uyuşmuyorsa (ya da boşsa)
    /// ayak izi kaydın kılıfı olur. Marka alternatifi seçildiyse satır onu onaylı alternatif olarak kullanır.
    /// Tek değişiklik olarak kaydedilir (alan alan ayrı kayıt ve yeniden hesap yapılmaz).
    /// </summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void UsePart(PartSuggestion? part)
    {
        if (part is null) return;
        _isLoading = true;
        try
        {
            Value = part.Value;
            if (!string.Equals(PartKey.PackageFromFootprint(Footprint), part.Package, StringComparison.OrdinalIgnoreCase))
                Footprint = part.Package;
            SubstitutePartId = part.IsPrimary ? null : part.PartId;
        }
        finally
        {
            _isLoading = false;
        }
        RaiseEdited();
    }

    partial void OnNumberChanged(string value) => RaiseEdited();
    partial void OnRefChanged(string value) => RaiseEdited();
    partial void OnValueChanged(string value) => RaiseKeyEdited();
    partial void OnFootprintChanged(string value) => RaiseKeyEdited();
    partial void OnQuantityPerBoardChanged(int value) => RaiseEdited();
    partial void OnNoteChanged(string value) => RaiseEdited();

    partial void OnIsCostFreeChanged(bool value)
    {
        if (_isLoading) return;
        CostFreeToggled?.Invoke(this, EventArgs.Empty);
        RaiseEdited();
    }

    /// <summary>Parça anahtarı değişti: eski parçanın alternatif onayı artık bu satıra ait değil.</summary>
    private void RaiseKeyEdited()
    {
        if (!_isLoading) SubstitutePartId = null;
        RaiseEdited();
    }

    private void RaiseEdited()
    {
        if (!_isLoading) Edited?.Invoke(this, EventArgs.Empty);
    }
}

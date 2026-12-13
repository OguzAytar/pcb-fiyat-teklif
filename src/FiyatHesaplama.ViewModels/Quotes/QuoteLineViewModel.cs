using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Shared;

namespace FiyatHesaplama.ViewModels.Quotes;

/// <summary>
/// Teklif tablosundaki bir satır. Düzenlenebilir: adet, satır iskontosu (üç alanlı), not.
/// Hesaplanan değerler <see cref="Apply"/> ile dışarıdan verilir; satır kendisi hesap yapmaz.
/// </summary>
public sealed partial class QuoteLineViewModel : ObservableObject
{
    private QuoteLine _line;
    private bool _isLoading;

    public QuoteLineViewModel(QuoteLine line)
    {
        _line = line;
        Quantity = new NumericInput(NumericKind.Integer, line.Quantity);
        Discount = new DiscountEditorViewModel("İskonto (TL/adet)", "İskontolu birim fiyat");
        Discount.Load(line.Discount);
        _note = line.Note;
        _includeTierTable = line.IncludeTierTable;

        Quantity.Edited += (_, _) => OnQuantityEdited();
        Discount.SettingChanged += (_, _) => RaiseChanged();
    }

    public Guid Id => _line.Id;

    public NumericInput Quantity { get; }

    public DiscountEditorViewModel Discount { get; }

    /// <summary>Kullanıcı satırı değiştirdi (adet, iskonto, not); kaydedilmesi için.</summary>
    public event EventHandler? Changed;

    [ObservableProperty] private string _note;

    [ObservableProperty] private bool _isReadOnly;

    /// <summary>"Kademeli fiyat ekle" (bölüm 15): PDF'te ürünün altında adet / birim fiyat tablosu. Toplamı etkilemez.</summary>
    [ObservableProperty] private bool _includeTierTable;

    /// <summary>Onay kutusunun ipucu: işaretliyse kademe önizlemesi ("5 adet: 3.494,86 · …"), değilse açıklama.</summary>
    [ObservableProperty] private string _tierPreview = TierHint;

    private const string TierHint =
        "Kademeli fiyat ekle: müşteri PDF'inde ürünün altında adet / birim fiyat tablosu çıkar. Teklif toplamını etkilemez.";

    // ------------------------------------------------------------ hesaplanan (salt okunur)

    [ObservableProperty] private string _productName = "";
    [ObservableProperty] private string _unitCostText = "";
    [ObservableProperty] private string _unitPriceExclVatText = "";
    [ObservableProperty] private string _unitPriceInclVatText = "";
    [ObservableProperty] private string _discountedUnitPriceText = "";
    [ObservableProperty] private string _lineTotalText = "";
    [ObservableProperty] private string _lineCostText = "";
    [ObservableProperty] private string _effectiveMarginText = "";
    [ObservableProperty] private MarginLevel _marginLevel;

    /// <summary>Satır hesaplanamıyorsa nedeni (kırmızı).</summary>
    [ObservableProperty] private string? _error;

    /// <summary>Bilgi: adet ürünün kendi adedinden farklı, birim fiyat değişti (bölüm 11).</summary>
    [ObservableProperty] private string? _info;

    /// <summary>Uyarı: ürünün BOM'unda fiyatsız satır var.</summary>
    [ObservableProperty] private string? _warning;

    /// <summary>Satırın güncel tanımı (kayıt için).</summary>
    public QuoteLine ToLine() => _line with
    {
        Quantity = (int)(Quantity.Value ?? _line.Quantity),
        Discount = Discount.Setting,
        Note = Note,
        IncludeTierTable = IncludeTierTable,
    };

    /// <summary>Kaydedilmiş satır tanımını yükler (dışarıdan değişti); kullanıcı olayı tetiklemez.</summary>
    public void Load(QuoteLine line)
    {
        _isLoading = true;
        try
        {
            _line = line;
            if (Quantity.Value != line.Quantity) Quantity.Show(line.Quantity);
            if (Discount.Setting != line.Discount) Discount.Load(line.Discount);
            Note = line.Note;
            IncludeTierTable = line.IncludeTierTable;
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>Hesap sonucunu gösterir.</summary>
    public void Apply(QuoteLinePricing pricing, bool isReadOnly)
    {
        IsReadOnly = isReadOnly;
        Quantity.IsReadOnly = isReadOnly;
        Discount.IsReadOnly = isReadOnly;

        Error = pricing.Error;
        TierPreview = pricing.Tiers.Count == 0
            ? TierHint
            : "PDF'te çıkacak (KDV dahil, iskontosuz): " +
              string.Join(" · ", pricing.Tiers.Select(t => $"{t.Quantity} adet: {TrFormat.Money(t.UnitPriceInclVat)}"));
        var warnings = new List<string>();
        if (pricing.UnpricedBomLines > 0) warnings.Add($"BOM'da {pricing.UnpricedBomLines} fiyatsız satır");
        if (pricing.ManualShippingAtOtherQuantity)
            warnings.Add($"Elle girilen malzeme kargosu {pricing.ProductQuantity} adet içindi; bu adette kontrol edin");
        Warning = warnings.Count == 0 ? null : string.Join(" · ", warnings);

        if (pricing.Values is not { } v)
        {
            UnitCostText = UnitPriceExclVatText = UnitPriceInclVatText = DiscountedUnitPriceText = "";
            LineTotalText = LineCostText = EffectiveMarginText = "";
            Info = null;
            Discount.UpdatePrice(null);
            return;
        }

        ProductName = v.ProductName;
        UnitCostText = TrFormat.Money(v.UnitCost);
        UnitPriceExclVatText = TrFormat.Money(v.UnitPriceExclVat);
        UnitPriceInclVatText = TrFormat.Money(v.UnitPriceInclVat);
        DiscountedUnitPriceText = TrFormat.Money(v.DiscountedUnitPrice);
        LineTotalText = TrFormat.Money(v.LineTotalInclVat);
        LineCostText = TrFormat.Money(v.LineCost);
        Discount.UpdatePrice(v.UnitPriceInclVat);

        var margin = pricing.Margin;
        MarginLevel = margin?.Level ?? MarginLevel.Ok;
        EffectiveMarginText = margin switch
        {
            null => "",
            { Level: MarginLevel.Loss } => "ZARAR",
            { EffectiveMargin: { } m } => TrFormat.Percent(m),
            _ => "",
        };

        Info = pricing.QuantityDiffersFromProduct
            ? $"{pricing.ProductQuantity} adette {TrFormat.Money(pricing.ProductUnitPriceInclVat!.Value)} → " +
              $"{v.Quantity} adette {TrFormat.Money(v.UnitPriceInclVat)}"
            : null;
    }

    /// <summary>Ürün adını, satır hesaplanamasa da gösterebilmek için (ör. "Ürün bulunamadı").</summary>
    public void SetFallbackName(string name)
    {
        if (string.IsNullOrEmpty(ProductName)) ProductName = name;
    }

    partial void OnNoteChanged(string value)
    {
        if (!_isLoading) RaiseChanged();
    }

    partial void OnIncludeTierTableChanged(bool value)
    {
        if (!_isLoading) RaiseChanged();
    }

    private void OnQuantityEdited()
    {
        if (Quantity.Value is not { } q || !Quantity.IsValid) return;
        Quantity.SetDomainError(q <= 0 ? "Adet 0'dan büyük olmalı." : null);
        if (q > 0) RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (!_isLoading) Changed?.Invoke(this, EventArgs.Empty);
    }
}

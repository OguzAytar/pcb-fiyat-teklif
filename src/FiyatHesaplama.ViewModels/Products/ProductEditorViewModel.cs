using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Shared;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Presentation;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Products;

/// <summary>Adet–fiyat tablosunda bir kademe (gösterim, bölüm 15).</summary>
public sealed record QuantityRow(int Quantity, string UnitCost, string PriceExclVat, string PriceInclVat, string Difference, bool IsOwnQuantity);

/// <summary>
/// Seçili ürünün editörü: girdiler (mavi), hesap adımları (gri), iskonto ve marj analizi.
/// Girdi değişince: geçerliyse Workspace'e yazılır → Workspace.Changed → <see cref="Recalculate"/> (canlı güncelleme).
/// </summary>
public sealed partial class ProductEditorViewModel : ObservableObject, IDisposable
{
    private readonly Workspace _workspace;
    private readonly Dictionary<string, LabeledInput> _inputsByField;

    public ProductEditorViewModel(Product product, Workspace workspace)
    {
        _workspace = workspace;
        ProductId = product.Id;
        _name = product.Name;
        _revision = product.Revision;

        var i = product.Inputs;
        Inputs =
        [
            Field(nameof(ProductInputs.Margin), "Kâr marjı", "%", NumericKind.Percent, i.Margin),
            Field(nameof(ProductInputs.Quantity), "Hesap adedi (önizleme)", "kart · teklif kendi adediyle hesaplanır", NumericKind.Integer, i.Quantity),
            Field(nameof(ProductInputs.PcbUnitPriceUsd), "PCB birim fiyatı", "USD/kart, KDV hariç", NumericKind.Number, i.PcbUnitPriceUsd),
            Field(nameof(ProductInputs.PcbFixedCost), "PCB sabit gider (stencil, kurulum)", "TRY/sipariş", NumericKind.Money, i.PcbFixedCost),
            Field(nameof(ProductInputs.PcbShipping), "PCB kargo + gümrük", "TRY/sipariş", NumericKind.Money, i.PcbShipping),
            Field(nameof(ProductInputs.AssemblyPerBoard), "Montaj / işçilik", "TRY/kart", NumericKind.Money, i.AssemblyPerBoard),
            Field(nameof(ProductInputs.TestPerBoard), "Test / programlama", "TRY/kart", NumericKind.Money, i.TestPerBoard),
            Field(nameof(ProductInputs.UnmatchedEstimatePerBoard), "Eşleşmeyen malzemeler tahmini", "TRY/kart, KDV hariç", NumericKind.Money, i.UnmatchedEstimatePerBoard),
            Field(nameof(ProductInputs.PackagingPerBoard), "Ambalaj + müşteriye kargo", "TRY/kart", NumericKind.Money, i.PackagingPerBoard),
            Field(nameof(ProductInputs.MaterialShippingManual), "Malzeme kargosu (elle)", "TRY/sipariş · boş = kural", NumericKind.Money, i.MaterialShippingManual, allowEmpty: true),
        ];
        _inputsByField = Inputs.ToDictionary(f => f.Field);

        Discount.Load(product.Discount);
        Discount.SettingChanged += (_, _) => Save(p => p with { Discount = Discount.Setting });

        Scenarios = new ScenarioCompareViewModel(workspace, ProductId);
        _workspace.Changed += OnWorkspaceChanged;
        Recalculate();
    }

    public Guid ProductId { get; }

    public IReadOnlyList<LabeledInput> Inputs { get; }

    public DiscountEditorViewModel Discount { get; } = new();

    /// <summary>"Senaryo karşılaştır" paneli (bölüm 9).</summary>
    public ScenarioCompareViewModel Scenarios { get; }

    /// <summary>Hesap adımları (bölüm başlıklarıyla).</summary>
    public ObservableCollection<ResultRow> Results { get; } = [];

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _revision;

    /// <summary>Sarı uyarı: fiyatsız BOM satırı varsa (bölüm 9).</summary>
    [ObservableProperty]
    private string? _warning;

    /// <summary>Saat uyarısı: BOM'da fiyatı eski parça var (bölüm 18).</summary>
    [ObservableProperty]
    private string? _stalePriceWarning;

    /// <summary>Genel Varsayımlar'da "Adet–fiyat tablosunu göster" açık mı (bölüm 15).</summary>
    [ObservableProperty]
    private bool _showQuantityTable;

    /// <summary>Kademe tablosu. Temel fiyat DEĞİLDİR; ürün fiyatı her zaman kendi adediyle hesaplanır.</summary>
    public ObservableCollection<QuantityRow> QuantityRows { get; } = [];

    /// <summary>Kırmızı hata: hesap yapılamıyor (ör. adet 0).</summary>
    [ObservableProperty]
    private string? _error;

    // --- Marj analizi (bölüm 16) ---
    [ObservableProperty] private string _effectiveMarginText = "—";
    [ObservableProperty] private string _unitProfitText = "—";
    [ObservableProperty] private string _orderProfitText = "—";
    [ObservableProperty] private string _breakEvenText = "—";
    [ObservableProperty] private string _minimumMarginPriceText = "—";
    [ObservableProperty] private MarginLevel? _marginLevel;

    // --- Özet şeridi: ekranın cevabı (liste fiyatı, maliyet, sipariş toplamı) ---
    [ObservableProperty] private string _priceInclVatText = "—";
    [ObservableProperty] private string _priceExclVatText = "—";
    [ObservableProperty] private string _unitCostText = "—";
    [ObservableProperty] private string _orderTotalText = "—";

    /// <summary>Birim satış fiyatının (KDV hariç) nereye gittiği: maliyet kalemleri ve kâr. Oran çubuğu ve açıklaması bundan çizilir.</summary>
    public ObservableCollection<ChartSegment> CostBreakdown { get; } = [];

    /// <summary>Son hesap sonucu (karşılaştırma ve testler için).</summary>
    public ProductPricing? Pricing { get; private set; }

    partial void OnNameChanged(string value)
    {
        var name = value.Trim();
        if (name.Length > 0) Save(p => p with { Inputs = p.Inputs with { Name = name } });
    }

    partial void OnRevisionChanged(string value) => Save(p => p with { Revision = value.Trim() });

    private LabeledInput Field(string field, string label, string unit, NumericKind kind, decimal? value, bool allowEmpty = false)
    {
        var input = new NumericInput(kind, value, allowEmpty);
        input.Edited += (_, _) => OnInputEdited();
        return new LabeledInput(field, label, unit, input);
    }

    /// <summary>Bir girdi değişti: hepsi geçerliyse ürün güncellenir (geçersiz metin kaydedilmez, son geçerli değer kalır).</summary>
    private void OnInputEdited()
    {
        if (Inputs.Any(f => !f.Input.IsValid)) return;

        decimal V(string field) => _inputsByField[field].Input.Value ?? 0m;
        Save(p => p with
        {
            Inputs = p.Inputs with
            {
                Margin = V(nameof(ProductInputs.Margin)),
                Quantity = (int)V(nameof(ProductInputs.Quantity)),
                PcbUnitPriceUsd = V(nameof(ProductInputs.PcbUnitPriceUsd)),
                PcbFixedCost = V(nameof(ProductInputs.PcbFixedCost)),
                PcbShipping = V(nameof(ProductInputs.PcbShipping)),
                AssemblyPerBoard = V(nameof(ProductInputs.AssemblyPerBoard)),
                TestPerBoard = V(nameof(ProductInputs.TestPerBoard)),
                UnmatchedEstimatePerBoard = V(nameof(ProductInputs.UnmatchedEstimatePerBoard)),
                PackagingPerBoard = V(nameof(ProductInputs.PackagingPerBoard)),
                MaterialShippingManual = _inputsByField[nameof(ProductInputs.MaterialShippingManual)].Input.Value,
            },
        });
    }

    private void Save(Func<Product, Product> update) => _workspace.UpdateProduct(ProductId, update, this);

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs e)
    {
        // Yalnızca BAŞKA bir ürün değiştiyse bu ürünün sonucu etkilenmez. Diğer her durumda
        // (bu ürün — BOM ekranından gelenler dahil —, varsayımlar, parça kataloğu) yeniden hesapla.
        var onlyAnotherProduct = e.Kind == WorkspaceChangeKind.Product && e.ProductId != ProductId;
        if (!onlyAnotherProduct) Recalculate();
    }

    /// <summary>Hesabı yeniler ve tüm gösterimleri günceller. Girdi metinlerine dokunmaz.</summary>
    public void Recalculate()
    {
        var product = _workspace.FindProduct(ProductId);
        if (product is null) return;

        var pricing = _workspace.Price(product);
        Pricing = pricing;

        // Alan hataları (kırmızı çerçeve): hesap katmanının doğrulaması alan adlarıyla eşleşir.
        foreach (var field in Inputs)
            field.Input.SetDomainError(pricing.Issues.FirstOrDefault(i => i.Field == field.Field)?.Message);

        Error = pricing.HasErrors
            ? "Hesap yapılamıyor: " + string.Join(" ", pricing.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message))
            : null;

        var unpriced = pricing.Bom.Summary.UnpricedCount;
        Warning = unpriced > 0 ? $"{unpriced} BOM satırı fiyatsız, maliyet eksik olabilir." : null;

        _inputsByField[nameof(ProductInputs.PcbUnitPriceUsd)].Hint =
            pricing.Cost is { } c ? $"= {TrFormat.Money(c.PcbUnitPriceTry)} TRY/kart (kur {TrFormat.Rate(_workspace.Assumptions.UsdTry)})" : null;

        var stale = _workspace.StalePartsOf(product);
        StalePriceWarning = stale.Count > 0
            ? $"{stale.Count} parçanın fiyatı {_workspace.Assumptions.PriceAgeWarningDays} günden eski: " +
              string.Join(", ", stale.Take(5).Select(p => p.Value)) + (stale.Count > 5 ? " …" : "")
            : null;

        RebuildResults(pricing);
        RebuildQuantityTable(product);
        Scenarios.Recalculate();                 // BOM, parça fiyatı veya varsayım değişince senaryolar da yenilenir
        Discount.UpdatePrice(pricing.Cost?.PriceInclVat);
        UpdateMargin(pricing.Margin);
        UpdateSummary(pricing.Cost);
    }

    private void RebuildResults(ProductPricing pricing)
    {
        Results.Clear();
        foreach (var section in PricingRows.All.Where(r => !r.IsInput).GroupBy(r => r.Section))
        {
            Results.Add(ResultRow.Header(section.Key));
            foreach (var row in section)
                Results.Add(new ResultRow(row.Label, PricingRows.Format(row.Value(pricing), row.Format), row.Unit,
                    row.Emphasis, row.Tag?.Invoke(pricing)));
        }
    }

    private void RebuildQuantityTable(Product product)
    {
        var a = _workspace.Assumptions;
        ShowQuantityTable = a.ShowQuantityTable;
        QuantityRows.Clear();
        if (!a.ShowQuantityTable) return;   // kapalıyken her kademe için BOM yeniden fiyatlanmasın

        var quantities = a.QuantityTiers.Values.Append(product.Inputs.Quantity);   // kendi adedi de satır olarak
        foreach (var r in QuantityPriceTable.Build(product, _workspace.Catalog, a, quantities))
        {
            var diff = r.DifferenceFromOwn is { } d && !r.IsOwnQuantity ? (d > 0 ? "+" : "") + TrFormat.Percent(d) : "";
            QuantityRows.Add(new QuantityRow(r.Quantity, TrFormat.Money(r.UnitCost), TrFormat.Money(r.PriceExclVat),
                TrFormat.Money(r.PriceInclVat), diff, r.IsOwnQuantity));
        }
    }

    private void UpdateSummary(CostResult? cost)
    {
        PriceInclVatText = cost is null ? "—" : TrFormat.Money(cost.PriceInclVat);
        PriceExclVatText = cost is null ? "—" : TrFormat.Money(cost.PriceExclVat);
        UnitCostText = cost is null ? "—" : TrFormat.Money(cost.TotalCost);
        OrderTotalText = cost is null ? "—" : TrFormat.Money(cost.SalesTotalInclVat);

        CostBreakdown.Clear();
        if (cost is null) return;
        foreach (var segment in ChartSegment.Build(
                 [
                     ("Malzeme", cost.CostMaterial + cost.CostMaterialShippingSpread, "material"),
                     ("PCB", cost.CostPcb + cost.CostPcbFixedAndShippingSpread, "pcb"),
                     ("Montaj", cost.CostAssembly, "labor"),
                     ("Test", cost.CostTest, "test"),
                     ("Ambalaj ve kargo", cost.CostPackaging, "pack"),
                     ("Görünmeyen gider", cost.HiddenCost, "hidden"),
                     ("Kâr", cost.PriceExclVat - cost.TotalCost, "profit"),
                 ], TrFormat.Money))
            CostBreakdown.Add(segment);
    }

    private void UpdateMargin(MarginResult? m)
    {
        MarginLevel = m?.Level;
        EffectiveMarginText = m?.EffectiveMargin is { } em ? TrFormat.Percent(em) : "—";
        UnitProfitText = m is null ? "—" : TrFormat.Money(m.UnitProfit);
        OrderProfitText = m is null ? "—" : TrFormat.Money(m.OrderProfit);
        BreakEvenText = m is null ? "—" : TrFormat.Money(m.BreakEvenPriceInclVat);
        MinimumMarginPriceText = m?.MinimumMarginPriceInclVat is { } mp
            ? $"{TrFormat.Money(mp)} (min. marj {TrFormat.Percent(_workspace.Assumptions.MinimumMarginWarning)})"
            : "—";
    }

    public void Dispose() => _workspace.Changed -= OnWorkspaceChanged;
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Shared;

namespace FiyatHesaplama.ViewModels.Inventory;

/// <summary>Kaynak listesindeki bir teklif (çoklu seçim).</summary>
public sealed partial class QuoteChoice(Guid id, string title, QuoteStatus status) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Title { get; } = title;
    public QuoteStatus Status { get; } = status;
    public string StatusText => QuoteWorkflow.DisplayName(Status);

    [ObservableProperty] private bool _isSelected;
}

/// <summary>İhtiyaç listesindeki bir satır (gösterim).</summary>
public sealed record RequirementRow(
    string OzdisanCode, string Value, string Package, string Manufacturer,
    int Gross, int Stock, int Reserved, int Available, int Net, int Moq, int Multiple, int ToBuy, int Excess,
    string UnitPrice, string Amount, string UsedIn, bool CoveredByStock, bool HasExcess, bool IsNegativeAvailable,
    string AlternativesInStock = "", string OtherCodes = "");

/// <summary>
/// "Malzeme İhtiyacı" sayfası (prompt.md bölüm 13–14). Kaynak: tek ürün × adet ya da bir/birden çok teklif.
/// Sonuç: parça bazında brüt/net ihtiyaç, MOQ/paket yuvarlaması, satın alma tutarı; eylemler: tedarikçi sepeti (Özdisan, LCSC…),
/// Excel listesi ve "satın alındı" (giriş hareketleri).
/// </summary>
public sealed partial class RequirementsPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;
    private readonly QuoteBook _quotes;
    private readonly InventoryBook _inventory;
    private readonly MaterialPlanner _planner;
    private readonly IRequirementExporter _exporter;
    private readonly IFilePickerService _files;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _clock;
    private RequirementResult? _result;
    private bool _isRebuildingChoices;
    private bool _suppressRecalculate;

    public RequirementsPageViewModel(Workspace workspace, QuoteBook quotes, InventoryBook inventory, MaterialPlanner planner,
        IRequirementExporter exporter, IFilePickerService files, IDialogService dialogs, TimeProvider clock)
        : base("Malzeme İhtiyacı")
    {
        _workspace = workspace;
        _quotes = quotes;
        _inventory = inventory;
        _planner = planner;
        _exporter = exporter;
        _files = files;
        _dialogs = dialogs;
        _clock = clock;

        Boards = new NumericInput(NumericKind.Integer, 20);
        Boards.Edited += (_, _) => Recalculate();

        var format = inventory.CartFormat;
        _cartCodeHeader = format.CodeHeader;
        _cartQuantityHeader = format.QuantityHeader;
        _cartSeparator = format.Separator;

        _planner.Changed += (_, _) => OnDataChanged();
        OnDataChanged();
    }

    // ------------------------------------------------------------ kaynak seçimi

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuoteMode))]
    private bool _isProductMode = true;

    public bool IsQuoteMode
    {
        get => !IsProductMode;
        set => IsProductMode = !value;
    }

    public ObservableCollection<ProductOption> ProductOptions { get; } = [];

    [ObservableProperty] private ProductOption? _selectedProduct;

    /// <summary>Kart adedi (ürün modu).</summary>
    public NumericInput Boards { get; }

    public ObservableCollection<QuoteChoice> QuoteChoices { get; } = [];

    partial void OnIsProductModeChanged(bool value) => Recalculate();

    partial void OnSelectedProductChanged(ProductOption? value)
    {
        if (!_suppressRecalculate) Recalculate();
    }

    [RelayCommand]
    private void SelectApprovedQuotes()
    {
        _isRebuildingChoices = true;
        foreach (var c in QuoteChoices) c.IsSelected = c.Status == QuoteStatus.Approved;
        _isRebuildingChoices = false;
        IsProductMode = false;
        Recalculate();
    }

    // ------------------------------------------------------------ sonuç

    public ObservableCollection<RequirementRow> Lines { get; } = [];

    public ObservableCollection<UnmatchedBomLine> Unmatched { get; } = [];

    [ObservableProperty] private string _sourceDescription = "";
    [ObservableProperty] private string _totalExclVatText = "";
    [ObservableProperty] private string _totalInclVatText = "";
    [ObservableProperty] private string _shippingText = "";
    [ObservableProperty] private string _excessAmountText = "";
    [ObservableProperty] private string _summaryText = "";

    /// <summary>Uyarılar (fiyatsız alım, kodu olmayan parça). Boşsa gösterilmez.</summary>
    [ObservableProperty] private string? _warning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCartCsvCommand), nameof(ExportCartExcelCommand), nameof(MarkPurchasedCommand))]
    private bool _hasPurchases;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportListCommand))]
    private bool _hasLines;

    public bool HasUnmatched => Unmatched.Count > 0;

    // ------------------------------------------------------------ eylemler

    /// <summary>"Satın alındı" için kaynak (Özdisan sipariş no).</summary>
    [ObservableProperty] private string _orderNumber = "";

    // ------------------------------------------------------------ sepet: tedarikçi

    /// <summary>Sepet çıktısının tedarikçileri: Özdisan + parçaların tedarikçi kodlarında geçenler (LCSC, Mouser…).</summary>
    public ObservableCollection<string> CartSuppliers { get; } = [SupplierCodeList.Ozdisan];

    /// <summary>Sepete hangi tedarikçinin kodları yazılacak.</summary>
    [ObservableProperty] private string _cartSupplier = SupplierCodeList.Ozdisan;

    /// <summary>Liste yeniden kurulurken ComboBox seçimi bir an null yapar; o anda Özdisan varsayılır.</summary>
    private string Supplier => string.IsNullOrWhiteSpace(CartSupplier) ? SupplierCodeList.Ozdisan : CartSupplier;

    partial void OnCartSupplierChanged(string value) => RefreshWarnings();

    private void RebuildCartSuppliers()
    {
        var keep = CartSupplier;
        var suppliers = Part.SuppliersIn(_workspace.Parts);
        if (suppliers.SequenceEqual(CartSuppliers)) return;
        CartSuppliers.Clear();
        foreach (var s in suppliers) CartSuppliers.Add(s);
        CartSupplier = suppliers.FirstOrDefault(s => string.Equals(s, keep, StringComparison.CurrentCultureIgnoreCase)) ?? SupplierCodeList.Ozdisan;
    }

    [ObservableProperty] private string _cartCodeHeader;
    [ObservableProperty] private string _cartQuantityHeader;
    [ObservableProperty] private string _cartSeparator;

    partial void OnCartCodeHeaderChanged(string value) => SaveCartFormat();
    partial void OnCartQuantityHeaderChanged(string value) => SaveCartFormat();
    partial void OnCartSeparatorChanged(string value) => SaveCartFormat();

    [RelayCommand(CanExecute = nameof(HasPurchases))]
    private void ExportCartCsv()
    {
        var cart = SupplierCart.From(_result!.Lines, Supplier);
        var path = _files.SaveFile($"{Supplier} sepeti (CSV)", "CSV dosyası (*.csv)|*.csv", $"{FileSlug(Supplier)}-sepet-{Stamp()}.csv");
        if (path is null) return;
        if (!TryWrite(() => File.WriteAllText(path, cart.ToCsv(_inventory.CartFormat), SupplierCart.Encoding))) return;
        ReportCart(cart, path);
    }

    [RelayCommand(CanExecute = nameof(HasPurchases))]
    private void ExportCartExcel()
    {
        var cart = SupplierCart.From(_result!.Lines, Supplier);
        var path = _files.SaveFile($"{Supplier} sepeti (Excel)", "Excel dosyası (*.xlsx)|*.xlsx", $"{FileSlug(Supplier)}-sepet-{Stamp()}.xlsx");
        if (path is null) return;
        if (!TryWrite(() => _exporter.ExportCart(path, cart, _inventory.CartFormat))) return;
        ReportCart(cart, path);
    }

    [RelayCommand(CanExecute = nameof(HasLines))]
    private void ExportList()
    {
        var path = _files.SaveFile("Malzeme ihtiyacı (Excel)", "Excel dosyası (*.xlsx)|*.xlsx", $"malzeme-ihtiyaci-{Stamp()}.xlsx");
        if (path is null) return;
        if (TryWrite(() => _exporter.ExportList(path, _result!, SourceDescription)))
            _dialogs.ShowInfo("Dışa aktarıldı", $"Liste kaydedildi:\n{path}");
    }

    /// <summary>Alınacak adetler için tek seferde "Giriş" hareketleri (alış fiyatı = birim fiyat, kaynak = sipariş no).</summary>
    [RelayCommand(CanExecute = nameof(HasPurchases))]
    private void MarkPurchased()
    {
        var toBuy = _result!.Lines.Where(l => l.ToBuy > 0).ToList();
        var source = string.IsNullOrWhiteSpace(OrderNumber) ? "Satın alma" : OrderNumber.Trim();
        var message = $"{toBuy.Count} parça için toplam {toBuy.Sum(l => l.ToBuy)} adet 'Giriş' hareketi yazılacak " +
                      $"(kaynak: {source}). MOQ/paket fazlaları da stoğa girer.\n\nDevam edilsin mi?";
        if (!_dialogs.Confirm("Satın alındı olarak işaretle", message)) return;

        var now = _clock.GetLocalNow().DateTime;
        _inventory.Add(toBuy.Select(l => new StockMovement(Guid.NewGuid(), now, l.Part.Id, StockMovementKind.Receipt,
            l.ToBuy, l.UnitPrice, source, "Malzeme ihtiyacından")).ToList());
        OrderNumber = "";
    }

    // ------------------------------------------------------------ hesap

    private void OnDataChanged()
    {
        RebuildProductOptions();
        RebuildQuoteChoices();
        Recalculate();
    }

    private void Recalculate()
    {
        var demands = BuildDemands(out var description);
        SourceDescription = description;
        _result = _planner.Calculate(demands);
        Show(_result);
    }

    private List<Demand> BuildDemands(out string description)
    {
        if (IsProductMode)
        {
            var product = SelectedProduct is null ? null : _workspace.FindProduct(SelectedProduct.Id);
            var boards = Boards.Value is { } b && Boards.IsValid ? (int)b : 0;
            Boards.SetDomainError(boards <= 0 ? "Adet 0'dan büyük olmalı." : null);
            description = product is null ? "Ürün seçilmedi" : $"{boards} × {product.Name}";
            return product is null || boards <= 0 ? [] : [new Demand(product, boards)];
        }

        var selected = QuoteChoices.Where(c => c.IsSelected).Select(c => _quotes.Find(c.Id)).OfType<Quote>().ToList();
        description = selected.Count == 0 ? "Teklif seçilmedi" : string.Join(", ", selected.Select(q => q.Number));
        return selected.SelectMany(q => Demand.FromQuote(q, _workspace.FindProduct)).ToList();
    }

    /// <summary>
    /// Eksik parçanın kullanılabilir stoğu olan alternatifleri: "MAX3485ESA · Maxim (40)". Kullanmak için ürünün
    /// BOM'unda ya da teklifte onay verilir; buradaki liste yalnızca yol gösterir.
    /// </summary>
    private string AlternativesInStock(Core.Bom.Part part, IReadOnlyDictionary<Guid, PartStockStatus> stock) =>
        string.Join(", ", _workspace.Catalog.Alternatives(part)
            .Select(a => (Part: a, Available: stock.GetValueOrDefault(a.Id)?.Available ?? 0))
            .Where(x => x.Available > 0)
            .OrderByDescending(x => x.Available)
            .Select(x => $"{x.Part.Summary} ({x.Available})"));

    private void Show(RequirementResult r)
    {
        Lines.Clear();
        var stock = _planner.StockStatus();
        foreach (var l in r.Lines)
        {
            Lines.Add(new RequirementRow(
                l.Part.OzdisanCode, l.Part.Value, l.Part.Package, l.Part.Manufacturer,
                l.Gross, l.Stock, l.Reserved, l.Available, l.Net, l.Part.MinimumOrderQuantity, l.Part.OrderMultiple,
                l.ToBuy, l.Excess,
                l.UnitPrice is { } p ? TrFormat.Money(p) : "fiyat yok",
                TrFormat.Money(l.Amount), string.Join(", ", l.UsedIn),
                l.CoveredByStock, l.ToBuy > l.Net, l.Available < 0,
                l.Net > 0 ? AlternativesInStock(l.Part, stock) : "", l.Part.SupplierCodes.ToString()));
        }

        Unmatched.Clear();
        foreach (var u in r.Unmatched) Unmatched.Add(u);
        OnPropertyChanged(nameof(HasUnmatched));

        TotalExclVatText = TrFormat.Money(r.TotalExclVat);
        TotalInclVatText = TrFormat.Money(r.TotalInclVat);
        ShippingText = TrFormat.Money(r.ShippingInfo);
        ExcessAmountText = TrFormat.Money(r.ExcessAmount);

        var buying = r.Lines.Count(l => l.ToBuy > 0);
        SummaryText = $"{r.Lines.Count} parça · {r.Lines.Count(l => l.CoveredByStock)} stoktan karşılanıyor · {buying} alınacak";
        HasLines = r.Lines.Count > 0;
        HasPurchases = buying > 0;
        RebuildCartSuppliers();
        RefreshWarnings();
    }

    private void RefreshWarnings()
    {
        if (_result is not { } r) { Warning = null; return; }
        var warnings = new List<string>();
        if (r.UnpricedPurchaseCount > 0) warnings.Add($"{r.UnpricedPurchaseCount} alınacak parçanın fiyatı yok; tutar eksik.");
        var withoutCode = r.Lines.Count(l => l.ToBuy > 0 && l.Part.CodeFor(Supplier).Length == 0);
        if (withoutCode > 0) warnings.Add($"{withoutCode} alınacak parçanın {Supplier} kodu yok; sepete girmez, ayrıca listelenir.");
        if (r.Unmatched.Count > 0) warnings.Add($"{r.Unmatched.Count} BOM satırının parça kaydı yok; ihtiyacı hesaplanamadı (aşağıda).");
        Warning = warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    private void RebuildProductOptions()
    {
        var keepId = SelectedProduct?.Id;
        ProductOptions.Clear();
        foreach (var p in _workspace.ActiveProducts) ProductOptions.Add(new ProductOption(p.Id, p.Name));
        _suppressRecalculate = true;   // çağıran zaten yeniden hesaplar
        SelectedProduct = ProductOptions.FirstOrDefault(o => o.Id == keepId) ?? ProductOptions.FirstOrDefault();
        _suppressRecalculate = false;
    }

    private void RebuildQuoteChoices()
    {
        var selected = QuoteChoices.Where(c => c.IsSelected).Select(c => c.Id).ToHashSet();
        _isRebuildingChoices = true;
        foreach (var c in QuoteChoices) c.PropertyChanged -= OnChoiceChanged;
        QuoteChoices.Clear();
        foreach (var q in _quotes.Quotes.Where(q => q.Status != QuoteStatus.Cancelled))
        {
            var customer = string.IsNullOrWhiteSpace(q.Customer) ? "" : $" · {q.Customer}";
            var choice = new QuoteChoice(q.Id, $"{q.Number}{customer}", q.Status) { IsSelected = selected.Contains(q.Id) };
            choice.PropertyChanged += OnChoiceChanged;
            QuoteChoices.Add(choice);
        }
        _isRebuildingChoices = false;
    }

    private void OnChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isRebuildingChoices || e.PropertyName != nameof(QuoteChoice.IsSelected)) return;
        IsProductMode = false;
        Recalculate();
    }

    // ------------------------------------------------------------ yardımcılar

    private void SaveCartFormat()
    {
        if (string.IsNullOrEmpty(CartSeparator)) return;   // boş ayraç kaydedilmez
        _inventory.CartFormat = new CartExportFormat(CartCodeHeader.Trim(), CartQuantityHeader.Trim(), CartSeparator);
    }

    /// <summary>Dosya adı için: "Özdisan" → "ozdisan", "Direnc.net" → "direnc-net".</summary>
    private static string FileSlug(string supplier)
    {
        var ascii = supplier.ToLowerInvariant()
            .Replace('ö', 'o').Replace('ü', 'u').Replace('ş', 's').Replace('ç', 'c').Replace('ğ', 'g').Replace('ı', 'i');
        var slug = new string(ascii.Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        return slug.Length == 0 ? "tedarikci" : slug;
    }

    private void ReportCart(SupplierCart cart, string path)
    {
        var message = $"{cart.Items.Count} kalem sepete yazıldı:\n{path}";
        if (cart.WithoutCode.Count > 0)
            message += $"\n\n{cart.Supplier} kodu olmadığı için sepete girmeyen {cart.WithoutCode.Count} parça:\n" +
                       string.Join("\n", cart.WithoutCode.Take(15).Select(l => $"• {l.Part.Value} ({l.Part.Package}) × {l.ToBuy}"));
        _dialogs.ShowInfo($"{cart.Supplier} sepeti", message);
    }

    private bool TryWrite(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (IOException ex)
        {
            _dialogs.ShowError("Kaydedilemedi", $"{ex.Message}\n\nDosya Excel'de açıksa kapatıp tekrar deneyin.");
            return false;
        }
    }

    private string Stamp() => _clock.GetLocalNow().ToString("yyyyMMdd-HHmm", TrFormat.Culture);
}

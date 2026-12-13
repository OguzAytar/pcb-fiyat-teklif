using FiyatHesaplama.Core.Pricing;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Products;

/// <summary>Soldaki ürün listesindeki bir satır.</summary>
public sealed partial class ProductListItem(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;

    [ObservableProperty] private string _name = "";

    /// <summary>KDV dahil birim fiyat ya da hata işareti.</summary>
    [ObservableProperty] private string _summary = "";

    [ObservableProperty] private bool _hasWarning;
}

/// <summary>"Ürünler ve Hesap" sayfası: ürün listesi (ekle / kopyala / sil) ve seçili ürünün editörü.</summary>
public sealed partial class ProductsPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;
    private readonly ProductSelection _selection;
    private readonly IDialogService _dialogs;
    private readonly DocumentExports? _exports;

    public ProductsPageViewModel(Workspace workspace, ProductSelection selection, IDialogService dialogs,
        DocumentExports? exports = null)
        : base("Ürünler ve Hesap")
    {
        _exports = exports;
        _workspace = workspace;
        _selection = selection;
        _dialogs = dialogs;

        _workspace.Changed += (_, e) => OnWorkspaceChanged(e);
        _selection.Changed += (_, _) => SyncSelectionFromService();
        RebuildList();
    }

    public ObservableCollection<ProductListItem> Products { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand), nameof(ExportExcelCommand), nameof(ExportPdfCommand))]
    private ProductListItem? _selectedProduct;

    [ObservableProperty]
    private ProductEditorViewModel? _editor;

    public bool IsEmpty => Products.Count == 0;

    partial void OnSelectedProductChanged(ProductListItem? value)
    {
        Editor?.Dispose();
        var product = value is null ? null : _workspace.FindProduct(value.Id);
        Editor = product is null ? null : new ProductEditorViewModel(product, _workspace);
        _selection.ProductId = value?.Id;
    }

    [RelayCommand]
    private void Add()
    {
        var product = _workspace.AddProduct($"Yeni ürün {Products.Count + 1}");
        Select(product.Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Duplicate()
    {
        var copy = _workspace.DuplicateProduct(SelectedProduct!.Id);
        if (copy is not null) Select(copy.Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        var item = SelectedProduct!;
        if (!_dialogs.Confirm("Ürünü sil", $"'{item.Name}' ürünü ve BOM'u silinsin mi? Bu işlem geri alınamaz.")) return;

        var index = Products.IndexOf(item);
        _workspace.DeleteProduct(item.Id);
        if (Products.Count > 0) SelectedProduct = Products[Math.Min(index, Products.Count - 1)];
    }

    private bool HasSelection() => SelectedProduct is not null;

    // ------------------------------------------------------------ dışa aktarma (bölüm 9): seçili ürün

    private bool CanExport() => _exports is not null && SelectedProduct is not null;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private void ExportExcel() => WithSelected(p => _exports!.ProductsExcel([p], p.Product.Name));

    [RelayCommand(CanExecute = nameof(CanExport))]
    private void ExportPdf() => WithSelected(p => _exports!.ProductsPdf([p], p.Product.Name));

    private void WithSelected(Action<ProductPricing> export)
    {
        if (SelectedProduct is { } item && _workspace.FindProduct(item.Id) is { } product) export(_workspace.Price(product));
    }

    private void Select(Guid id) => SelectedProduct = Products.FirstOrDefault(p => p.Id == id);

    private void SyncSelectionFromService()
    {
        if (_selection.ProductId is { } id && SelectedProduct?.Id != id) Select(id);
    }

    private void OnWorkspaceChanged(WorkspaceChangedEventArgs e)
    {
        if (e.Kind.HasFlag(WorkspaceChangeKind.ProductList) || e.Kind == WorkspaceChangeKind.All)
            RebuildList();
        else
            RefreshSummaries();
    }

    /// <summary>Liste yapısı değişti (ekle/sil/içe aktar): listeyi yeniden kur, seçimi korumaya çalış.</summary>
    private void RebuildList()
    {
        var selectedId = SelectedProduct?.Id ?? _selection.ProductId;
        Products.Clear();
        foreach (var p in _workspace.Products) Products.Add(new ProductListItem(p.Id));
        RefreshSummaries();
        OnPropertyChanged(nameof(IsEmpty));

        // Liste öğeleri yeni nesneler olduğu için seçim her durumda yeniden atanır (editör de yenilenir).
        SelectedProduct = Products.FirstOrDefault(p => p.Id == selectedId) ?? Products.FirstOrDefault();
    }

    /// <summary>Ad ve fiyat özetlerini günceller (liste yapısı aynı).</summary>
    private void RefreshSummaries()
    {
        foreach (var item in Products)
        {
            var product = _workspace.FindProduct(item.Id);
            if (product is null) continue;
            var pricing = _workspace.Price(product);
            item.Name = product.Name;
            item.HasWarning = pricing.HasErrors || pricing.Bom.Summary.UnpricedCount > 0;
            item.Summary = pricing.Cost is { } c
                ? $"{TrFormat.Money(c.PriceInclVat)} TL · {c.Quantity} adet"
                : "hesaplanamıyor";
        }
    }
}

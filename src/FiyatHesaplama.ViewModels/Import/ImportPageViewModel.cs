using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Import;

/// <summary>Excel'in kendi hesapladığı değer ile uygulamanın hesabı yan yana.</summary>
public sealed record ParityRow(string Product, string Measure, string Excel, string App, bool Matches);

/// <summary>
/// "Excel'den içe aktar" sayfası. Akış: dosya seç → oku (arka planda) → önizleme + tutarlılık tablosu → onayla → tüm veriyi değiştir.
/// Tutarlılık tablosu, içe aktarılan veriyle uygulamanın Excel'le AYNI sonucu verdiğini gösterir; fark varsa onaydan önce görülür.
/// </summary>
public sealed partial class ImportPageViewModel(
    Workspace workspace, InventoryBook inventory, IWorkbookImporter importer, IFilePickerService files,
    IDialogService dialogs, TimeProvider clock)
    : PageViewModel("Excel'den İçe Aktar")
{
    /// <summary>Karşılaştırma hassasiyeti: Excel önbellek değerleri tam duyarlıklı olduğu için 6 ondalık.</summary>
    private const int ParityDecimals = 6;

    private WorkbookImportResult? _pending;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private string? _filePath;

    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _hasPreview;
    [ObservableProperty] private bool _allMatch;

    public ObservableCollection<string> Warnings { get; } = [];
    public ObservableCollection<ParityRow> Parity { get; } = [];

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        var path = files.OpenFile("Excel çalışma kitabı seç", "Excel dosyaları (*.xlsx;*.xlsm)|*.xlsx;*.xlsm");
        if (path is null) return;

        Clear();
        FilePath = path;
        Summary = "Okunuyor…";
        try
        {
            // ClosedXML okuma birkaç saniye sürebilir: arayüz donmasın. Devam eden kod yine arayüz iş parçacığında çalışır.
            var result = await Task.Run(() => importer.Import(path));
            ShowPreview(result);
        }
        catch (WorkbookImportException ex)
        {
            Clear();
            dialogs.ShowError("Excel okunamadı", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (_pending is null) return;

        var message = $"Mevcut tüm ürünler ({workspace.Products.Count}), parçalar ({workspace.Parts.Count}) ve varsayımlar " +
                      "Excel'deki verilerle DEĞİŞTİRİLECEK. Aynı adlı ürünler ve aynı anahtarlı parçalar kimliklerini korur; " +
                      "böylece stok geçmişi ve taslak teklifler bağlı kalır. Stok geçmişi olan parçalar Excel'de olmasa da silinmez.";
        if (!AllMatch) message += Environment.NewLine + Environment.NewLine + "Dikkat: bazı sonuçlar Excel ile tutmuyor.";
        if (!dialogs.Confirm("İçe aktarmayı onayla", message + Environment.NewLine + Environment.NewLine + "Devam edilsin mi?")) return;

        var current = new WorkspaceData(workspace.Assumptions, workspace.Products, workspace.Parts);
        workspace.ReplaceAll(WorkspaceMerge.PreserveIdentities(
            current, _pending.Data, inventory.PartsWithHistory, DateOnly.FromDateTime(clock.GetLocalNow().Date)));
        dialogs.ShowInfo("İçe aktarıldı",
            $"{_pending.Data.Products.Count} ürün ve {_pending.Data.Parts.Count} parça içe aktarıldı.");
        Clear();
    }

    private bool CanApply() => _pending is not null;

    private void Clear()
    {
        _pending = null;
        FilePath = null;
        Summary = "";
        HasPreview = false;
        AllMatch = false;
        Warnings.Clear();
        Parity.Clear();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void ShowPreview(WorkbookImportResult result)
    {
        _pending = result;
        var data = result.Data;
        Summary = $"{data.Products.Count} ürün ({string.Join(", ", data.Products.Select(p => p.Name))}), " +
                  $"{data.Parts.Count} parça, {data.Products.Sum(p => p.Bom.Count)} BOM satırı okundu.";

        foreach (var w in result.Warnings) Warnings.Add(w);
        foreach (var row in BuildParity(result)) Parity.Add(row);

        AllMatch = Parity.All(r => r.Matches);
        HasPreview = true;
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Saf fonksiyon (test edilebilir): içe aktarılan veriyi fiyatlayıp Excel'in değerleriyle karşılaştırır.</summary>
    public static IReadOnlyList<ParityRow> BuildParity(WorkbookImportResult result)
    {
        var catalog = new PartCatalog(result.Data.Parts);
        var rows = new List<ParityRow>();

        foreach (var excel in result.ExcelValues)
        {
            var product = result.Data.Products.FirstOrDefault(p => p.Name == excel.ProductName);
            if (product is null) continue;

            var pricing = ProductPricingService.Price(product, catalog, result.Data.Assumptions);
            rows.Add(Row(product.Name, "BOM malzeme", excel.BomPricedTotal, pricing.Bom.Summary.PricedTotal));
            rows.Add(Row(product.Name, "Toplam maliyet", excel.TotalCost, pricing.Cost?.TotalCost));
            rows.Add(Row(product.Name, "Satış fiyatı (KDV dahil)", excel.PriceInclVat, pricing.Cost?.PriceInclVat));
        }

        return rows;
    }

    private static ParityRow Row(string product, string measure, decimal? excel, decimal? app)
    {
        // Excel değeri okunamadıysa karşılaştırılacak bir şey yok: uyumsuz sayılmaz.
        var matches = excel is null
                      || (app is not null && TrFormat.Round(excel.Value, ParityDecimals) == TrFormat.Round(app.Value, ParityDecimals));
        return new ParityRow(product, measure,
            excel is { } e ? TrFormat.Money(e) : "—",
            app is { } a ? TrFormat.Money(a) : "hesaplanamadı",
            matches);
    }
}

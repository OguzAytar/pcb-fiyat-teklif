using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Shared;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Bom;

/// <summary>
/// BOM sayfası (prompt.md bölüm 7): seçili ürünün malzeme satırları, eşleştirme sonucu ve özetler.
/// Satır düzenlemeleri anında Workspace'e yazılır; ürün ekranı ve karşılaştırma canlı güncellenir.
/// </summary>
public sealed partial class BomPageViewModel : PageViewModel, IRecipient<OpenBomRequestedMessage>
{
    private readonly Workspace _workspace;
    private readonly ProductSelection _selection;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _files;
    private readonly IMessenger _messenger;
    private readonly MaterialPlanner? _planner;

    public BomPageViewModel(Workspace workspace, ProductSelection selection, IDialogService dialogs,
        IFilePickerService files, IMessenger messenger, MaterialPlanner? planner = null) : base("BOM")
    {
        _planner = planner;
        if (planner is not null) planner.Changed += (_, _) => RefreshChoices();   // stok/rezervasyon değişti
        _workspace = workspace;
        _selection = selection;
        _dialogs = dialogs;
        _files = files;
        _messenger = messenger;
        messenger.RegisterAll(this);

        _workspace.Changed += (_, e) => OnWorkspaceChanged(e);
        _selection.Changed += (_, _) => SelectedProduct = Products.FirstOrDefault(p => p.Id == _selection.ProductId);
        RebuildProductOptions();
    }

    public ObservableCollection<ProductOption> Products { get; } = [];

    /// <summary>Tüm satırlar (düzenleme buradan).</summary>
    public ObservableCollection<BomLineViewModel> Lines { get; } = [];

    /// <summary>Görünen satırlar (filtre uygulanmış).</summary>
    public ObservableCollection<BomLineViewModel> VisibleLines { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddLineCommand), nameof(ImportKiCadCommand))]
    private ProductOption? _selectedProduct;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteLineCommand))]
    private BomLineViewModel? _selectedLine;

    partial void OnSelectedLineChanged(BomLineViewModel? value) => RefreshChoices();

    /// <summary>Seçili satırın parçası için seçenekler: ana kayıt ve alternatifleri (stok ve fiyatla).</summary>
    public ObservableCollection<SubstituteChoice> LineChoices { get; } = [];

    [ObservableProperty] private string _lineChoicesTitle = "";
    [ObservableProperty] private string _lineChoicesHint = "";

    /// <summary>Yalnızca fiyatsız ("Yok") satırları göster.</summary>
    [ObservableProperty]
    private bool _onlyUnpriced;

    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string? _warning;

    partial void OnSelectedProductChanged(ProductOption? value)
    {
        if (value is not null) _selection.ProductId = value.Id;
        LoadLines();
    }

    partial void OnOnlyUnpricedChanged(bool value) => ApplyFilter();

    // ------------------------------------------------------------------ komutlar

    private bool HasProduct() => SelectedProduct is not null;

    [RelayCommand(CanExecute = nameof(HasProduct))]
    private void AddLine()
    {
        var line = new BomLineViewModel(new BomLine { Number = (Lines.Count + 1).ToString(), QuantityPerBoard = 1 });
        Attach(line);
        Lines.Add(line);
        OnlyUnpriced = false;
        ApplyFilter();
        SaveLines();
        SelectedLine = line;
    }

    [RelayCommand(CanExecute = nameof(CanDeleteLine))]
    private void DeleteLine()
    {
        var line = SelectedLine!;
        if (!_dialogs.Confirm("Satırı sil", $"'{line.Ref} {line.Value}' satırı silinsin mi?")) return;
        Lines.Remove(line);
        VisibleLines.Remove(line);
        SaveLines();
    }

    private bool CanDeleteLine() => SelectedLine is not null;

    /// <summary>KiCad BOM CSV'sini okur ve karşılaştırma ekranını açar; karar orada verilir.</summary>
    [RelayCommand(CanExecute = nameof(HasProduct))]
    private void ImportKiCad()
    {
        var path = _files.OpenFile("KiCad BOM dosyası seç", "KiCad BOM (*.csv)|*.csv|Tüm dosyalar|*.*");
        if (path is null) return;

        KiCadBomParseResult result;
        try
        {
            result = KiCadBomCsvParser.Parse(File.ReadAllText(path));
        }
        catch (IOException ex)
        {
            _dialogs.ShowError("BOM okunamadı", ex.Message);
            return;
        }

        if (result.Lines.Count == 0)
        {
            _dialogs.ShowError("BOM okunamadı", string.Join(Environment.NewLine, result.Warnings));
            return;
        }

        // Doğrudan yazılmaz: önce revizyon karşılaştırması gösterilir (bölüm 19).
        if (_workspace.FindProduct(SelectedProduct!.Id) is not { } product) return;
        var comparison = new BomComparisonViewModel(_workspace, product, result.Lines, Path.GetFileName(path), result.Warnings);
        comparison.Closed += OnComparisonClosed;
        Comparison = comparison;
    }

    /// <summary>Açık BOM karşılaştırması (bölüm 19); null ise kapalı. View bunu sayfanın üstünde panel olarak gösterir.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComparing))]
    private BomComparisonViewModel? _comparison;

    public bool IsComparing => Comparison is not null;

    private void OnComparisonClosed(object? sender, BomComparisonClosedEventArgs e)
    {
        if (sender is BomComparisonViewModel c) c.Closed -= OnComparisonClosed;
        Comparison = null;
        if (e.SelectProductId is { } id && Products.FirstOrDefault(p => p.Id == id) is { } option)
            SelectedProduct = option;
        if (e.Applied && e.SelectProductId is { } appliedId) ShowImportSummary(appliedId);
    }

    /// <summary>
    /// İçe aktarma sonrası özet. Veritabanında olmayan parçalar için (onayla) fiyatsız kayıt açılır: böylece her satırda
    /// "Kaydı aç" çıkar, fiyatlar oradan girilir. Fiyatsız satır varsa yalnızca onlar gösterilir.
    /// </summary>
    private void ShowImportSummary(Guid productId)
    {
        if (_workspace.FindProduct(productId) is not { } product) return;
        var summary = BomImportSummary.From(_workspace.Price(product).Bom);
        var head = $"{product.Name}: {summary.LineCount} BOM satırı, {summary.PricedLineCount} tanesi fiyatlı.";

        if (summary.IsComplete)
        {
            _dialogs.ShowInfo("BOM içe aktarıldı", head + "\n\nTüm satırlar Parça Veritabanı'yla eşleşti ve fiyatlı.");
            return;
        }

        var text = head;
        if (summary.UnpricedRecords.Count > 0)
            text += $"\n\nKaydı olan ama fiyatı girilmemiş {summary.UnpricedRecords.Count} parça:\n" + Bullets(summary.UnpricedRecords.Select(p => $"{p.Value} | {p.Package}"));

        if (summary.Missing.Count > 0)
        {
            text += $"\n\nParça Veritabanı'nda hiç kaydı olmayan {summary.Missing.Count} parça:\n" + Bullets(summary.Missing.Select(m => m.Display)) +
                    "\n\nBunlar için fiyatsız parça kaydı açılsın mı? Satırlarda 'Kaydı aç' çıkar; fiyat, Özdisan kodu ve min. alımı oradan girersiniz. " +
                    "Fiyat girilene kadar maliyete 0 olarak girerler.";
            if (_dialogs.Confirm("BOM içe aktarıldı: eksik parçalar", text))
            {
                var note = $"KiCad BOM'dan eklendi ({product.Name})";
                foreach (var missing in summary.Missing) _workspace.SavePart(missing.ToNewPart(note));
            }
        }
        else
        {
            _dialogs.ShowInfo("BOM içe aktarıldı", text + "\n\nFiyatları satırlardaki 'Kaydı aç' ile girebilirsiniz.");
        }

        OnlyUnpriced = true;   // eksikler önde: fiyat girildikçe listeden düşerler

        static string Bullets(IEnumerable<string> items)
        {
            var list = items.ToList();
            var shown = string.Join("\n", list.Take(15).Select(s => "• " + s));
            return list.Count > 15 ? shown + $"\n… ve {list.Count - 15} tane daha" : shown;
        }
    }

    /// <summary>Fiyatsız satır için yeni parça kaydı (Value ve Kılıf dolu gelir) → Parça sayfası açılır.</summary>
    [RelayCommand]
    private void AddToParts(BomLineViewModel? line)
    {
        if (line is null) return;
        _messenger.Send(new AddPartRequestedMessage(line.Value.Trim(), line.Package));
        _messenger.Send(new NavigateMessage(typeof(PartsPageViewModel)));
    }

    [RelayCommand]
    private void OpenPart(BomLineViewModel? line)
    {
        if (line?.PartId is not { } id) return;
        _messenger.Send(new OpenPartRequestedMessage(id));
        _messenger.Send(new NavigateMessage(typeof(PartsPageViewModel)));
    }

    /// <summary>
    /// Ürün düzeyinde alternatif onayı: satır artık seçilen parçayı kullanır (maliyet, ihtiyaç, stok). Ana kayda
    /// dönmek onay istemez; alternatif seçmek farkları gösterip onay ister.
    /// </summary>
    [RelayCommand]
    private void UseChoice(SubstituteChoice? choice)
    {
        if (choice is null || choice.IsCurrent || SelectedLine is not { } line || SelectedProduct is null) return;
        if (!choice.IsBase)
        {
            var current = LineChoices.First(c => c.IsCurrent);
            var diff = SubstituteChoice.Differences(current, choice);
            var message = $"{line.Ref} ({line.Value} | {line.Package}) satırında {current.Title} yerine {choice.Title} kullanılsın mı?\n\n" +
                          (diff.Length > 0 ? diff + "\n\n" : "") +
                          $"Bu üründe kalıcıdır: maliyet, malzeme ihtiyacı ve stok düşümü bu parçayla hesaplanır.";
            if (!_dialogs.Confirm("Alternatif parça onayı", message)) return;
        }

        line.SubstitutePartId = choice.IsBase ? null : choice.PartId;
        SaveLines();
    }

    /// <summary>Başka sayfadan gelen "bu ürünün BOM'unu aç" isteği; sayfaya geçişi gönderen yapar.</summary>
    public void Receive(OpenBomRequestedMessage message)
    {
        if (Products.FirstOrDefault(p => p.Id == message.ProductId) is not { } product) return;   // arşivli ürün listede yok
        SelectedProduct = product;
        OnlyUnpriced = message.OnlyUnpriced;
    }

    // ------------------------------------------------------------------ senkronizasyon

    private void OnWorkspaceChanged(WorkspaceChangedEventArgs e)
    {
        if (e.Kind.HasFlag(WorkspaceChangeKind.ProductList) || e.Kind == WorkspaceChangeKind.All)
        {
            RebuildProductOptions();
            return;
        }

        var isThisProduct = e.ProductId == SelectedProduct?.Id;
        if (e.Kind == WorkspaceChangeKind.Product && !isThisProduct) return;

        // Kendi yaptığımız değişiklikte satırları yeniden kurmayız (düzenleme sürüyor olabilir), yalnızca sonuçları yenileriz.
        if (ReferenceEquals(e.Source, this)) RefreshResults();
        else LoadLines();

        RefreshProductName();
    }

    private void RebuildProductOptions()
    {
        var selectedId = SelectedProduct?.Id ?? _selection.ProductId;
        Products.Clear();
        foreach (var p in _workspace.ActiveProducts) Products.Add(new ProductOption(p.Id, p.Name));
        SelectedProduct = Products.FirstOrDefault(p => p.Id == selectedId) ?? Products.FirstOrDefault();
    }

    private void RefreshProductName()
    {
        if (SelectedProduct is null || _workspace.FindProduct(SelectedProduct.Id) is not { } product) return;
        if (product.Name == SelectedProduct.Name) return;
        var index = Products.IndexOf(SelectedProduct);
        var updated = SelectedProduct with { Name = product.Name };
        Products[index] = updated;
        SelectedProduct = updated;
    }

    private void LoadLines()
    {
        foreach (var line in Lines) line.Edited -= OnLineEdited;
        Lines.Clear();

        var product = SelectedProduct is null ? null : _workspace.FindProduct(SelectedProduct.Id);
        if (product is not null)
            foreach (var bomLine in product.Bom)
            {
                var vm = new BomLineViewModel(bomLine);
                Attach(vm);
                Lines.Add(vm);
            }

        RefreshResults();
        ApplyFilter();
    }

    private void Attach(BomLineViewModel line) => line.Edited += OnLineEdited;

    private void OnLineEdited(object? sender, EventArgs e) => SaveLines();

    private void SaveLines()
    {
        if (SelectedProduct is null) return;
        var bom = Lines.Select(l => l.ToBomLine()).ToList();
        _workspace.UpdateProduct(SelectedProduct.Id, p => p with { Bom = bom }, this);
    }

    /// <summary>Eşleştirme sonuçlarını (durum, fiyat, toplamlar) satırlara ve özete uygular.</summary>
    private void RefreshResults()
    {
        var product = SelectedProduct is null ? null : _workspace.FindProduct(SelectedProduct.Id);
        if (product is null)
        {
            SummaryText = "";
            Warning = null;
            return;
        }

        var pricing = _workspace.Price(product);
        var byId = pricing.Bom.Lines.ToDictionary(r => r.Line.Id);
        foreach (var line in Lines)
            if (byId.TryGetValue(line.Id, out var result))
            {
                line.ApplyResult(result);
                line.AlternativeCount = _workspace.Catalog.Resolve(result.Line).Primary is { } primary
                    ? _workspace.Catalog.Alternatives(primary).Count : 0;
                line.IsPriceStale = result.Part is { } part && _workspace.IsPriceStale(part);
            }

        var s = pricing.Bom.Summary;
        SummaryText = $"Tam {TrFormat.Money(s.ExactTotal)} · Yaklaşık {TrFormat.Money(s.ApproximateTotal)} · " +
                      $"Tahmini {TrFormat.Money(s.EstimatedTotal)} · Fiyatlanan toplam {TrFormat.Money(s.PricedTotal)} TRY/kart (KDV hariç)";
        Warning = s.UnpricedCount > 0 ? $"{s.UnpricedCount} satır fiyatsız (\"Yok\"), maliyet eksik olabilir." : null;

        if (_workspace.Catalog.DuplicateKeys.Count > 0)
            Warning = (Warning is null ? "" : Warning + " ") +
                      $"Parça veritabanında birden çok ana kayıt: {string.Join(", ", _workspace.Catalog.DuplicateKeys)}.";

        RefreshChoices();

        // Filtre burada yeniden uygulanmaz: satır düzenlenirken koleksiyonu sıfırlamak DataGrid düzenlemesini bozar.
        // "Yalnızca fiyatsızlar" görünümü, kutucuk değişince yenilenir.
    }

    private void RefreshChoices()
    {
        LineChoices.Clear();
        var product = SelectedProduct is null ? null : _workspace.FindProduct(SelectedProduct.Id);
        var line = SelectedLine is null ? null : product?.Bom.FirstOrDefault(l => l.Id == SelectedLine.Id);
        if (product is null || line is null)
        {
            LineChoicesTitle = "";
            LineChoicesHint = "Alternatif parçaları görmek için bir satır seçin.";
            return;
        }

        var resolved = _workspace.Catalog.Resolve(line);
        LineChoicesTitle = $"{line.Ref} · {line.Value} | {resolved.Package}";
        if (resolved.Primary is not { } primary)
        {
            LineChoicesHint = "Bu satır parça veritabanında eşleşmiyor; önce parçayı ekleyin.";
            return;
        }

        var available = _planner?.StockStatus().ToDictionary(p => p.Key, p => p.Value.Available);
        var quantity = line.QuantityPerBoard * Math.Max(1, product.Inputs.Quantity);
        foreach (var choice in SubstituteChoice.For(primary, resolved.Effective!.Id, _workspace.Catalog, quantity, available))
            LineChoices.Add(choice);
        LineChoicesHint = LineChoices.Count == 1
            ? "Bu parçanın tanımlı alternatifi yok. Parça Veritabanı'nda marka alternatifi ekleyebilir ya da muadil bağlayabilirsiniz."
            : $"Fiyat {quantity} adetlik alıma göredir. Seçim bu üründe kalıcıdır; yalnızca bir teklif için değiştirmek isterseniz Teklifler ekranını kullanın.";
    }

    private void ApplyFilter()
    {
        VisibleLines.Clear();
        foreach (var line in Lines.Where(l => !OnlyUnpriced || l.Status == PartMatchType.None))
            VisibleLines.Add(line);
    }
}

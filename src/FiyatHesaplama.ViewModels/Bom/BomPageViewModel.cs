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
    [NotifyCanExecuteChangedFor(nameof(AddLineCommand), nameof(ImportKiCadCommand), nameof(FindCostFreeCommand))]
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

    // Özet kutuları ve eşleşme dağılımı (kart başına malzeme maliyetinin Tam / Yaklaşık / Tahmini payları)
    [ObservableProperty] private int _lineCount;
    [ObservableProperty] private int _unpricedCount;
    [ObservableProperty] private string _pricedTotalText = "0,00";
    public ObservableCollection<Presentation.ChartSegment> MatchSplit { get; } = [];
    [ObservableProperty] private string? _warning;

    partial void OnSelectedProductChanged(ProductOption? value)
    {
        if (value is not null) _selection.ProductId = value.Id;
        LoadLines();
    }

    partial void OnOnlyUnpricedChanged(bool value) => ApplyFilter();

    // ------------------------------------------------------------------ komutlar

    private bool HasProduct() => SelectedProduct is not null;

    /// <summary>
    /// Yeni satır eklendi. View, satırın Value hücresini düzenlemeye açar; boş hücrede parça veritabanı listesi çıkar
    /// (<see cref="PartSuggestions"/>), seçilen parça Value ve ayak izini doldurur.
    /// </summary>
    public event EventHandler<BomLineViewModel>? LineAdded;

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
        LineAdded?.Invoke(this, line);
    }

    private IReadOnlyList<PartSuggestion>? _partSuggestions;

    /// <summary>
    /// Value hücresinde yazarken çıkan öneriler: parça veritabanının tüm kayıtları (marka alternatifleri dahil), maliyete
    /// giren fiyatla. Parçalar ya da kur değişince yeniden kurulur; süzme View'da <see cref="PartSuggestion.Filter"/> ile.
    /// </summary>
    public IReadOnlyList<PartSuggestion> PartSuggestions => _partSuggestions ??=
    [
        .. _workspace.Catalog.Parts.Select(p => PartSuggestion.From(p, _workspace.Catalog.IsPrimaryOfKey(p))),
    ];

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

        // Önce test noktası / montaj deliği önerisi: işaretlenirse eksik parça listesinden de düşerler.
        if (summary.CostFreeSuggestions.Count > 0)
        {
            if (_dialogs.Confirm("BOM içe aktarıldı: maliyetsiz satırlar",
                    $"{product.Name}: {summary.CostFreeSuggestions.Count} satır test noktası, montaj deliği ya da fiducial gibi görünüyor:\n" +
                    Bullets(summary.CostFreeSuggestions.Select(l => $"{l.Ref} · {l.Value} | {PartKey.PackageFromFootprint(l.Footprint)}")) +
                    "\n\nBunlar 'maliyetsiz' sayılsın mı? Maliyete, fiyatsız uyarılarına, malzeme ihtiyacına ve stoka girmezler. " +
                    "BOM tablosundaki 'Maliyetsiz' kutusundan istediğiniz zaman değiştirebilirsiniz."))
                MarkCostFree(product.Id, summary.CostFreeSuggestions.Select(l => l.Id));
            product = _workspace.FindProduct(product.Id)!;
            summary = BomImportSummary.From(_workspace.Price(product).Bom) with { CostFreeSuggestions = [] };   // bir kez sorulur
        }

        var head = $"{product.Name}: {summary.LineCount} BOM satırı, {summary.PricedLineCount} tanesi fiyatlı"
                   + (summary.CostFreeLineCount > 0 ? $", {summary.CostFreeLineCount} tanesi maliyetsiz." : ".");

        if (summary.IsComplete)
        {
            _dialogs.ShowInfo("BOM içe aktarıldı", head + "\n\nDiğer tüm satırlar Parça Veritabanı'yla eşleşti ve fiyatlı.");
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
    }

    private static string Bullets(IEnumerable<string> items)
    {
        var list = items.ToList();
        var shown = string.Join("\n", list.Take(15).Select(s => "• " + s));
        return list.Count > 15 ? shown + $"\n… ve {list.Count - 15} tane daha" : shown;
    }

    // ------------------------------------------------------------------ maliyetsiz satırlar

    /// <summary>Ürünün verilen satırlarını maliyetsiz yapar (tek kayıt; sayfa Changed ile tazelenir).</summary>
    private void MarkCostFree(Guid productId, IEnumerable<Guid> lineIds)
    {
        var ids = lineIds.ToHashSet();
        _workspace.UpdateProduct(productId, p => p with
        {
            Bom = p.Bom.Select(l => ids.Contains(l.Id) ? l with { IsCostFree = true } : l).ToList(),
        });
    }

    /// <summary>
    /// Mevcut BOM'da test noktası / montaj deliği / fiducial gibi görünen, henüz işaretlenmemiş satırları bulur ve onayla
    /// maliyetsiz yapar (daha önce içe aktarılmış ürünler için).
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasProduct))]
    private void FindCostFree()
    {
        if (SelectedProduct is null || _workspace.FindProduct(SelectedProduct.Id) is not { } product) return;
        var suggestions = CostFreeLines.Suggestions(product.Bom);
        if (suggestions.Count == 0)
        {
            _dialogs.ShowInfo("Maliyetsiz satırlar",
                "Test noktası, montaj deliği ya da fiducial ayak izli işaretlenmemiş satır bulunamadı. " +
                "Başka satırları tablodaki 'Maliyetsiz' kutusuyla işaretleyebilirsiniz.");
            return;
        }
        if (_dialogs.Confirm("Maliyetsiz satırlar",
                $"{suggestions.Count} satır test noktası, montaj deliği ya da fiducial gibi görünüyor:\n" +
                Bullets(suggestions.Select(l => $"{l.Ref} · {l.Value} | {PartKey.PackageFromFootprint(l.Footprint)}")) +
                "\n\nBunlar maliyetsiz sayılsın mı? Maliyete, fiyatsız uyarılarına, malzeme ihtiyacına ve stoka girmezler."))
            MarkCostFree(product.Id, suggestions.Select(l => l.Id));
    }

    private bool _isBulkCostFree;

    /// <summary>
    /// Bir satır elle işaretlendiğinde (ya da kaldırıldığında) bu üründe aynı kılıflı başka satırlar varsa onlar da sorulur:
    /// test noktaları genelde aynı kılıfı paylaşır (TestPoint_Pad). Kayıt, satırın kendi Edited olayıyla tek seferde yapılır.
    /// </summary>
    private void OnLineCostFreeToggled(object? sender, EventArgs e)
    {
        if (_isBulkCostFree || sender is not BomLineViewModel line || line.Package.Length == 0) return;
        var others = Lines.Where(l => l != line && l.IsCostFree != line.IsCostFree
                                      && string.Equals(l.Package, line.Package, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count == 0) return;

        var verb = line.IsCostFree ? "maliyetsiz sayılsın" : "yeniden maliyete girsin";
        if (!_dialogs.Confirm("Aynı kılıftaki satırlar",
                $"Bu üründe aynı kılıflı ({line.Package}) {others.Count} satır daha var:\n" +
                Bullets(others.Select(l => $"{l.Ref} · {l.Value}")) + $"\n\nOnlar da {verb} mı?")) return;

        _isBulkCostFree = true;
        try
        {
            foreach (var other in others) other.IsCostFree = line.IsCostFree;
        }
        finally
        {
            _isBulkCostFree = false;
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
        if ((e.Kind & (WorkspaceChangeKind.Parts | WorkspaceChangeKind.Assumptions)) != 0)
        {
            _partSuggestions = null;   // kur da fiyatı değiştirir (USD tedarikçi fiyatları)
            OnPropertyChanged(nameof(PartSuggestions));
        }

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
        foreach (var line in Lines)
        {
            line.Edited -= OnLineEdited;
            line.CostFreeToggled -= OnLineCostFreeToggled;
        }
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

    private void Attach(BomLineViewModel line)
    {
        line.Edited += OnLineEdited;
        line.CostFreeToggled += OnLineCostFreeToggled;
    }

    /// <summary>Toplu işaretlemede her satır ayrı kaydedilmez; tetikleyen satırın kaydı hepsini yazar.</summary>
    private void OnLineEdited(object? sender, EventArgs e)
    {
        if (!_isBulkCostFree) SaveLines();
    }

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
            LineCount = 0;
            UnpricedCount = 0;
            PricedTotalText = "0,00";
            MatchSplit.Clear();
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
        LineCount = Lines.Count;
        UnpricedCount = s.UnpricedCount;
        PricedTotalText = TrFormat.Money(s.PricedTotal);
        MatchSplit.Clear();
        foreach (var segment in Presentation.ChartSegment.Build(
                     [("Tam", s.ExactTotal, "green"), ("Yaklaşık", s.ApproximateTotal, "amber"), ("Tahmini", s.EstimatedTotal, "blue")],
                     TrFormat.Money))
            MatchSplit.Add(segment);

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

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Parts;

/// <summary>Eşleşme türü filtresi seçeneği (null = tümü).</summary>
public sealed record MatchFilterOption(string Name, PartMatchType? Type);

/// <summary>
/// Parça veritabanı sayfası (prompt.md bölüm 7): arama, tür filtresi, "yalnızca kullanılmayanlar",
/// satır içi düzenleme, kullanım sayısı ve tekrar eden anahtar uyarısı.
/// BOM sayfasından gelen "parça ekle / aç" mesajlarını dinler.
/// </summary>
public sealed partial class PartsPageViewModel : PageViewModel,
    IRecipient<AddPartRequestedMessage>, IRecipient<OpenPartRequestedMessage>
{
    private readonly Workspace _workspace;
    private readonly IDialogService _dialogs;
    private readonly PartMergeService _merger;

    public PartsPageViewModel(Workspace workspace, IDialogService dialogs, IMessenger messenger, PartMergeService? merger = null)
        : base("Parça Veritabanı")
    {
        _workspace = workspace;
        _dialogs = dialogs;
        _merger = merger ?? new PartMergeService(workspace);
        _matchFilter = MatchFilters[0];
        Alternatives = new PartAlternativesViewModel(workspace);
        SupplierPrices = new PartSupplierPricesViewModel(workspace);
        messenger.RegisterAll(this);

        _workspace.Changed += (_, e) => OnWorkspaceChanged(e);
        Rebuild();
    }

    /// <summary>Seçili parçanın alternatifleri (alt panel).</summary>
    public PartAlternativesViewModel Alternatives { get; }

    /// <summary>Seçili parçanın tedarikçi fiyatları (alt panel, ikinci sekme).</summary>
    public PartSupplierPricesViewModel SupplierPrices { get; }

    public ObservableCollection<PartViewModel> AllParts { get; } = [];
    public ObservableCollection<PartViewModel> VisibleParts { get; } = [];

    public IReadOnlyList<MatchFilterOption> MatchFilters { get; } =
    [
        new("Tümü", null),
        .. Enum.GetValues<PartMatchType>().Where(t => t != PartMatchType.NotCosted)   // yalnızca BOM satırı durumu
            .Select(t => new MatchFilterOption(BomLineViewModel.StatusName(t), t)),
    ];

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private MatchFilterOption? _matchFilter;
    [ObservableProperty] private bool _onlyUnused;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(AddBrandAlternativeCommand), nameof(MergeDuplicatesCommand))]
    private PartViewModel? _selectedPart;

    partial void OnSelectedPartChanged(PartViewModel? value)
    {
        Alternatives.Show(value?.Id);
        SupplierPrices.Show(value?.Id);
    }

    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private string? _warning;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnMatchFilterChanged(MatchFilterOption? value) => ApplyFilter();
    partial void OnOnlyUnusedChanged(bool value) => ApplyFilter();

    // ------------------------------------------------------------------ komutlar

    [RelayCommand]
    private void Add() => AddPart(new Part { Value = "", MatchType = PartMatchType.Exact });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        var part = SelectedPart!;
        var usage = part.UsageCount > 0 ? $" Bu parça {part.UsageCount} BOM satırında kullanılıyor; o satırlar fiyatsız kalacak." : "";
        if (!_dialogs.Confirm("Parçayı sil", $"'{part.Key}' silinsin mi?{usage}")) return;
        _workspace.DeletePart(part.Id);
    }

    private bool HasSelection() => SelectedPart is not null;

    /// <summary>
    /// Seçili kayıtla aynı parça olan kayıtları (aynı kılıf + aynı Özdisan kodu ya da üretici parça no) seçili kayıtta
    /// birleştirir. Seçili kaydın değeri ana ad kalır; diğerlerinin değerleri eş değer olur, BOM'lar eşleşmeye devam eder.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasDuplicates))]
    private void MergeDuplicates()
    {
        if (SelectedPart is null || _workspace.FindPart(SelectedPart.Id) is not { } target) return;
        var duplicates = _merger.DuplicatesOf(target.Id);
        if (duplicates.Count == 0) return;

        var stock = _merger.StockOf(duplicates.Select(d => d.Id));
        var list = string.Join("\n", duplicates.Take(20).Select(d => $"• {d.Value}" + (d.ManufacturerPartNumber.Length > 0 ? $" ({d.ManufacturerPartNumber})" : "")))
                   + (duplicates.Count > 20 ? $"\n… ve {duplicates.Count - 20} tane daha" : "");
        var message =
            $"Aynı parça ({target.Package}, {(target.OzdisanCode.Length > 0 ? target.OzdisanCode : target.ManufacturerPartNumber)}) olan {duplicates.Count} kayıt " +
            $"'{target.Value}' kaydında birleştirilecek:\n{list}\n\n" +
            "• Bu değerler eş değer olur; onları kullanan BOM satırları bu kayda bağlanmaya devam eder.\n" +
            (stock != 0 ? $"• Stokları ({stock} adet) ve hareket geçmişleri bu kayda taşınır.\n" : "• Stok hareket geçmişleri (varsa) bu kayda taşınır.\n") +
            "• Ürün ve teklif alternatif onayları ile alternatif bağları korunur.\n" +
            $"• Fiyat, kodlar ve diğer alanlar '{target.Value}' kaydından alınır.\n\n" +
            "Geri alınamaz (uygulama açılışında alınan yedekten dönülebilir). Devam edilsin mi?";
        if (!_dialogs.Confirm("Aynı parçaları birleştir", message)) return;

        _merger.Merge(target.Id, duplicates.Select(d => d.Id).ToList());
    }

    private bool HasDuplicates() => SelectedPart is not null && _merger.DuplicatesOf(SelectedPart.Id).Count > 0;

    /// <summary>
    /// Aynı Değer + Kılıf'la yeni bir marka kaydı (ör. ROYALOHM 1K'nın yanına SAMSUNG 1K). Ana kayıt değişmez;
    /// yeni kayıt otomatik olarak alternatifi olur. Fiyat, üretici ve özellikler sonra girilir.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void AddBrandAlternative()
    {
        if (_workspace.FindPart(SelectedPart!.Id) is not { } source) return;
        AddPart(new Part
        {
            Value = source.Value,
            Package = source.Package,
            Description = source.Description,
            MatchType = source.MatchType,
            IsPrimary = false,
        });
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        MatchFilter = MatchFilters[0];
        OnlyUnused = false;
    }

    public void Receive(AddPartRequestedMessage message)
    {
        // Aynı anahtar zaten varsa yenisini açmak yerine onu göster (çift kayıt oluşmasın).
        var existing = AllParts.FirstOrDefault(p => string.Equals(p.Key, PartKey.Create(message.Value, message.Package), StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            Reveal(existing);
            return;
        }

        AddPart(new Part { Value = message.Value, Package = message.Package, MatchType = PartMatchType.Exact });
    }

    public void Receive(OpenPartRequestedMessage message)
    {
        if (AllParts.FirstOrDefault(p => p.Id == message.PartId) is { } part) Reveal(part);
    }

    private void AddPart(Part part)
    {
        _workspace.SavePart(part);              // Changed → Rebuild ile listeye girer
        if (AllParts.FirstOrDefault(p => p.Id == part.Id) is { } vm) Reveal(vm);
    }

    private void Reveal(PartViewModel part)
    {
        ClearFilters();
        SelectedPart = part;
    }

    // ------------------------------------------------------------------ senkronizasyon

    private void OnWorkspaceChanged(WorkspaceChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, this))
            RefreshStatus();       // kendi düzenlememiz: satırları yeniden kurma (hücre düzenlemesi bozulmasın)
        else if (e.Kind.HasFlag(WorkspaceChangeKind.Parts))
            Rebuild();
        else
            RefreshStatus();       // ürün/BOM değişti → kullanım sayıları değişmiş olabilir
    }

    private void Rebuild()
    {
        var selectedId = SelectedPart?.Id;
        foreach (var p in AllParts) p.Changed -= OnPartEdited;
        AllParts.Clear();

        foreach (var part in _workspace.Parts.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Package))
        {
            var vm = new PartViewModel(part);
            vm.Changed += OnPartEdited;
            AllParts.Add(vm);
        }

        RefreshStatus();
        ApplyFilter();
        SelectedPart = AllParts.FirstOrDefault(p => p.Id == selectedId);
    }

    private void OnPartEdited(object? sender, EventArgs e)
    {
        var vm = (PartViewModel)sender!;
        if (vm.HasError || _workspace.FindPart(vm.Id) is not { } original) return;
        _workspace.SavePart(vm.ToPart(original), this);
        ShowPriceAge(vm);   // kendi kaydımızda satırlar yeniden kurulmaz: tarihi elle tazele
    }

    /// <summary>Kullanım sayıları, tekrar eden anahtarlar ve sayaç metni.</summary>
    private void RefreshStatus()
    {
        // Aynı anahtarda birden çok kayıt artık olağan (marka alternatifleri); sorun yalnızca birden çok "ana" olması.
        var catalog = _workspace.Catalog;
        var duplicates = catalog.DuplicateKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groupSizes = AllParts.GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var p in AllParts)
        {
            p.UsageCount = _workspace.FindPart(p.Id) is { } raw ? _workspace.UsageOf(raw) : 0;
            p.IsDuplicateKey = duplicates.Contains(p.Key);
            if (catalog.FindById(p.Id) is { } part)
            {
                p.RoleText = groupSizes.GetValueOrDefault(p.Key) > 1 ? (catalog.IsPrimaryOfKey(part) ? "Ana" : "Alt.") : "";
                p.AlternativeCount = catalog.Alternatives(part).Count;
                p.CostText = CostText(part, _workspace.FindPart(p.Id));
            }
            ShowPriceAge(p);
        }

        var mergeable = PartMerge.Groups(_workspace.Parts);
        var warnings = new List<string>();
        if (duplicates.Count > 0)
            warnings.Add($"Birden çok ana kayıt: {string.Join(", ", duplicates)}. BOM yalnızca ilkini kullanır; alternatifler panelinden birini 'Ana yap'ın.");
        if (mergeable.Count > 0)
            warnings.Add($"Aynı parça olup ayrı kaydedilmiş {mergeable.Sum(g => g.Count)} kayıt var ({mergeable.Count} parça; aynı kılıf ve Özdisan kodu / üretici parça no, " +
                         $"ör. {string.Join(", ", mergeable[0].Take(3).Select(p => p.Value))}). Ana ad olacak kaydı seçip 'Aynılarını birleştir'e basın.");
        Warning = warnings.Count > 0 ? string.Join("\n", warnings) : null;
        MergeDuplicatesCommand.NotifyCanExecuteChanged();
        UpdateCount();
        Alternatives.Refresh();        // kendi düzenlememizde de (ör. üretici değişti) panel tazelenir
        SupplierPrices.Refresh();      // kur değişince TL karşılıkları da
    }

    /// <summary>
    /// "Maliyette" sütunu: tedarikçi fiyatı seçiliyse etkin TL fiyatı ve kaynağı ("0,6283 · LCSC"); birim fiyat
    /// sütunu kullanılıyorsa boş (aynı değeri iki kez göstermemek için).
    /// </summary>
    private static string CostText(Part effective, Part? raw) =>
        raw is not null && SupplierPricing.CostPrice(raw) is { } cost && effective.UnitPrice is { } tl
            ? $"{TrFormat.UnitPrice(tl)} · {cost.Supplier}"
            : raw is not null && SupplierPricing.IsCostSupplierMissing(raw) ? $"⚠ {raw.CostSupplier} fiyatı yok" : "";

    private void ShowPriceAge(PartViewModel vm)
    {
        if (_workspace.FindPart(vm.Id) is not { } part) return;
        vm.PriceDateText = part.PriceDate?.ToString("dd.MM.yyyy", TrFormat.Culture) ?? "";
        vm.IsPriceStale = _workspace.IsPriceStale(part);
    }

    private void ApplyFilter()
    {
        var search = SearchText.Trim();
        VisibleParts.Clear();
        foreach (var p in AllParts.Where(p => Matches(p, search)))
            VisibleParts.Add(p);
        UpdateCount();
    }

    private bool Matches(PartViewModel p, string search) =>
        (MatchFilter?.Type is not { } type || p.MatchType == type)
        && (!OnlyUnused || p.IsUnused)
        && (search.Length == 0
            || p.Key.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || p.OzdisanCode.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || p.SupplierCodesText.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || p.Manufacturer.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || p.ManufacturerPartNumber.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || p.Description.Contains(search, StringComparison.CurrentCultureIgnoreCase));

    private void UpdateCount() =>
        CountText = VisibleParts.Count == AllParts.Count
            ? $"{AllParts.Count} parça"
            : $"{VisibleParts.Count} / {AllParts.Count} parça";
}

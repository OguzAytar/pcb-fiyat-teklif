using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Inventory;

/// <summary>Stok listesindeki bir parça.</summary>
public sealed partial class StockItem(Guid partId) : ObservableObject
{
    public Guid PartId { get; } = partId;

    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _package = "";
    [ObservableProperty] private string _ozdisanCode = "";
    [ObservableProperty] private string _location = "";
    [ObservableProperty] private int _stock;
    [ObservableProperty] private int _reserved;
    [ObservableProperty] private int _available;
    [ObservableProperty] private string _criticalText = "";

    /// <summary>Kullanılabilir &lt; 0: kırmızı.</summary>
    [ObservableProperty] private bool _isNegative;

    /// <summary>Kullanılabilir, kritik seviyenin altında.</summary>
    [ObservableProperty] private bool _isBelowCritical;

    /// <summary>Seviye göstergesi: kullanılabilir adet, kritik seviyenin iki katına oranla (0–1). Kritik seviye yoksa 0.</summary>
    [ObservableProperty] private double _levelRatio;

    /// <summary>Göstergenin tonu: "none" (kritik seviye tanımsız), "low" (altında), "warn" (1,5 katının altında), "ok".</summary>
    [ObservableProperty] private string _levelTone = "none";
}

/// <summary>Hareket geçmişindeki bir satır (salt okunur).</summary>
public sealed record MovementRow(string Date, string Kind, int Quantity, string UnitPrice, string Source, string Note);

/// <summary>Elle girilebilen hareket türü seçeneği.</summary>
public sealed record MovementKindOption(StockMovementKind Kind, string Name, string Hint)
{
    public override string ToString() => Name;
}

/// <summary>
/// "Stok" sayfası (prompt.md bölüm 12): parça listesi (Stok / Rezerve / Kullanılabilir / Kritik), arama ve kritik filtresi,
/// seçili parçanın hareket geçmişi, elle hareket ekleme, kritik seviye / raf düzenleme ve Excel'den sayım içe aktarma.
/// </summary>
public sealed partial class StockPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;
    private readonly InventoryBook _inventory;
    private readonly MaterialPlanner _planner;
    private readonly IStockCountReader _countReader;
    private readonly IFilePickerService _files;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _clock;
    private bool _isLoadingPart;

    public StockPageViewModel(Workspace workspace, InventoryBook inventory, MaterialPlanner planner,
        IStockCountReader countReader, IFilePickerService files, IDialogService dialogs, TimeProvider clock)
        : base("Stok")
    {
        _workspace = workspace;
        _inventory = inventory;
        _planner = planner;
        _countReader = countReader;
        _files = files;
        _dialogs = dialogs;
        _clock = clock;

        KindOptions =
        [
            new(StockMovementKind.Receipt, "Giriş", "Pozitif adet yazın; alış fiyatı bilgi amaçlıdır."),
            new(StockMovementKind.Issue, "Çıkış", "Pozitif adet yazın; stoktan düşülür."),
            new(StockMovementKind.CountAdjustment, "Sayım düzeltmesi", "İşaretli adet: fazla için +, eksik için − (ör. -3)."),
        ];
        _selectedKind = KindOptions[0];
        MovementQuantity = new NumericInput(NumericKind.Integer, allowEmpty: true);
        MovementUnitPrice = new NumericInput(NumericKind.Money, allowEmpty: true);
        CriticalLevel = new NumericInput(NumericKind.Integer, allowEmpty: true);
        CriticalLevel.Edited += (_, _) => SavePartFields();

        _planner.Changed += (_, _) => Rebuild();
        _workspace.Changed += (_, e) =>
        {
            if (e.Kind.HasFlag(WorkspaceChangeKind.Parts) || e.Kind == WorkspaceChangeKind.All) Rebuild();
        };
        Rebuild();
    }

    public ObservableCollection<StockItem> Items { get; } = [];

    public ObservableCollection<MovementRow> Movements { get; } = [];

    public IReadOnlyList<MovementKindOption> KindOptions { get; }

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _onlyBelowCritical;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddMovementCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private StockItem? _selectedItem;

    public bool HasSelection => SelectedItem is not null;

    /// <summary>"118 parça · 3 kritik altı · 1 eksi".</summary>
    [ObservableProperty] private string _countText = "";

    // Özet kutuları: filtreden bağımsız, tüm parçalar üzerinden.
    [ObservableProperty] private int _partCount;
    [ObservableProperty] private int _inStockCount;
    [ObservableProperty] private int _belowCriticalCount;
    [ObservableProperty] private int _negativeCount;

    // ------------------------------------------------------------ seçili parça: kritik seviye ve raf

    public NumericInput CriticalLevel { get; }

    [ObservableProperty] private string _location = "";

    partial void OnLocationChanged(string value) => SavePartFields();

    // ------------------------------------------------------------ yeni hareket

    [ObservableProperty] private MovementKindOption _selectedKind;
    [ObservableProperty] private DateTime _movementDate;
    [ObservableProperty] private string _movementSource = "";
    [ObservableProperty] private string _movementNote = "";

    public NumericInput MovementQuantity { get; }
    public NumericInput MovementUnitPrice { get; }

    public bool IsReceipt => SelectedKind.Kind == StockMovementKind.Receipt;

    partial void OnSelectedKindChanged(MovementKindOption value) => OnPropertyChanged(nameof(IsReceipt));

    partial void OnSearchTextChanged(string value) => Rebuild();

    partial void OnOnlyBelowCriticalChanged(bool value) => Rebuild();

    partial void OnSelectedItemChanged(StockItem? value) => LoadSelectedPart();

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void AddMovement()
    {
        if (MovementQuantity.Value is not { } q || !MovementQuantity.IsValid)
        {
            MovementQuantity.SetDomainError("Adet girilmeli.");
            return;
        }

        try
        {
            var movement = StockMovement.Manual(
                MovementDate.Date + _clock.GetLocalNow().TimeOfDay, SelectedItem!.PartId, SelectedKind.Kind, (int)q,
                MovementUnitPrice.Value, MovementSource, MovementNote);
            MovementQuantity.SetDomainError(null);
            _inventory.Add([movement]);

            MovementQuantity.Show(null);
            MovementUnitPrice.Show(null);
            MovementSource = MovementNote = "";
        }
        catch (ArgumentException ex)
        {
            MovementQuantity.SetDomainError(ex.Message);
        }
    }

    [RelayCommand]
    private void ImportCount()
    {
        var path = _files.OpenFile("Sayım dosyası seç (A: Özdisan kodu, B: sayılan adet)", "Excel dosyaları (*.xlsx)|*.xlsx");
        if (path is null) return;

        IReadOnlyList<CountedItem> items;
        IReadOnlyList<string> warnings;
        try
        {
            (items, warnings) = _countReader.Read(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            _dialogs.ShowError("Sayım okunamadı", ex.Message);
            return;
        }

        var source = $"Sayım {Path.GetFileName(path)}";
        var result = StockCount.Reconcile(items, _workspace.Parts, _inventory.OnHand, _clock.GetLocalNow().DateTime, source);

        var message = $"{items.Count} satır okundu.\n" +
                      $"• {result.Adjustments.Count} parça için fark kadar 'Sayım düzeltmesi' yazılacak\n" +
                      $"• {result.Unchanged} parça stokla aynı\n";
        if (result.UnknownCodes.Count > 0)
            message += $"• {result.UnknownCodes.Count} kod parça veritabanında yok: {string.Join(", ", result.UnknownCodes.Take(10))}" +
                       (result.UnknownCodes.Count > 10 ? " …" : "") + "\n";
        if (warnings.Count > 0)
            message += $"• {warnings.Count} uyarı: {string.Join(" ", warnings.Take(5))}\n";

        if (result.Adjustments.Count == 0)
        {
            _dialogs.ShowInfo("Sayım", message + "\nYazılacak düzeltme yok.");
            return;
        }
        if (!_dialogs.Confirm("Sayımı uygula", message + "\nDevam edilsin mi?")) return;
        _inventory.Add(result.Adjustments);
    }

    // ------------------------------------------------------------ yenileme

    private void Rebuild()
    {
        var keepId = SelectedItem?.PartId;
        var status = _planner.StockStatus();
        var search = SearchText.Trim();

        Items.Clear();
        int belowCritical = 0, negative = 0;
        foreach (var part in _workspace.Parts.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var s = status.GetValueOrDefault(part.Id) ?? new PartStockStatus(0, 0);
            var isBelow = part.CriticalLevel is { } level && s.Available < level;
            if (isBelow) belowCritical++;
            if (s.Available < 0) negative++;

            if (OnlyBelowCritical && !isBelow) continue;
            if (search.Length > 0 && !Matches(part, search)) continue;

            Items.Add(new StockItem(part.Id)
            {
                Value = part.Value,
                Package = part.Package,
                OzdisanCode = part.OzdisanCode,
                Location = part.Location,
                Stock = s.Stock,
                Reserved = s.Reserved,
                Available = s.Available,
                CriticalText = part.CriticalLevel?.ToString(TrFormat.Culture) ?? "",
                IsNegative = s.Available < 0,
                IsBelowCritical = isBelow,
                LevelRatio = part.CriticalLevel is > 0 ? Math.Clamp(s.Available / (2.0 * part.CriticalLevel.Value), 0, 1) : 0,
                LevelTone = part.CriticalLevel is not > 0 ? "none" : isBelow ? "low" : s.Available < 1.5 * part.CriticalLevel.Value ? "warn" : "ok",
            });
        }

        CountText = $"{Items.Count} / {_workspace.Parts.Count} parça · {belowCritical} kritik altı · {negative} eksi";
        PartCount = _workspace.Parts.Count;
        InStockCount = status.Values.Count(v => v.Stock > 0);
        BelowCriticalCount = belowCritical;
        NegativeCount = negative;
        SelectedItem = Items.FirstOrDefault(i => i.PartId == keepId) ?? Items.FirstOrDefault();
        if (SelectedItem?.PartId == keepId) LoadSelectedPart();   // aynı parça: geçmişi yenile
    }

    private static bool Matches(Part part, string search) =>
        part.Value.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || part.Package.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || part.OzdisanCode.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || part.Location.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    private void LoadSelectedPart()
    {
        Movements.Clear();
        if (MovementDate == default) MovementDate = _clock.GetLocalNow().Date;
        if (SelectedItem is null || _workspace.FindPart(SelectedItem.PartId) is not { } part) return;

        foreach (var m in _inventory.MovementsOf(part.Id))
        {
            Movements.Add(new MovementRow(
                m.Date.ToString("dd.MM.yyyy HH:mm", TrFormat.Culture), StockMovement.DisplayName(m.Kind), m.Quantity,
                m.UnitPrice is { } p ? TrFormat.Money(p) : "", m.Source, m.Note));
        }

        _isLoadingPart = true;
        try
        {
            if (CriticalLevel.Value != part.CriticalLevel) CriticalLevel.Show(part.CriticalLevel);
            Location = part.Location;
        }
        finally
        {
            _isLoadingPart = false;
        }
    }

    private void SavePartFields()
    {
        if (_isLoadingPart || SelectedItem is null || !CriticalLevel.IsValid) return;
        if (_workspace.FindPart(SelectedItem.PartId) is not { } part) return;

        var level = CriticalLevel.Value is { } v ? (int?)Math.Max(0, (int)v) : null;
        _workspace.SavePart(part with { CriticalLevel = level, Location = Location.Trim() }, source: this);
    }
}

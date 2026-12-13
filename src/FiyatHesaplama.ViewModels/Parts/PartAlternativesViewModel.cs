using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Parts;

/// <summary>Seçim listelerinde bir parça: "MAX3485ESA | SOIC-8 · Maxim".</summary>
public sealed record PartOption(Guid Id, string Name)
{
    public static PartOption From(Part p) =>
        new(p.Id, $"{p.Value} | {p.Package}" + (p.Manufacturer.Length > 0 ? $" · {p.Manufacturer}" : ""));
}

/// <summary>Alternatifler tablosunun bir satırı.</summary>
/// <param name="IsSameKey">Aynı Değer + Kılıf (otomatik alternatif); değilse elle bağlı ya da bağ zinciriyle gelen.</param>
/// <param name="IsPrimary">Kendi anahtarının ana kaydı (maliyet bundan).</param>
/// <param name="CanUnlink">Seçili parçayla doğrudan elle bağlı (bağ buradan kaldırılabilir).</param>
public sealed record AlternativeRow(
    Guid Id, string Value, string Package, string Manufacturer, string ManufacturerPartNumber,
    string Tolerance, string Rating, string Price, int MinimumOrderQuantity,
    bool IsSameKey, bool IsPrimary, bool CanUnlink)
{
    public string Relation => IsSameKey ? (IsPrimary ? "Aynı değer · ana" : "Aynı değer") : "Elle bağlı";

    /// <summary>"Ana yap" yalnızca aynı anahtardaki ana olmayan kayıtta anlamlı.</summary>
    public bool CanMakePrimary => IsSameKey && !IsPrimary;
}

/// <summary>
/// Parça Veritabanı'nda seçili parçanın alternatifleri: aynı Değer + Kılıf'taki marka kayıtları (otomatik) ve elle
/// bağlanan muadiller (ör. MAX3485ESA+ ↔ ST3485EB). Burada yalnızca adaylık tanımlanır; bir üründe ya da teklifte
/// kullanmak ayrıca onay ister (BOM ve Teklifler ekranları).
/// </summary>
public sealed partial class PartAlternativesViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    public PartAlternativesViewModel(Workspace workspace) => _workspace = workspace;

    public ObservableCollection<AlternativeRow> Rows { get; } = [];

    /// <summary>Elle bağlanabilecek parçalar: kendisi ve zaten alternatif olanlar hariç.</summary>
    public ObservableCollection<PartOption> LinkCandidates { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LinkCommand))]
    private PartOption? _linkCandidate;

    [ObservableProperty] private string _title = "Alternatifler";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _hasPart;

    /// <summary>Seçili kayıt kendi anahtarının ana kaydı değil (bir marka alternatifi).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MakeSelectedPrimaryCommand))]
    private bool _isSelectedAlternate;

    public Guid? PartId { get; private set; }

    public void Show(Guid? partId)
    {
        PartId = partId;
        Refresh();
    }

    public void Refresh()
    {
        Rows.Clear();
        LinkCandidates.Clear();
        var catalog = _workspace.Catalog;
        if (PartId is not { } id || catalog.FindById(id) is not { } part)
        {
            HasPart = false;
            IsSelectedAlternate = false;
            Title = "Alternatifler";
            EmptyText = "Alternatiflerini görmek için bir parça seçin.";
            return;
        }

        HasPart = true;
        IsSelectedAlternate = !catalog.IsPrimaryOfKey(part);
        Title = $"{part.Value} | {part.Package}" + (part.Manufacturer.Length > 0 ? $" · {part.Manufacturer}" : "")
                + (IsSelectedAlternate ? " — bu kayıt bir marka alternatifi (maliyet ana kayıttan)" : "") + " için alternatifler";

        var alternatives = catalog.Alternatives(part);
        foreach (var alt in alternatives)
        {
            var sameKey = string.Equals(alt.Key, part.Key, StringComparison.OrdinalIgnoreCase);
            var direct = part.LinkedAlternativeIds.Contains(alt.Id) || alt.LinkedAlternativeIds.Contains(part.Id);
            Rows.Add(new AlternativeRow(alt.Id, alt.Value, alt.Package, alt.Manufacturer, alt.ManufacturerPartNumber,
                alt.Tolerance, alt.Rating, PriceText(alt), alt.MinimumOrderQuantity,
                sameKey, catalog.IsPrimaryOfKey(alt), direct));
        }
        EmptyText = Rows.Count == 0
            ? "Alternatif yok. Aynı değer ve kılıfla başka marka eklemek için 'Marka alternatifi ekle'yi, farklı bir parçayı bağlamak için aşağıdaki listeyi kullanın."
            : "";

        var excluded = alternatives.Select(a => a.Id).Append(part.Id).ToHashSet();
        foreach (var p in _workspace.Parts.Where(p => !excluded.Contains(p.Id))
                     .OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Package))
            LinkCandidates.Add(PartOption.From(p));
        LinkCandidate = null;
    }

    private static string PriceText(Part p) =>
        p.PriceBreaks.Count > 0 ? $"{TrFormat.Money(p.PriceBreaks[0].UnitPrice)}+" : p.UnitPrice is { } u ? TrFormat.Money(u) : "—";

    [RelayCommand(CanExecute = nameof(CanLink))]
    private void Link()
    {
        if (PartId is not { } id || LinkCandidate is null) return;
        _workspace.LinkAlternatives(id, LinkCandidate.Id);   // Changed → sayfa Refresh eder
    }

    private bool CanLink() => LinkCandidate is not null;

    [RelayCommand]
    private void Unlink(AlternativeRow? row)
    {
        if (PartId is { } id && row is { CanUnlink: true }) _workspace.UnlinkAlternatives(id, row.Id);
    }

    [RelayCommand]
    private void MakePrimary(AlternativeRow? row)
    {
        if (row is { CanMakePrimary: true }) _workspace.SetPrimary(row.Id);
    }

    [RelayCommand(CanExecute = nameof(IsSelectedAlternate))]
    private void MakeSelectedPrimary()
    {
        if (PartId is { } id) _workspace.SetPrimary(id);
    }
}

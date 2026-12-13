using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Parts;

/// <summary>Birleştirme adayı: aynı kılıftaki bir kayıt. Kullanıcı açıklamaya bakıp işaretler (varsayılan işaretsiz).</summary>
public sealed partial class MergeCandidateRow(Part part, int stock, int usage) : ObservableObject
{
    public Guid Id { get; } = part.Id;
    public string Value { get; } = part.Value;
    public string OzdisanCode { get; } = part.OzdisanCode;
    public string Manufacturer { get; } = part.Manufacturer;
    public string Description { get; } = part.Description;
    public string PriceText { get; } = part.UnitPrice is { } u ? TrFormat.UnitPrice(u) : "";
    public int Stock { get; } = stock;
    public int Usage { get; } = usage;

    /// <summary>Hedefle aynı Özdisan kodu (yalnızca göze çarpsın diye; seçim yapmaz).</summary>
    public bool SameCode { get; init; }

    [ObservableProperty] private bool _isChecked;
}

/// <summary>
/// Parça Veritabanı'nda "Birleştir" sekmesi: seçili kayıt ana kayıttır; aynı kılıftaki diğer kayıtlar işaretsiz
/// listelenir, kullanıcı aynı parça olanları işaretleyip birleştirir. İşaretlenenlerin değerleri eş değer olur, stok,
/// geçmiş ve onaylar ana kayda taşınır (<see cref="PartMergeService"/>). Otomatik seçim yapılmaz.
/// </summary>
public sealed partial class PartMergeViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly PartMergeService _merger;
    private readonly IDialogService _dialogs;

    public PartMergeViewModel(Workspace workspace, PartMergeService merger, IDialogService dialogs)
    {
        _workspace = workspace;
        _merger = merger;
        _dialogs = dialogs;
    }

    public ObservableCollection<MergeCandidateRow> Rows { get; } = [];

    [ObservableProperty] private string _title = "Birleştir";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private string _selectionText = "";

    public Guid? PartId { get; private set; }

    public void Show(Guid? partId)
    {
        PartId = partId;
        Refresh();
    }

    /// <summary>Listeyi yeniden kurar; aynı hedefte kalınıyorsa işaretler korunur.</summary>
    public void Refresh()
    {
        var keep = Rows.Where(r => r.IsChecked).Select(r => r.Id).ToHashSet();
        foreach (var row in Rows) row.PropertyChanged -= OnRowChanged;
        Rows.Clear();

        if (PartId is not { } id || _workspace.FindPart(id) is not { } target)
        {
            Title = "Birleştir";
            EmptyText = "Ana kayıt olacak parçayı yukarıdaki tablodan seçin.";
            UpdateSelection();
            return;
        }

        Title = $"Ana kayıt: {target.Value} | {target.Package}" + (target.Description.Length > 0 ? $" — {target.Description}" : "");
        foreach (var part in _merger.CandidatesFor(id))
        {
            var row = new MergeCandidateRow(part, _merger.StockOf(part.Id), _workspace.UsageOf(part))
            {
                SameCode = target.OzdisanCode.Length > 0
                           && string.Equals(part.OzdisanCode.Trim(), target.OzdisanCode.Trim(), StringComparison.OrdinalIgnoreCase),
                IsChecked = keep.Contains(part.Id),
            };
            row.PropertyChanged += OnRowChanged;
            Rows.Add(row);
        }
        EmptyText = Rows.Count == 0 ? $"'{target.Package}' kılıfında başka kayıt yok; birleştirilecek bir şey yok." : "";
        UpdateSelection();
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MergeCandidateRow.IsChecked)) UpdateSelection();
    }

    private void UpdateSelection()
    {
        var count = Rows.Count(r => r.IsChecked);
        SelectionText = count == 0
            ? "Ana kayıtla aynı parça olanları işaretleyin (açıklama ve koda bakarak)."
            : $"{count} kayıt seçili.";
        MergeCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void Merge()
    {
        if (PartId is not { } id || _workspace.FindPart(id) is not { } target) return;
        var chosen = Rows.Where(r => r.IsChecked).ToList();
        if (chosen.Count == 0) return;

        var stock = chosen.Sum(r => r.Stock);
        var list = string.Join("\n", chosen.Take(20).Select(r =>
            $"• {r.Value}" + (r.OzdisanCode.Length > 0 ? $" ({r.OzdisanCode})" : "") + (r.Description.Length > 0 ? $" — {r.Description}" : "")));
        if (chosen.Count > 20) list += $"\n… ve {chosen.Count - 20} tane daha";
        var differentCode = chosen.Where(r => !r.SameCode && r.OzdisanCode.Length > 0).Select(r => r.Value).ToList();

        var message =
            $"Şu {chosen.Count} kayıt '{target.Value}' ({target.OzdisanCode}) kaydında birleştirilecek:\n{list}\n\n" +
            (differentCode.Count > 0 ? $"⚠ Özdisan kodu farklı olanlar var: {string.Join(", ", differentCode)}. Aynı parça olduklarından emin olun.\n\n" : "") +
            "• Bu değerler eş değer olur; onları kullanan BOM satırları ana kayda bağlanır.\n" +
            (stock != 0 ? $"• Stokları ({stock} adet) ve hareket geçmişleri ana kayda taşınır.\n" : "• Stok hareket geçmişleri (varsa) ana kayda taşınır.\n") +
            "• Ürün ve teklif alternatif onayları ile alternatif bağları korunur.\n" +
            $"• Fiyat, kod ve açıklama '{target.Value}' kaydından alınır.\n\n" +
            "Geri alınamaz (uygulama açılışında alınan yedekten dönülebilir). Devam edilsin mi?";
        if (!_dialogs.Confirm("Seçili parçaları birleştir", message)) return;

        _merger.Merge(id, chosen.Select(r => r.Id).ToList());   // Changed → sayfa Refresh eder
    }

    private bool CanMerge() => Rows.Any(r => r.IsChecked);
}

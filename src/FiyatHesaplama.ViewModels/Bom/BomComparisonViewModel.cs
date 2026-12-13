using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Bom;

/// <summary>Karşılaştırma tablosunda bir Ref (gösterim). Renk <see cref="Kind"/>'a göre View'da seçilir.</summary>
public sealed record BomDiffRowView(BomChangeKind Kind, string KindText, string Ref, string Old, string New);

/// <summary>Karşılaştırma ekranı kapandı. <paramref name="SelectProductId"/>: işlemden sonra BOM sayfasında açılacak ürün.</summary>
public sealed record BomComparisonClosedEventArgs(bool Applied, Guid? SelectProductId);

/// <summary>
/// Yeni KiCad BOM'u doğrudan yazılmaz; önce bu karşılaştırma gösterilir (prompt.md bölüm 19).
/// Seçenekler: mevcut ürünü güncelle (notlar korunur), yeni revizyon olarak kaydet (ayrı ürün), iptal (hiçbir şey değişmez).
/// Taslak teklifler ürünü canlı izler; gönderilmiş teklifler snapshot olduğu için etkilenmez.
/// </summary>
public sealed partial class BomComparisonViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly Guid _productId;
    private readonly IReadOnlyList<BomLine> _newBom;

    public BomComparisonViewModel(Workspace workspace, Product product, IReadOnlyList<BomLine> newBom,
        string fileName, IReadOnlyList<string> warnings)
    {
        _workspace = workspace;
        _productId = product.Id;
        _newBom = newBom;

        var result = BomComparer.Compare(product.Bom, newBom, workspace.Catalog, product.Inputs.Quantity,
            workspace.Assumptions.VatRate);
        Result = result;
        Rows = result.Rows.Select(ToView).ToList();

        ProductName = product.Name;
        CurrentRevision = product.Revision;
        _newRevision = RevisionName.Next(product.Revision);
        Title = $"BOM karşılaştırması: {product.Name} ← {fileName}";
        CountsText = $"Eklenen {result.Count(BomChangeKind.Added)} · Çıkan {result.Count(BomChangeKind.Removed)} · " +
                     $"Değişen {result.Count(BomChangeKind.Changed)} · Adet değişen {result.Count(BomChangeKind.QuantityChanged)} · " +
                     $"Aynı {result.UnchangedCount}";
        WarningsText = warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
        RefreshSummary();
    }

    public BomComparisonResult Result { get; }

    public IReadOnlyList<BomDiffRowView> Rows { get; }

    public string Title { get; }
    public string ProductName { get; }
    public string CurrentRevision { get; }
    public string CountsText { get; }

    /// <summary>KiCad dosyası okunurken çıkan uyarılar (boşsa gösterilmez).</summary>
    public string? WarningsText { get; }

    public bool HasChanges => Result.HasChanges;

    /// <summary>"V03 → V04: +38,20 TL/kart, 2 yeni fiyatsız satır".</summary>
    [ObservableProperty] private string _summaryText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveAsNewRevisionCommand))]
    private string _newRevision;

    /// <summary>
    /// "Yeni revizyon olarak kaydet" sonrası eski ürün arşivlensin mi (bölüm 19: "eskisi arşivlenebilir").
    /// Varsayılan açık: yeni revizyon genellikle eskisinin yerini alır. Arşiv silmez; teklifler etkilenmez.
    /// </summary>
    [ObservableProperty] private bool _archiveOldRevision = true;

    /// <summary>"Eski revizyonu (V03) arşivle" onay kutusunun metni.</summary>
    public string ArchiveOldText => CurrentRevision.Length > 0
        ? $"Eski revizyonu ({CurrentRevision}) arşivle"
        : "Eski ürünü arşivle";

    public event EventHandler<BomComparisonClosedEventArgs>? Closed;

    partial void OnNewRevisionChanged(string value) => RefreshSummary();

    /// <summary>Mevcut ürünün BOM'u değişir; anahtarı değişmeyen satırların notları korunur. Revizyon adı da güncellenir.</summary>
    [RelayCommand]
    private void UpdateExisting()
    {
        var revision = NewRevision.Trim();
        _workspace.UpdateProduct(_productId, p => p with
        {
            Bom = BomSubstitutes.CarryOver(p.Bom, BomComparer.CarryNotes(p.Bom, _newBom)),   // not ve alternatif onayları korunur
            Revision = revision.Length > 0 ? revision : p.Revision,
        });
        Closed?.Invoke(this, new BomComparisonClosedEventArgs(true, _productId));
    }

    /// <summary>Ürün kopyalanır: yeni BOM ve revizyon adıyla ayrı ürün. Eski ürün olduğu gibi kalır.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveAsNewRevision))]
    private void SaveAsNewRevision()
    {
        var current = _workspace.FindProduct(_productId);
        var bom = current is null ? _newBom : BomSubstitutes.CarryOver(current.Bom, BomComparer.CarryNotes(current.Bom, _newBom));
        var copy = _workspace.AddRevision(_productId, NewRevision, bom);
        if (copy is not null && ArchiveOldRevision) _workspace.SetArchived(_productId, true);
        Closed?.Invoke(this, new BomComparisonClosedEventArgs(copy is not null, copy?.Id));
    }

    private bool CanSaveAsNewRevision()
    {
        var revision = NewRevision.Trim();
        return revision.Length > 0 && !string.Equals(revision, CurrentRevision, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void Cancel() => Closed?.Invoke(this, new BomComparisonClosedEventArgs(false, null));

    private void RefreshSummary()
    {
        var from = CurrentRevision.Length > 0 ? CurrentRevision : "Mevcut";
        var to = NewRevision.Trim().Length > 0 ? NewRevision.Trim() : "Yeni";
        var diff = Result.Difference;
        var sign = diff > 0 ? "+" : "";
        var text = $"{from} → {to}: {sign}{TrFormat.Money(diff)} TL/kart " +
                   $"({TrFormat.Money(Result.OldMaterialPerBoard)} → {TrFormat.Money(Result.NewMaterialPerBoard)}, BOM malzeme, KDV hariç)";
        if (Result.NewUnpricedCount > 0) text += $", {Result.NewUnpricedCount} yeni fiyatsız satır";
        SummaryText = text;
    }

    private static BomDiffRowView ToView(BomDiffRow r) =>
        new(r.Kind, KindName(r.Kind), r.Ref, Describe(r.Old), Describe(r.New));

    public static string KindName(BomChangeKind kind) => kind switch
    {
        BomChangeKind.Added => "Eklenen",
        BomChangeKind.Removed => "Çıkan",
        BomChangeKind.Changed => "Değişen",
        BomChangeKind.QuantityChanged => "Adet değişen",
        _ => kind.ToString(),
    };

    private static string Describe(BomRefEntry? e) =>
        e is null ? "" : $"{e.Value} · {e.Package} · {e.Quantity.ToString("0.##", TrFormat.Culture)} adet";
}

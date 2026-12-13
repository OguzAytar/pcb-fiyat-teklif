using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.ViewModels.Services;

/// <summary>
/// Parça birleştirmenin tamamı: parça kayıtları, ürün onayları ve bağlar (<see cref="Workspace.MergeParts"/>), stok
/// hareketleri (<see cref="InventoryBook.ReassignParts"/>) ve teklif onayları (<see cref="QuoteBook.RemapParts"/>).
/// Stok ve teklifler isteğe bağlıdır (testlerde ya da bu servisler yokken yalnızca parça tarafı yapılır).
/// </summary>
public sealed class PartMergeService(Workspace workspace, InventoryBook? inventory = null, QuoteBook? quotes = null)
{
    /// <summary>Seçili kayıtla birleştirilebilecek diğer kayıtlar (aynı kılıf + aynı Özdisan kodu ya da MPN).</summary>
    public IReadOnlyList<Part> DuplicatesOf(Guid partId) =>
        workspace.FindPart(partId) is { } part ? PartMerge.DuplicatesOf(part, workspace.Parts) : [];

    /// <summary>Kaynakların toplam stoğu (onay metninde gösterilir).</summary>
    public int StockOf(IEnumerable<Guid> partIds) => inventory is null ? 0 : partIds.Sum(inventory.StockOf);

    public Part? Merge(Guid targetId, IReadOnlyCollection<Guid> sourceIds)
    {
        var sources = sourceIds.Where(id => id != targetId).ToHashSet();
        // Önce stok ve teklifler: parça silinmeden önce kimlikler hedefe taşınsın (aradaki yeniden hesapta kayıp olmasın).
        inventory?.ReassignParts(sources, targetId);
        quotes?.RemapParts(sources, targetId);
        return workspace.MergeParts(targetId, sources);
    }
}

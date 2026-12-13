using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.ViewModels.Services;

/// <summary>
/// Parça birleştirmenin tamamı: parça kayıtları, ürün onayları ve bağlar (<see cref="Workspace.MergeParts"/>), stok
/// hareketleri (<see cref="InventoryBook.ReassignParts"/>) ve teklif onayları (<see cref="QuoteBook.RemapParts"/>).
/// Stok ve teklifler isteğe bağlıdır (testlerde ya da bu servisler yokken yalnızca parça tarafı yapılır).
/// Hangi kayıtların birleşeceğini kullanıcı seçer; bu servis seçim yapmaz.
/// </summary>
public sealed class PartMergeService(Workspace workspace, InventoryBook? inventory = null, QuoteBook? quotes = null)
{
    /// <summary>Seçili kayıtla birleştirilebilecek kayıtlar: aynı kılıftaki diğerleri (<see cref="PartMerge.Candidates"/>).</summary>
    public IReadOnlyList<Part> CandidatesFor(Guid partId) =>
        workspace.FindPart(partId) is { } part ? PartMerge.Candidates(part, workspace.Parts) : [];

    /// <summary>Stok miktarı (stok servisi yoksa 0).</summary>
    public int StockOf(Guid partId) => inventory?.StockOf(partId) ?? 0;

    public Part? Merge(Guid targetId, IReadOnlyCollection<Guid> sourceIds)
    {
        var sources = sourceIds.Where(id => id != targetId).ToHashSet();
        if (sources.Count == 0) return null;
        // Önce stok ve teklifler: parça silinmeden önce kimlikler hedefe taşınsın (aradaki yeniden hesapta kayıp olmasın).
        inventory?.ReassignParts(sources, targetId);
        quotes?.RemapParts(sources, targetId);
        return workspace.MergeParts(targetId, sources);
    }
}

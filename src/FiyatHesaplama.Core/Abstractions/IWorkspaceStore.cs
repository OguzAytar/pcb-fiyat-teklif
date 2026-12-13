using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Core.Abstractions;

/// <summary>Kalıcı depodan okunan çalışma alanı verisi.</summary>
public sealed record WorkspaceData(Assumptions Assumptions, IReadOnlyList<Product> Products, IReadOnlyList<Part> Parts)
{
    public static WorkspaceData Empty { get; } = new(Assumptions.Default, [], []);
}

/// <summary>
/// Ürün, parça ve varsayımların kalıcı deposu. Uygulama: FiyatHesaplama.Data (SQLite).
/// Tüm işlemler kendi içinde atomiktir. Sonraki aşamalarda teklif ve stok depoları ayrı arayüzlerle eklenecek.
/// </summary>
public interface IWorkspaceStore
{
    WorkspaceData Load();

    void SaveAssumptions(Assumptions assumptions);

    /// <summary>Ürünü ve BOM satırlarını kaydeder (ekle veya güncelle).</summary>
    void SaveProduct(Product product);

    void DeleteProduct(Guid productId);

    /// <summary>Parçayı ve fiyat kademelerini kaydeder (ekle veya güncelle).</summary>
    void SavePart(Part part);

    void DeletePart(Guid partId);

    /// <summary>Tüm veriyi tek işlemde değiştirir (Excel'den içe aktarma).</summary>
    void ReplaceAll(WorkspaceData data);
}

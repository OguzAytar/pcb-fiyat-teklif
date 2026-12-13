namespace FiyatHesaplama.Core.Abstractions;

/// <summary>
/// Excel'den yeniden içe aktarmada kimlikleri korur. Excel'de kimlik olmadığı için içe aktarılan her kayıt yeni
/// Guid alır; oysa stok hareketleri parçaya, teklif satırları ürüne kimlikle bağlıdır. Bu sınıf eşleşen kayıtlara
/// eski kimliklerini geri verir, böylece içe aktarma stok geçmişini ve taslak teklifleri koparmaz.
/// </summary>
public static class WorkspaceMerge
{
    /// <param name="partsWithHistory">Stok hareketi olan parçalar: Excel'de olmasalar bile silinmez.</param>
    public static WorkspaceData PreserveIdentities(WorkspaceData existing, WorkspaceData imported, ISet<Guid> partsWithHistory)
    {
        // Parça: aynı anahtar (büyük/küçük harf duyarsız, katalogla aynı kural). Excel'de olmayan alanlar
        // (kritik seviye, raf) mevcut kayıttan korunur.
        var existingParts = existing.Parts
            .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var parts = imported.Parts
            .Select(p => existingParts.TryGetValue(p.Key, out var old)
                ? p with { Id = old.Id, CriticalLevel = old.CriticalLevel, Location = old.Location }
                : p)
            .ToList();

        var keptIds = parts.Select(p => p.Id).ToHashSet();
        parts.AddRange(existing.Parts.Where(p => partsWithHistory.Contains(p.Id) && !keptIds.Contains(p.Id)));

        // Ürün: aynı ad (boşluklar kırpılarak, büyük/küçük harf duyarsız).
        var existingProducts = existing.Products
            .GroupBy(p => p.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.CurrentCultureIgnoreCase);
        var products = imported.Products
            .Select(p => existingProducts.TryGetValue(p.Name.Trim(), out var old) ? p with { Id = old.Id } : p)
            .ToList();

        return imported with { Parts = parts, Products = products };
    }
}

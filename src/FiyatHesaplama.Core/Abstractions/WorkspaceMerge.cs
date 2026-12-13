using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Core.Abstractions;

/// <summary>
/// Excel'den yeniden içe aktarmada kimlikleri korur. Excel'de kimlik olmadığı için içe aktarılan her kayıt yeni
/// Guid alır; oysa stok hareketleri parçaya, teklif satırları ürüne kimlikle bağlıdır. Bu sınıf eşleşen kayıtlara
/// eski kimliklerini geri verir, böylece içe aktarma stok geçmişini ve taslak teklifleri koparmaz.
/// </summary>
public static class WorkspaceMerge
{
    /// <param name="partsWithHistory">Stok hareketi olan parçalar: Excel'de olmasalar bile silinmez.</param>
    /// <param name="today">Fiyat tarihi (bölüm 18): fiyatı değişen ya da yeni parçalara bugün yazılır, aynı kalanlar eski tarihini korur.</param>
    public static WorkspaceData PreserveIdentities(
        WorkspaceData existing, WorkspaceData imported, ISet<Guid> partsWithHistory, DateOnly today)
    {
        // Parça: aynı anahtarın ANA kaydı (büyük/küçük harf duyarsız, katalogla aynı kural). Excel'de olmayan alanlar
        // (kritik seviye, raf, üretici parça no, tolerans, güç, tedarikçi kodları ve fiyatları, alternatif bağları, eş değerler) mevcut kayıttan korunur.
        var existingCatalog = new PartCatalog(existing.Parts);

        // Birleştirilmiş kayıtlar: Excel'de hâlâ ayrı satır olan "ARTI|SW_PUSH" mevcut buton kaydına eş değer olarak
        // bağlanıyorsa yeni kayıt açılmaz (yoksa birleştirme her içe aktarmada bozulurdu); o kayıt korunur.
        var absorbedBy = new HashSet<Guid>();
        var importedParts = imported.Parts.Where(p =>
        {
            if (existingCatalog.FindExact(p.Key) is not null || existingCatalog.Find(p.Key) is not { } owner
                || !owner.ValueAliases.Contains(p.Value.Trim(), StringComparer.OrdinalIgnoreCase)) return true;   // yalnızca eş değer emilir
            absorbedBy.Add(owner.Id);
            return false;
        }).ToList();

        var parts = importedParts
            .Select(p => existingCatalog.FindExact(p.Key) is { } old
                ? PriceAge.Stamp(p with
                {
                    Id = old.Id, CriticalLevel = old.CriticalLevel, Location = old.Location,
                    ManufacturerPartNumber = old.ManufacturerPartNumber, Tolerance = old.Tolerance, Rating = old.Rating,
                    SupplierCodes = old.SupplierCodes, SupplierPrices = old.SupplierPrices, CostSupplier = old.CostSupplier,
                    LinkedAlternativeIds = old.LinkedAlternativeIds,
                    ValueAliases = old.ValueAliases, MatchAnyValue = old.MatchAnyValue,
                }, old, today)
                : PriceAge.Stamp(p, null, today))
            .ToList();

        // Excel'de olmasalar da silinmeyenler: stok geçmişi olanlar, uygulamada eklenen alternatif markalar (ana
        // olmayan kayıtlar), elle bağlanmış alternatifler ve bir üründe onaylı alternatif olarak kullanılanlar.
        var linked = existing.Parts.SelectMany(p => p.LinkedAlternativeIds).ToHashSet();
        var chosen = existing.Products.SelectMany(p => p.Bom).Select(l => l.SubstitutePartId).OfType<Guid>().ToHashSet();
        var keptIds = parts.Select(p => p.Id).ToHashSet();
        parts.AddRange(existing.Parts.Where(p => !keptIds.Contains(p.Id) && (partsWithHistory.Contains(p.Id) || absorbedBy.Contains(p.Id)
            || !existingCatalog.IsPrimaryOfKey(p) || p.LinkedAlternativeIds.Count > 0 || linked.Contains(p.Id) || chosen.Contains(p.Id))));

        // Ürün: aynı ad (boşluklar kırpılarak, büyük/küçük harf duyarsız).
        var existingProducts = existing.Products
            .GroupBy(p => p.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.CurrentCultureIgnoreCase);
        var products = imported.Products
            .Select(p => existingProducts.TryGetValue(p.Name.Trim(), out var old)
                ? p with
                {
                    Id = old.Id, Revision = p.Revision.Length > 0 ? p.Revision : old.Revision, IsArchived = old.IsArchived,
                    Bom = BomSubstitutes.CarryOver(old.Bom, p.Bom),        // ürün düzeyi alternatif onayları korunur
                }
                : p)
            .ToList();

        var assumptions = MergeAssumptions(existing.Assumptions, imported.Assumptions, today);
        return imported with { Parts = parts, Products = products, Assumptions = assumptions };
    }

    /// <summary>
    /// Excel yalnızca KDV, marj yöntemi, görünmeyen gider, kur ve kargo ayarlarını taşır. Uygulamaya özgü ayarlar
    /// (minimum marj, yaş eşikleri, adet kademeleri, yedek sayısı) mevcut değerlerinden korunur.
    /// Kur değiştiyse tarihi bugündür; değişmediyse eski tarih kalır.
    /// </summary>
    private static Assumptions MergeAssumptions(Assumptions existing, Assumptions fromExcel, DateOnly today) => existing with
    {
        VatRate = fromExcel.VatRate,
        MarginMethod = fromExcel.MarginMethod,
        HiddenCostRate = fromExcel.HiddenCostRate,
        UsdTry = fromExcel.UsdTry,
        UsdTryDate = fromExcel.UsdTry == existing.UsdTry ? existing.UsdTryDate : today,
        FreeShippingThresholdInclVat = fromExcel.FreeShippingThresholdInclVat,
        MaterialShippingFee = fromExcel.MaterialShippingFee,
    };
}

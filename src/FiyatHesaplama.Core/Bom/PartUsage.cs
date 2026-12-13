using FiyatHesaplama.Core.Domain;

namespace FiyatHesaplama.Core.Bom;

/// <summary>Parça veritabanındaki "Kullanıldığı satır sayısı" (bölüm 7).</summary>
public static class PartUsage
{
    /// <summary>Anahtar → tüm ürünlerin BOM'larında bu anahtarla eşleşen satır sayısı.</summary>
    public static IReadOnlyDictionary<string, int> CountByKey(IEnumerable<Product> products)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // katalogla aynı kural
        foreach (var line in products.SelectMany(p => p.Bom))
        {
            var key = PartKey.Create(line.Value, PartKey.PackageFromFootprint(line.Footprint));
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        return counts;
    }

    /// <summary>
    /// Ana kayıt kimliği → bu kayda bağlanan BOM satırı sayısı. Eş değer ve değerden bağımsız eşleşmeleri de sayar
    /// (birleştirilmiş buton kaydı ARTI, OK, MENU satırlarının hepsini görür). Maliyetsiz satırlar sayılmaz.
    /// </summary>
    public static IReadOnlyDictionary<Guid, int> CountByPart(IEnumerable<Product> products, PartCatalog catalog)
    {
        var counts = new Dictionary<Guid, int>();
        foreach (var line in products.SelectMany(p => p.Bom).Where(l => !l.IsCostFree))
            if (catalog.Resolve(line).Primary is { } part)
                counts[part.Id] = counts.GetValueOrDefault(part.Id) + 1;
        return counts;
    }
}

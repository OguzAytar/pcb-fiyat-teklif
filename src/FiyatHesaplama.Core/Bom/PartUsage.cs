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
}

using FiyatHesaplama.Core.Domain;

namespace FiyatHesaplama.Core.Bom;

/// <summary>
/// Aynı fiziksel parçanın farklı değerlerle açılmış kayıtlarını (ör. buton: "ARTI", "OK", "MENU" — hepsi DTS-62R-V)
/// tek kayıtta birleştirme kuralları. Saf: yalnızca yeni değerleri hesaplar; kaydetme, stok ve teklif taşıma
/// çağıranındır (ViewModels/Services/PartMergeService).
/// </summary>
public static class PartMerge
{
    /// <summary>
    /// Seçili kayıtla aynı parça olan diğer kayıtlar: aynı kılıf ve aynı Özdisan kodu ya da aynı üretici parça no
    /// (boş kodlar eşleşme sayılmaz). Kılıf farklıysa birleştirilmez: eş değerler kılıfa bağlıdır.
    /// </summary>
    public static IReadOnlyList<Part> DuplicatesOf(Part part, IEnumerable<Part> parts) =>
        parts.Where(p => p.Id != part.Id && IsSamePart(part, p)).ToList();

    public static bool IsSamePart(Part a, Part b) =>
        string.Equals(a.Package.Trim(), b.Package.Trim(), StringComparison.OrdinalIgnoreCase)
        && (SameCode(a.OzdisanCode, b.OzdisanCode) || SameCode(a.ManufacturerPartNumber, b.ManufacturerPartNumber));

    private static bool SameCode(string a, string b) =>
        a.Trim().Length > 0 && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Birleştirilebilecek gruplar (her grupta en az iki kayıt), listelerde ve uyarıda kullanılır.</summary>
    public static IReadOnlyList<IReadOnlyList<Part>> Groups(IEnumerable<Part> parts)
    {
        var remaining = parts.ToList();
        var groups = new List<IReadOnlyList<Part>>();
        while (remaining.Count > 0)
        {
            var first = remaining[0];
            var group = remaining.Where(p => p.Id == first.Id || IsSamePart(first, p)).ToList();
            remaining.RemoveAll(p => group.Contains(p));
            if (group.Count > 1) groups.Add(group);
        }
        return groups;
    }

    /// <summary>
    /// Birleşik kayıt: hedefin alanları korunur; kaynakların değerleri (ve eş değerleri) eş değer olur; eksik tedarikçi
    /// kodu/fiyatı ve alternatif bağları eklenir; kaynaklardan biri "değerden bağımsız" ise birleşik kayıt da öyledir.
    /// </summary>
    /// <exception cref="ArgumentException">Kaynak farklı kılıftaysa.</exception>
    public static Part Merge(Part target, IReadOnlyList<Part> sources)
    {
        if (sources.FirstOrDefault(s => !string.Equals(s.Package.Trim(), target.Package.Trim(), StringComparison.OrdinalIgnoreCase)) is { } bad)
            throw new ArgumentException($"'{bad.Value} | {bad.Package}' farklı kılıfta; birleştirilemez.", nameof(sources));

        var ids = sources.Select(s => s.Id).Append(target.Id).ToHashSet();
        var codes = target.SupplierCodes;
        var prices = target.SupplierPrices;
        foreach (var s in sources)
        {
            foreach (var c in s.SupplierCodes.Where(c => codes.Find(c.Supplier) is null)) codes = codes.With(c.Supplier, c.Code);
            foreach (var p in s.SupplierPrices.Where(p => prices.Find(p.Supplier) is null)) prices = prices.With(p);
        }

        return target with
        {
            // Hedef kendi anahtarının ana kaydı değilse (marka alternatifi) öyle kalır; aynı anahtarlı ana bir kaynak silinirse devralır.
            IsPrimary = target.IsPrimary || sources.Any(s => s.IsPrimary && string.Equals(s.Key, target.Key, StringComparison.OrdinalIgnoreCase)),
            ValueAliases = target.ValueAliases
                .Union(sources.SelectMany(s => s.ValueAliases.Prepend(s.Value)))
                .Without(target.Value),
            MatchAnyValue = target.MatchAnyValue || sources.Any(s => s.MatchAnyValue),
            SupplierCodes = codes,
            SupplierPrices = prices,
            OzdisanCode = target.OzdisanCode.Length > 0 ? target.OzdisanCode : sources.Select(s => s.OzdisanCode).FirstOrDefault(c => c.Length > 0) ?? "",
            ManufacturerPartNumber = target.ManufacturerPartNumber.Length > 0 ? target.ManufacturerPartNumber
                : sources.Select(s => s.ManufacturerPartNumber).FirstOrDefault(c => c.Length > 0) ?? "",
            LinkedAlternativeIds = [.. target.LinkedAlternativeIds.Concat(sources.SelectMany(s => s.LinkedAlternativeIds))
                .Where(id => !ids.Contains(id)).Distinct()],
        };
    }

    /// <summary>Kaynak kimliklerini hedefe çevirir (alternatif bağları, onaylar); değişmediyse aynı kimlik döner.</summary>
    public static Guid Remap(Guid id, IReadOnlySet<Guid> sources, Guid target) => sources.Contains(id) ? target : id;

    /// <summary>Başka bir parçanın elle bağları: kaynak → hedef, kendisine bağ ve tekrar atılır. Değişmediyse null.</summary>
    public static Part? RemapLinks(Part part, IReadOnlySet<Guid> sources, Guid target)
    {
        if (!part.LinkedAlternativeIds.Any(sources.Contains)) return null;
        return part with
        {
            LinkedAlternativeIds = [.. part.LinkedAlternativeIds.Select(id => Remap(id, sources, target)).Where(id => id != part.Id).Distinct()],
        };
    }

    /// <summary>Ürün düzeyindeki alternatif onayları (BomLine.SubstitutePartId). Değişmediyse null.</summary>
    public static Product? RemapProduct(Product product, IReadOnlySet<Guid> sources, Guid target)
    {
        if (!product.Bom.Any(l => l.SubstitutePartId is { } s && sources.Contains(s))) return null;
        return product with
        {
            Bom = [.. product.Bom.Select(l => l.SubstitutePartId is { } s && sources.Contains(s) ? l with { SubstitutePartId = target } : l)],
        };
    }

    /// <summary>Teklif satırı onayları (ürünün parçası → yerine geçen). İki taraf da çevrilir; kendine onay atılır.</summary>
    public static IReadOnlyDictionary<Guid, Guid>? RemapSubstitutions(IReadOnlyDictionary<Guid, Guid> map, IReadOnlySet<Guid> sources, Guid target)
    {
        if (!map.Any(kv => sources.Contains(kv.Key) || sources.Contains(kv.Value))) return null;
        var result = new Dictionary<Guid, Guid>();
        foreach (var (from, to) in map)
        {
            var f = Remap(from, sources, target);
            var t = Remap(to, sources, target);
            if (f != t) result[f] = t;
        }
        return result;
    }
}

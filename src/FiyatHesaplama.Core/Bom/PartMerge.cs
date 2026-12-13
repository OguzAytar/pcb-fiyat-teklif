using FiyatHesaplama.Core.Domain;

namespace FiyatHesaplama.Core.Bom;

/// <summary>
/// Aynı fiziksel parçanın farklı değerlerle açılmış kayıtlarını (ör. buton: "ARTI", "OK", "MENU" — hepsi DTS-62R-V)
/// tek kayıtta birleştirme kuralları. Hangi kayıtların birleşeceğini kullanıcı seçer. Saf: yalnızca yeni değerleri hesaplar; kaydetme, stok ve teklif taşıma
/// çağıranındır (ViewModels/Services/PartMergeService).
/// </summary>
public static class PartMerge
{
    /// <summary>
    /// Hedefle birleştirilebilecek kayıtlar: aynı kılıftaki diğer kayıtlar (değere göre sıralı). Hangilerinin gerçekten
    /// aynı parça olduğuna kullanıcı karar verir (açıklama, kod, üretici); burada otomatik seçim yapılmaz. Farklı kılıf
    /// aday değildir: eş değer kılıfa bağlıdır, aksi hâlde o satırlar eşleşmesiz kalırdı.
    /// </summary>
    public static IReadOnlyList<Part> Candidates(Part target, IEnumerable<Part> parts) =>
        parts.Where(p => p.Id != target.Id && SamePackage(p, target))
            .OrderBy(p => p.Value, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true))
            .ToList();

    private static bool SamePackage(Part a, Part b) =>
        string.Equals(a.Package.Trim(), b.Package.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Birleşik kayıt: hedefin alanları korunur; kaynakların değerleri (ve eş değerleri) eş değer olur; eksik tedarikçi
    /// kodu/fiyatı ve alternatif bağları eklenir; kaynaklardan biri "değerden bağımsız" ise birleşik kayıt da öyledir.
    /// </summary>
    /// <exception cref="ArgumentException">Kaynak farklı kılıftaysa.</exception>
    public static Part Merge(Part target, IReadOnlyList<Part> sources)
    {
        if (sources.FirstOrDefault(s => !SamePackage(s, target)) is { } bad)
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
    /// <summary>
    /// Birleştirmeyi tek ad için geri alır: <paramref name="alias"/> ana kaydın eş değerlerinden çıkar ve aynı bilgilerle
    /// (fiyat, kodlar, açıklama) o değerde yeni bir kayıt açılır. BOM'da o değeri kullanan satırlar tam anahtarla yeni
    /// kayda bağlanır (tam anahtar eş değerden önce gelir). Stok ve bağlar ana kayıtta kalır: hangi hareketin hangi
    /// addan geldiği birleştirmede tutulmaz.
    /// </summary>
    public static (Part Main, Part Separated) Split(Part main, string alias)
    {
        var value = alias.Trim();
        if (!main.ValueAliases.Contains(value, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"'{value}', '{main.Value}' kaydının eş değeri değil.", nameof(alias));
        var separated = main with
        {
            Id = Guid.NewGuid(),
            Value = main.ValueAliases.First(a => string.Equals(a, value, StringComparison.OrdinalIgnoreCase)),
            ValueAliases = ValueAliasList.Empty,
            MatchAnyValue = false,
            IsPrimary = true,
            LinkedAlternativeIds = [],
        };
        return (main with { ValueAliases = main.ValueAliases.Without(value) }, separated);
    }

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

namespace FiyatHesaplama.Core.Bom;

/// <summary>KiCad BOM satırı (bölüm 7).</summary>
public sealed record BomLine
{
    /// <summary>Kalıcı kimlik (veritabanı).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>KiCad satır numarası ("Id" sütunu).</summary>
    public string Number { get; init; } = "";

    /// <summary>Ref: "A1", "C1" veya "R1, R2" gibi grup.</summary>
    public string Ref { get; init; } = "";

    /// <summary>Tasarım (Value), ör. "10uF", "MAX485ED-HTC".</summary>
    public string Value { get; init; } = "";

    /// <summary>Ayak izi, ör. "C_0805_2012Metric".</summary>
    public string Footprint { get; init; } = "";

    /// <summary>Kartta adet.</summary>
    public int QuantityPerBoard { get; init; }

    public string Note { get; init; } = "";
}

public sealed record BomLineResult(
    BomLine Line,
    string Package,
    string Key,
    Part? Part,
    PartMatchType Status,
    PriceSelection? Price,
    decimal LineTotalExclVat,
    decimal LineTotalInclVat);

/// <param name="PricedTotal">Fiyatlanan_toplam = Tam + Yaklaşık + Tahmini (BOM_malzeme, kart başına, KDV hariç).</param>
/// <param name="UnpricedCount">"Yok" satır sayısı (uyarı).</param>
public sealed record BomSummary(
    decimal ExactTotal,
    decimal ApproximateTotal,
    decimal EstimatedTotal,
    decimal PricedTotal,
    int UnpricedCount);

public sealed record BomResult(IReadOnlyList<BomLineResult> Lines, BomSummary Summary);

/// <summary>Parça kataloğu: anahtara göre arama (büyük/küçük harf duyarsız, Excel MATCH ile aynı).</summary>
public sealed class PartCatalog
{
    // Excel MATCH gibi büyük/küçük harf duyarsız: "10k|R_0805" = "10K|R_0805".
    private readonly Dictionary<string, Part> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _duplicates = [];

    public PartCatalog(IEnumerable<Part> parts)
    {
        foreach (var part in parts)
        {
            if (!_byKey.TryAdd(part.Key, part))
                _duplicates.Add(part.Key);
        }
    }

    /// <summary>Aynı anahtarla birden çok kayıt; ilk kayıt kullanılır, arayüzde uyarı gösterilmeli.</summary>
    public IReadOnlyList<string> DuplicateKeys => _duplicates;

    public Part? Find(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>Eşleştirmede kullanılan kayıtlar (anahtar tekrarında ilki).</summary>
    public IEnumerable<Part> Parts => _byKey.Values;
}

/// <summary>BOM ↔ parça veritabanı eşleştirmesi ve BOM özetleri (prompt.md bölüm 7).</summary>
public static class BomMatcher
{
    /// <param name="boardQuantity">Ürün/satır adedi; yalnızca kademeli fiyat seçiminde kullanılır (bölüm 17).</param>
    public static BomResult Match(IEnumerable<BomLine> lines, PartCatalog catalog, int boardQuantity, decimal vatRate)
    {
        var results = new List<BomLineResult>();
        foreach (var line in lines)
        {
            var package = PartKey.PackageFromFootprint(line.Footprint);
            var key = PartKey.Create(line.Value, package);
            var part = catalog.Find(key);

            // Eşleşen kayıt bulunup fiyatı ve türü doluysa satırın türü kayıttakini alır; aksi hâlde "Yok".
            // Excel: IF(Q="", "Yok", IF(OR(INDEX(tür)="", INDEX(fiyat)=""), "Yok", INDEX(tür)))
            if (part is null || !part.HasPrice || part.MatchType == PartMatchType.None)
            {
                results.Add(new BomLineResult(line, package, key, part, PartMatchType.None, null, 0m, 0m));
                continue;
            }

            var price = PartPricing.ForProduct(part, line.QuantityPerBoard, boardQuantity);
            var totalExcl = line.QuantityPerBoard * price.UnitPrice!.Value;  // Satır_toplamı_KDVhariç = Adet × Birim_fiyat
            results.Add(new BomLineResult(line, package, key, part, part.MatchType, price,
                totalExcl, totalExcl * (1 + vatRate)));                      // KDV dahil = × (1 + KDV)
        }

        decimal SumOf(PartMatchType t) => results.Where(r => r.Status == t).Sum(r => r.LineTotalExclVat);
        var exact = SumOf(PartMatchType.Exact);
        var approx = SumOf(PartMatchType.Approximate);
        var estimated = SumOf(PartMatchType.Estimated);

        var summary = new BomSummary(exact, approx, estimated, exact + approx + estimated,
            results.Count(r => r.Status == PartMatchType.None));
        return new BomResult(results, summary);
    }
}

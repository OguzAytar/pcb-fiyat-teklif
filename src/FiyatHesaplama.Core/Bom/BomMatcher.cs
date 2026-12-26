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

    /// <summary>
    /// Maliyetsiz satır (test noktası, montaj deliği…): parça aranmaz, maliyete ve malzeme ihtiyacına girmez, "fiyatsız" sayılmaz.
    /// KiCad'dan yeniden içe aktarmada aynı Değer + Kılıf'lı satıra taşınır (<see cref="BomSubstitutes.CarryOver"/>).
    /// </summary>
    public bool IsCostFree { get; init; }

    /// <summary>
    /// Bu üründe kalıcı olarak onaylanmış alternatif parça (ör. MAX3485ESA+ yerine MAX3485ESA). Doluysa maliyet,
    /// malzeme ihtiyacı ve stok bu parçayla hesaplanır. Parça silinmişse yok sayılır, ana parça kullanılır.
    /// </summary>
    public Guid? SubstitutePartId { get; init; }
}

/// <param name="Part">Satırda kullanılan parça: onaylı alternatif varsa o, yoksa ana kayıt.</param>
/// <param name="IsSubstitute">Ana kayıt yerine onaylı bir alternatif kullanılıyor.</param>
public sealed record BomLineResult(
    BomLine Line,
    string Package,
    string Key,
    Part? Part,
    PartMatchType Status,
    PriceSelection? Price,
    decimal LineTotalExclVat,
    decimal LineTotalInclVat,
    bool IsSubstitute = false);

/// <param name="PricedTotal">Fiyatlanan_toplam = Tam + Yaklaşık + Tahmini (BOM_malzeme, kart başına, KDV hariç).</param>
/// <param name="UnpricedCount">"Yok" satır sayısı (uyarı).</param>
public sealed record BomSummary(
    decimal ExactTotal,
    decimal ApproximateTotal,
    decimal EstimatedTotal,
    decimal PricedTotal,
    int UnpricedCount);

public sealed record BomResult(IReadOnlyList<BomLineResult> Lines, BomSummary Summary);

/// <summary>Bir BOM satırının hangi parçayı kullandığı.</summary>
/// <param name="Primary">Değer + Kılıf anahtarının ana kaydı (eşleşme yoksa null).</param>
/// <param name="Effective">Gerçekte kullanılan: teklif onayı, yoksa ürün onayı, yoksa ana kayıt.</param>
public sealed record PartResolution(string Key, string Package, Part? Primary, Part? Effective)
{
    public bool IsSubstitute => Effective is not null && Effective.Id != Primary?.Id;
}

/// <summary>
/// Parça kataloğu: anahtara göre arama (büyük/küçük harf duyarsız, Excel MATCH ile aynı) ve alternatifler.
/// Aynı anahtarda birden çok kayıt olabilir (farklı marka); eşleştirme "ana" kayıtla yapılır.
/// </summary>
public sealed class PartCatalog
{
    // Excel MATCH gibi büyük/küçük harf duyarsız: "10k|R_0805" = "10K|R_0805".
    private readonly Dictionary<string, Part> _primaryByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Part>> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, Part> _byId = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _links = [];
    private readonly Dictionary<Guid, int> _groupOf = [];             // parça → alternatif grubu (bağlı bileşen)
    private readonly Dictionary<int, List<Part>> _groups = [];
    private readonly List<string> _duplicates = [];
    private readonly Dictionary<string, Part> _byAlias = new(StringComparer.OrdinalIgnoreCase);      // "ARTI|SW_PUSH" → kayıt
    private readonly Dictionary<string, Part> _anyValueByPackage = new(StringComparer.OrdinalIgnoreCase); // "SW_PUSH" → kayıt

    public PartCatalog(IEnumerable<Part> parts)
    {
        foreach (var part in parts)
        {
            if (!_byId.TryAdd(part.Id, part)) continue;
            if (!_byKey.TryGetValue(part.Key, out var group)) _byKey[part.Key] = group = [];
            group.Add(part);
        }

        foreach (var (key, group) in _byKey)
        {
            // Ana kayıt: ilk "ana" işaretli; hiçbiri işaretli değilse ilk kayıt. Birden çok ana = belirsiz, uyarılır.
            var primaries = group.Where(p => p.IsPrimary).ToList();
            _primaryByKey[key] = primaries.FirstOrDefault() ?? group[0];
            if (primaries.Count > 1) _duplicates.Add(key);
        }

        // Eş değerler ve değerden bağımsız eşleşme yalnızca kendi anahtarının ana kaydında geçerlidir (marka alternatifleri
        // ana kayda bağlanır). Tam anahtar her zaman önceliklidir; çakışan eş değer ya da kılıf kaydı uyarılır.
        foreach (var primary in _primaryByKey.Values)
        {
            foreach (var alias in primary.ValueAliases)
            {
                var aliasKey = PartKey.Create(alias, primary.Package);
                if (_primaryByKey.ContainsKey(aliasKey)) continue;
                if (!_byAlias.TryAdd(aliasKey, primary) && _byAlias[aliasKey].Id != primary.Id) _duplicates.Add(aliasKey);
            }
            if (primary.MatchAnyValue && primary.Package.Length > 0 && !_anyValueByPackage.TryAdd(primary.Package, primary))
                _duplicates.Add($"(her değer)|{primary.Package}");
        }

        foreach (var part in _byId.Values)
            foreach (var other in part.LinkedAlternativeIds)
                if (other != part.Id && _byId.ContainsKey(other))
                {
                    Link(part.Id, other);
                    Link(other, part.Id);
                }

        BuildGroups();
    }

    /// <summary>Alternatif grupları: aynı anahtar ve elle bağlar üzerinden bağlı bileşenler (bir kez hesaplanır).</summary>
    private void BuildGroups()
    {
        var next = 0;
        foreach (var start in _byId.Values)
        {
            if (_groupOf.ContainsKey(start.Id)) continue;
            var members = new List<Part>();
            var queue = new Queue<Part>([start]);
            _groupOf[start.Id] = next;
            while (queue.TryDequeue(out var current))
            {
                members.Add(current);
                var neighbours = _byKey[current.Key].Concat((_links.GetValueOrDefault(current.Id) ?? []).Select(id => _byId[id]));
                foreach (var n in neighbours)
                    if (_groupOf.TryAdd(n.Id, next)) queue.Enqueue(n);
            }
            _groups[next++] = members;
        }
    }

    private void Link(Guid a, Guid b)
    {
        if (!_links.TryGetValue(a, out var set)) _links[a] = set = [];
        set.Add(b);
    }

    /// <summary>Aynı anahtarla birden çok "ana" kayıt; ilki kullanılır, arayüzde uyarı gösterilmeli.</summary>
    public IReadOnlyList<string> DuplicateKeys => _duplicates;

    /// <summary>
    /// Anahtarın ana kaydı. Sıra: tam anahtar ("10K|R_0805"), eş değer ("ARTI" → buton kaydı), değerden bağımsız kayıt
    /// (aynı kılıf). Son ikisi yalnızca kullanıcı tanımladıysa devreye girer; varsayılan davranış Excel ile aynıdır.
    /// </summary>
    public Part? Find(string key)
    {
        if (_primaryByKey.TryGetValue(key, out var exact)) return exact;
        if (_byAlias.TryGetValue(key, out var alias)) return alias;
        var bar = key.LastIndexOf('|');
        return bar >= 0 && _anyValueByPackage.Count > 0 ? _anyValueByPackage.GetValueOrDefault(key[(bar + 1)..]) : null;
    }

    /// <summary>Yalnızca tam anahtarın ana kaydı (eş değer ve kılıf eşleşmesi olmadan).</summary>
    public Part? FindExact(string key) => _primaryByKey.GetValueOrDefault(key);

    public Part? FindById(Guid id) => _byId.GetValueOrDefault(id);

    /// <summary>Tüm kayıtlar (alternatif markalar dahil).</summary>
    public IEnumerable<Part> Parts => _byId.Values;

    /// <summary>Kayıt kendi anahtarının ana kaydı mı?</summary>
    public bool IsPrimaryOfKey(Part part) => Find(part.Key)?.Id == part.Id;

    /// <summary>
    /// Bir parçanın alternatifleri: aynı Değer + Kılıf'taki diğer kayıtlar ve elle bağlananlar, geçişli olarak
    /// (A↔B ve B↔C ise A'nın alternatifi C'dir). Ana kayıtlar önce, sonra değer ve üreticiye göre.
    /// </summary>
    public IReadOnlyList<Part> Alternatives(Part part)
    {
        if (!_groupOf.TryGetValue(part.Id, out var group)) return [];
        return _groups[group].Where(p => p.Id != part.Id)
            .OrderByDescending(IsPrimaryOfKey)
            .ThenBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Manufacturer, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>İki kayıt birbirinin alternatifi mi (aynı grupta)? Aynı kayıt için de doğru.</summary>
    public bool AreAlternatives(Guid a, Guid b) =>
        _groupOf.TryGetValue(a, out var ga) && _groupOf.TryGetValue(b, out var gb) && ga == gb;

    /// <summary>
    /// BOM satırının kullandığı parça. Öncelik: teklife özel onay (<paramref name="quoteSubstitutions"/>: ürünün
    /// kullandığı parça → yerine geçen), sonra ürün onayı (<see cref="BomLine.SubstitutePartId"/>), sonra ana kayıt.
    /// Onay yalnızca seçilen parça hâlâ ana kaydın alternatifiyse geçerlidir: bağ kaldırılırsa, BOM satırının değeri
    /// değişirse ya da parça silinirse onay yok sayılır ve ana kayda dönülür (sessizce yanlış parça kullanılmaz).
    /// Ana kayıt önce şartname kuralıyla (ayak izinin ilk iki parçası) aranır; kayıt yoksa tam ayak izi adıyla. Böylece
    /// kılıfı ikiden çok parçalı kayıtlar da ("LED_Panel_320x160") bağlanır, kuralla eşleşen satırlar değişmez.
    /// </summary>
    public PartResolution Resolve(BomLine line, IReadOnlyDictionary<Guid, Guid>? quoteSubstitutions = null)
    {
        var package = PartKey.PackageFromFootprint(line.Footprint);
        var key = PartKey.Create(line.Value, package);
        var primary = Find(key);
        if (primary is null)
        {
            var fullName = PartKey.FootprintName(line.Footprint);
            var fullKey = PartKey.Create(line.Value, fullName);
            if (Find(fullKey) is { } byFullName) (package, key, primary) = (fullName, fullKey, byFullName);
        }

        var effective = primary;
        if (primary is not null && line.SubstitutePartId is { } id && AreAlternatives(primary.Id, id))
            effective = _byId[id];
        if (effective is not null && quoteSubstitutions is not null
            && quoteSubstitutions.TryGetValue(effective.Id, out var quoteId) && AreAlternatives(effective.Id, quoteId))
            effective = _byId[quoteId];

        return new PartResolution(key, package, primary, effective);
    }
}

/// <summary>BOM ↔ parça veritabanı eşleştirmesi ve BOM özetleri (prompt.md bölüm 7).</summary>
public static class BomMatcher
{
    /// <param name="boardQuantity">Ürün/satır adedi; yalnızca kademeli fiyat seçiminde kullanılır (bölüm 17).</param>
    /// <param name="quoteSubstitutions">Teklife özel alternatif onayları (yalnızca iç maliyet farkı için).</param>
    public static BomResult Match(IEnumerable<BomLine> lines, PartCatalog catalog, int boardQuantity, decimal vatRate,
        IReadOnlyDictionary<Guid, Guid>? quoteSubstitutions = null)
    {
        var results = new List<BomLineResult>();
        foreach (var line in lines)
        {
            var resolved = catalog.Resolve(line, quoteSubstitutions);
            var part = resolved.Effective;

            if (line.IsCostFree)
            {
                results.Add(new BomLineResult(line, resolved.Package, resolved.Key, part, PartMatchType.NotCosted, null, 0m, 0m));
                continue;
            }

            // Eşleşen kayıt bulunup fiyatı ve türü doluysa satırın türü kayıttakini alır; aksi hâlde "Yok".
            // Excel: IF(Q="", "Yok", IF(OR(INDEX(tür)="", INDEX(fiyat)=""), "Yok", INDEX(tür)))
            if (part is null || !part.HasPrice || part.MatchType == PartMatchType.None)
            {
                results.Add(new BomLineResult(line, resolved.Package, resolved.Key, part, PartMatchType.None, null, 0m, 0m,
                    resolved.IsSubstitute));
                continue;
            }

            var price = PartPricing.ForProduct(part, line.QuantityPerBoard, boardQuantity);
            var totalExcl = line.QuantityPerBoard * price.UnitPrice!.Value;  // Satır_toplamı_KDVhariç = Adet × Birim_fiyat
            results.Add(new BomLineResult(line, resolved.Package, resolved.Key, part, part.MatchType, price,
                totalExcl, totalExcl * (1 + vatRate), resolved.IsSubstitute));   // KDV dahil = × (1 + KDV)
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

/// <summary>BOM yenilenirken (KiCad, yeni revizyon, Excel) ürün düzeyindeki alternatif onaylarını ve "maliyetsiz" işaretlerini korur.</summary>
public static class BomSubstitutes
{
    /// <summary>
    /// Yeni satırlara, eski BOM'da aynı Değer + Kılıf anahtarlı satırın onaylı alternatifini taşır.
    /// Yeni satırda zaten bir onay varsa ona dokunulmaz.
    /// </summary>
    public static IReadOnlyList<BomLine> CarryOver(IEnumerable<BomLine> oldLines, IEnumerable<BomLine> newLines)
    {
        static string KeyOf(BomLine l) => PartKey.Create(l.Value, PartKey.PackageFromFootprint(l.Footprint));
        var chosen = oldLines
            .Where(l => l.SubstitutePartId is not null)
            .GroupBy(KeyOf, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SubstitutePartId, StringComparer.OrdinalIgnoreCase);
        // "Maliyetsiz" işareti de taşınır: yeni revizyonda test noktalarını yeniden işaretlemek gerekmesin.
        var costFree = oldLines.Where(l => l.IsCostFree).Select(KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return newLines
            .Select(l => l.SubstitutePartId is null && chosen.TryGetValue(KeyOf(l), out var id) ? l with { SubstitutePartId = id } : l)
            .Select(l => !l.IsCostFree && costFree.Contains(KeyOf(l)) ? l with { IsCostFree = true } : l)
            .ToList();
    }
}

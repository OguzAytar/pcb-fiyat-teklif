namespace FiyatHesaplama.Core.Bom;

/// <summary>Bir Ref'in iki BOM arasındaki değişimi (bölüm 19).</summary>
public enum BomChangeKind
{
    /// <summary>Yeni BOM'da var, eskide yok.</summary>
    Added,

    /// <summary>Eski BOM'da var, yenide yok.</summary>
    Removed,

    /// <summary>Aynı Ref için Value veya Kılıf değişmiş.</summary>
    Changed,

    /// <summary>Value ve Kılıf aynı, Ref başına adet değişmiş.</summary>
    QuantityChanged,
}

/// <summary>Tek bir Ref (ör. "R1"). Grup satırının adedi Ref'lere eşit bölünür: "R1, R2" × 2 → her biri 1.</summary>
public sealed record BomRefEntry(string Ref, string Value, string Package, decimal Quantity);

public sealed record BomDiffRow(BomChangeKind Kind, string Ref, BomRefEntry? Old, BomRefEntry? New);

/// <param name="OldMaterialPerBoard">Eski BOM_malzeme (TRY/kart, KDV hariç).</param>
/// <param name="NewUnpricedCount">Yeni BOM'da fiyatsız olup eskide fiyatsız olmayan satır sayısı.</param>
public sealed record BomComparisonResult(
    IReadOnlyList<BomDiffRow> Rows,
    int UnchangedCount,
    decimal OldMaterialPerBoard,
    decimal NewMaterialPerBoard,
    int NewUnpricedCount)
{
    public decimal Difference => NewMaterialPerBoard - OldMaterialPerBoard;

    public bool HasChanges => Rows.Count > 0;

    public int Count(BomChangeKind kind) => Rows.Count(r => r.Kind == kind);
}

/// <summary>
/// BOM revizyon karşılaştırması (prompt.md bölüm 19). Satırlar Ref bazında karşılaştırılır;
/// Ref'i olmayan satırlar "Value|Kılıf" anahtarıyla tanınır.
/// </summary>
public static class BomComparer
{
    private static readonly char[] RefSeparators = [',', ';', ' ', '\t'];

    public static IReadOnlyList<string> SplitRefs(string? refText) =>
        (refText ?? "").Split(RefSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Satırları Ref'lere açar. Aynı Ref birden çok satırda geçerse adetler toplanır.</summary>
    public static IReadOnlyDictionary<string, BomRefEntry> Expand(IEnumerable<BomLine> lines)
    {
        var result = new Dictionary<string, BomRefEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var package = PartKey.PackageFromFootprint(line.Footprint);
            var value = line.Value.Trim();
            var refs = SplitRefs(line.Ref);
            if (refs.Count == 0) refs = [$"({PartKey.Create(value, package)})"];

            var perRef = (decimal)line.QuantityPerBoard / refs.Count;
            foreach (var r in refs)
            {
                result[r] = result.TryGetValue(r, out var existing)
                    ? existing with { Quantity = existing.Quantity + perRef }
                    : new BomRefEntry(r, value, package, perRef);
            }
        }
        return result;
    }

    public static BomComparisonResult Compare(
        IReadOnlyList<BomLine> oldBom, IReadOnlyList<BomLine> newBom, PartCatalog catalog, int boardQuantity, decimal vatRate)
    {
        var before = Expand(oldBom);
        var after = Expand(newBom);
        var rows = new List<BomDiffRow>();
        var unchanged = 0;

        foreach (var r in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase))
        {
            before.TryGetValue(r, out var o);
            after.TryGetValue(r, out var n);
            BomChangeKind? kind = (o, n) switch
            {
                (null, not null) => BomChangeKind.Added,
                (not null, null) => BomChangeKind.Removed,
                ({ } a, { } b) when !SamePart(a, b) => BomChangeKind.Changed,
                ({ } a, { } b) when a.Quantity != b.Quantity => BomChangeKind.QuantityChanged,
                _ => null,
            };
            if (kind is { } k) rows.Add(new BomDiffRow(k, r, o, n));
            else unchanged++;
        }

        rows.Sort((x, y) => x.Kind != y.Kind ? x.Kind.CompareTo(y.Kind) : NaturalRefComparer.Instance.Compare(x.Ref, y.Ref));

        var quantity = Math.Max(1, boardQuantity);
        var oldResult = BomMatcher.Match(oldBom, catalog, quantity, vatRate);
        var newResult = BomMatcher.Match(newBom, catalog, quantity, vatRate);
        var oldUnpriced = oldResult.Lines.Where(l => l.Status == PartMatchType.None)
            .Select(l => l.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newUnpriced = newResult.Lines.Count(l => l.Status == PartMatchType.None && !oldUnpriced.Contains(l.Key));

        return new BomComparisonResult(rows, unchanged,
            oldResult.Summary.PricedTotal, newResult.Summary.PricedTotal, newUnpriced);
    }

    /// <summary>
    /// "Mevcut ürünü güncelle": Anahtarı (Value|Kılıf) değişmeyen satırların notları yeni BOM'a taşınır.
    /// Yeni satırda zaten not varsa (KiCad'den gelmiş) o korunur.
    /// </summary>
    public static IReadOnlyList<BomLine> CarryNotes(IReadOnlyList<BomLine> oldBom, IReadOnlyList<BomLine> newBom)
    {
        var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in oldBom.Where(l => !string.IsNullOrWhiteSpace(l.Note)))
            notes.TryAdd(KeyOf(line), line.Note);

        return newBom
            .Select(l => string.IsNullOrWhiteSpace(l.Note) && notes.TryGetValue(KeyOf(l), out var note) ? l with { Note = note } : l)
            .ToList();
    }

    private static string KeyOf(BomLine line) => PartKey.Create(line.Value, PartKey.PackageFromFootprint(line.Footprint));

    private static bool SamePart(BomRefEntry a, BomRefEntry b) =>
        string.Equals(a.Value, b.Value, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Package, b.Package, StringComparison.OrdinalIgnoreCase);
}

/// <summary>"R2" &lt; "R10" sıralaması: harf öneki, sonra sayı.</summary>
public sealed class NaturalRefComparer : IComparer<string>
{
    public static NaturalRefComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        var (px, nx) = Split(x ?? "");
        var (py, ny) = Split(y ?? "");
        var byPrefix = string.Compare(px, py, StringComparison.OrdinalIgnoreCase);
        if (byPrefix != 0) return byPrefix;
        return nx != ny ? nx.CompareTo(ny) : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
    }

    private static (string Prefix, long Number) Split(string s)
    {
        var i = s.Length;
        while (i > 0 && char.IsDigit(s[i - 1])) i--;
        return (s[..i], i < s.Length && long.TryParse(s[i..], out var n) ? n : -1);
    }
}

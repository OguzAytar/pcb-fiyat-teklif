namespace FiyatHesaplama.Core.Bom;

/// <summary>Parça Veritabanı'nda kaydı olmayan bir Değer + Kılıf ve onu kullanan referanslar.</summary>
public sealed record MissingPart(string Value, string Package, IReadOnlyList<string> Refs, int QuantityPerBoard)
{
    public string Key => PartKey.Create(Value, Package);

    /// <summary>"RELAY_X | Relay_SPDT (K1, K2)".</summary>
    public string Display => $"{Value} | {(Package.Length > 0 ? Package : "kılıf yok")} ({string.Join(", ", Refs)})";

    /// <summary>Yeni, fiyatsız parça kaydı: fiyat girilene kadar BOM'da "Yok" kalır.</summary>
    public Part ToNewPart(string note) => new() { Value = Value, Package = Package, UnitPrice = null, Note = note };
}

/// <summary>
/// BOM içe aktarıldıktan sonra kısa durum: kaç satır fiyatlı, kaçı maliyetsiz, hangi parçaların hiç kaydı yok, hangilerinin
/// kaydı var ama fiyatı yok, hangi satırlar test noktası / montaj deliği gibi görünüyor. Eşleşme sonucu
/// (<see cref="BomResult"/>) üzerinden hesaplanır; formül ya da eşleştirme kuralı içermez.
/// </summary>
/// <param name="CostFreeSuggestions">Henüz maliyetsiz işaretlenmemiş, test noktası / montaj deliği gibi görünen satırlar.</param>
public sealed record BomImportSummary(
    int LineCount,
    int PricedLineCount,
    int CostFreeLineCount,
    IReadOnlyList<MissingPart> Missing,
    IReadOnlyList<Part> UnpricedRecords,
    IReadOnlyList<BomLine> CostFreeSuggestions)
{
    public int UnpricedLineCount => LineCount - PricedLineCount - CostFreeLineCount;

    public bool IsComplete => UnpricedLineCount == 0 && CostFreeSuggestions.Count == 0;

    public static BomImportSummary From(BomResult bom)
    {
        var suggestions = CostFreeLines.Suggestions(bom.Lines.Select(l => l.Line));
        var suggested = suggestions.Select(l => l.Id).ToHashSet();
        // Önerilen satırlar eksik parça listesine girmez: maliyetsiz işaretlenecekleri için kayıt açmak gereksiz.
        var open = bom.Lines.Where(l => l.Status == PartMatchType.None && !suggested.Contains(l.Line.Id)).ToList();

        var missing = open
            .Where(l => l.Part is null && l.Line.Value.Trim().Length > 0)
            .GroupBy(l => l.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MissingPart(g.First().Line.Value.Trim(), g.First().Package,
                g.Select(l => l.Line.Ref).Where(r => r.Length > 0).ToList(), g.Sum(l => l.Line.QuantityPerBoard)))
            .ToList();

        var unpricedRecords = open
            .Where(l => l.Part is not null)
            .Select(l => l.Part!)
            .DistinctBy(p => p.Id)
            .ToList();

        return new BomImportSummary(
            bom.Lines.Count,
            bom.Lines.Count(l => l.Status is not (PartMatchType.None or PartMatchType.NotCosted)),
            bom.Lines.Count(l => l.Status == PartMatchType.NotCosted),
            missing, unpricedRecords, suggestions);
    }
}

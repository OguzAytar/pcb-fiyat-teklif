using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.Core.Inventory;

/// <summary>Sayım dosyasındaki bir satır: Özdisan kodu ve sayılan adet.</summary>
public sealed record CountedItem(string Code, int Counted);

/// <summary>Sayım içe aktarma sonucu.</summary>
/// <param name="Adjustments">Fark kadar "Sayım düzeltmesi" hareketleri (fark 0 olanlar için hareket yazılmaz).</param>
/// <param name="UnknownCodes">Parça veritabanında bulunmayan kodlar.</param>
/// <param name="Unchanged">Sayımı stokla aynı olan parça sayısı.</param>
public sealed record StockCountResult(IReadOnlyList<StockMovement> Adjustments, IReadOnlyList<string> UnknownCodes, int Unchanged);

/// <summary>Sayım içe aktarma (bölüm 12): sayılan adet ile stok arasındaki fark kadar düzeltme hareketi.</summary>
public static class StockCount
{
    public static StockCountResult Reconcile(IEnumerable<CountedItem> counts, IEnumerable<Part> parts,
        IReadOnlyDictionary<Guid, int> onHand, DateTime date, string source)
    {
        var byCode = parts
            .Where(p => !string.IsNullOrWhiteSpace(p.OzdisanCode))
            .GroupBy(p => p.OzdisanCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var adjustments = new List<StockMovement>();
        var unknown = new List<string>();
        var unchanged = 0;

        // Aynı kod dosyada birden çok kez geçerse sayımlar toplanır (ör. iki raftaki aynı parça).
        foreach (var group in counts.GroupBy(c => c.Code.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            if (!byCode.TryGetValue(group.Key, out var part))
            {
                unknown.Add(group.Key);
                continue;
            }

            var difference = group.Sum(c => c.Counted) - onHand.GetValueOrDefault(part.Id);
            if (difference == 0)
            {
                unchanged++;
                continue;
            }
            adjustments.Add(new StockMovement(Guid.NewGuid(), date, part.Id, StockMovementKind.CountAdjustment,
                difference, Source: source, Note: "Sayım"));
        }

        return new StockCountResult(adjustments, unknown, unchanged);
    }
}

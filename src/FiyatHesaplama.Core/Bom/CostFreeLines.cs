namespace FiyatHesaplama.Core.Bom;

/// <summary>
/// Maliyeti olmayan BOM satırlarının tanınması: test noktası, montaj deliği, fiducial. Yalnızca öneri içindir;
/// satırı "maliyetsiz" yapmak kullanıcının onayıyla olur (<see cref="BomLine.IsCostFree"/>).
/// </summary>
public static class CostFreeLines
{
    /// <summary>KiCad'in standart kütüphanelerinde bu satırların ayak izi adı bunlarla başlar.</summary>
    private static readonly string[] FootprintPrefixes = ["TestPoint", "MountingHole", "Fiducial"];

    /// <summary>
    /// Ayak izi (kütüphane öneki atılarak) TestPoint / MountingHole / Fiducial ile başlıyor mu?
    /// "TestPoint:TestPoint_Pad_D1.5mm" ve "MountingHole_3.2mm_M3" → evet.
    /// </summary>
    public static bool LooksCostFree(BomLine line)
    {
        var footprint = line.Footprint.Trim();
        var colon = footprint.LastIndexOf(':');
        if (colon >= 0) footprint = footprint[(colon + 1)..];
        return FootprintPrefixes.Any(p => footprint.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Henüz işaretlenmemiş ama maliyetsiz görünen satırlar.</summary>
    public static IReadOnlyList<BomLine> Suggestions(IEnumerable<BomLine> bom) =>
        bom.Where(l => !l.IsCostFree && LooksCostFree(l)).ToList();
}

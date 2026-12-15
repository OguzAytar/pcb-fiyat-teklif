using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.Core.Inventory;

/// <summary>
/// Hangi parçanın hangi tedarikçiden alınacağı. Her parça tek bir tedarikçiye düşer; böylece iki sepete birden girip iki kez
/// alınmaz. Varsayılan <see cref="Part.DefaultPurchaseCode"/>; Malzeme İhtiyacı'ndaki elle seçim (oturum boyunca) onu ezer.
/// Seçilen tedarikçideki kod sonradan silinirse parça varsayılana döner.
/// </summary>
public sealed class PurchaseSuppliers
{
    private readonly Dictionary<Guid, string> _chosen = [];

    /// <summary>Parçanın alınacağı tedarikçi ve oradaki kodu; hiçbir tedarikçide kodu yoksa null.</summary>
    public SupplierCode? For(Part part) =>
        _chosen.TryGetValue(part.Id, out var supplier)
            ? part.AllSupplierCodes.FirstOrDefault(c => SupplierPriceList.SameSupplier(c.Supplier, supplier)) ?? part.DefaultPurchaseCode
            : part.DefaultPurchaseCode;

    /// <summary>Parçayı tedarikçiye atar. Parçanın orada kodu yoksa hiçbir şey değişmez ve false döner.</summary>
    public bool Choose(Part part, string supplier)
    {
        if (part.CodeFor(supplier).Length == 0) return false;
        if (part.DefaultPurchaseCode is { } d && SupplierPriceList.SameSupplier(d.Supplier, supplier)) _chosen.Remove(part.Id);
        else _chosen[part.Id] = supplier;
        return true;
    }

    /// <summary>O tedarikçide kodu olan tüm parçaları ona atar (ör. hepsini LCSC'den almak için). Atanan parça sayısını döner.</summary>
    public int ChooseAll(IEnumerable<Part> parts, string supplier) => parts.Count(p => Choose(p, supplier));

    /// <summary>Elle seçimleri siler: herkes varsayılan tedarikçisine döner.</summary>
    public void Reset() => _chosen.Clear();

    /// <summary>Elle seçim var mı?</summary>
    public bool HasChoices => _chosen.Count > 0;

    /// <summary>Alınacak tedarikçi dışındaki kodlar: "Özdisan: OZ-1K; Mouser: 603-1K" (yoksa "").</summary>
    public static string OtherCodes(Part part, SupplierCode? chosen) =>
        string.Join("; ", part.AllSupplierCodes
            .Where(c => chosen is null || !SupplierPriceList.SameSupplier(c.Supplier, chosen.Supplier))
            .Select(c => $"{c.Supplier}: {c.Code}"));
}

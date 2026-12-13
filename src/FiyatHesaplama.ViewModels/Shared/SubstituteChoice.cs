using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.ViewModels.Shared;

/// <summary>
/// Bir BOM parçası için seçilebilecek kayıt: ana kayıt ya da alternatiflerinden biri. BOM ekranında (ürün onayı)
/// ve Teklifler ekranında (teklife özel onay) aynı tabloyla gösterilir.
/// </summary>
/// <param name="Available">Kullanılabilir stok (stok − onaylı teklif rezervasyonları); stok bilgisi yoksa null.</param>
/// <param name="IsCurrent">Şu an kullanılan kayıt.</param>
/// <param name="IsBase">Onaysız durumda kullanılacak kayıt (BOM\'da ana kayıt, teklifte ürünün kullandığı).</param>
public sealed record SubstituteChoice(
    Guid PartId, string Value, string Package, string Manufacturer, string ManufacturerPartNumber,
    string Tolerance, string Rating, decimal? UnitPrice, int MinimumOrderQuantity, int? Available,
    bool IsCurrent, bool IsBase)
{
    public string PriceText => UnitPrice is { } p ? TrFormat.Money(p) : "—";

    public string AvailableText => Available?.ToString(TrFormat.Culture) ?? "";

    /// <summary>Temel kaydın adı: BOM'da "Ana", teklifte "Üründeki" (ürün onaylı bir alternatif kullanıyor olabilir).</summary>
    public string BaseLabel { get; init; } = "Ana";

    public string Role => IsBase ? BaseLabel : "Alternatif";

    /// <summary>Açılır listede: "Alternatif: MAX3485ESA · Maxim · stok 40 · 12,50".</summary>
    public string OptionText => $"{Role}: {Title}" + (Available is null ? "" : $" · stok {AvailableText}") + $" · {PriceText}";

    /// <summary>"MAX3485ESA · Maxim · %1": onay sorusunda ve özetlerde.</summary>
    public string Title => string.Join(" · ", new[] { ManufacturerPartNumber.Length > 0 ? ManufacturerPartNumber : Value, Manufacturer }
        .Where(s => s.Length > 0));

    /// <summary>
    /// <paramref name="basePart"/> ve alternatifleri. Fiyat <paramref name="quantity"/> adetlik alıma göre seçilir
    /// (kademe varsa). Sıra: temel kayıt, sonra katalog sırası (ana kayıtlar, değer, üretici).
    /// </summary>
    public static IReadOnlyList<SubstituteChoice> For(
        Part basePart, Guid currentId, PartCatalog catalog, int quantity, IReadOnlyDictionary<Guid, int>? available,
        string baseLabel = "Ana")
    {
        SubstituteChoice Make(Part p) => new(
            p.Id, p.Value, p.Package, p.Manufacturer, p.ManufacturerPartNumber, p.Tolerance, p.Rating,
            p.HasPrice ? PartPricing.ForPurchase(p, Math.Max(1, quantity)).UnitPrice : null,
            p.MinimumOrderQuantity,
            available is null ? null : available.GetValueOrDefault(p.Id),
            p.Id == currentId, p.Id == basePart.Id) { BaseLabel = baseLabel };

        return [Make(basePart), .. catalog.Alternatives(basePart).Select(Make)];
    }

    /// <summary>
    /// Onay sorusunda gösterilen fark özeti: "Tolerans: %5 → %1 · Fiyat: 0,08 → 0,11 · Stok: 0 → 40".
    /// Aynı olan özellikler yazılmaz.
    /// </summary>
    public static string Differences(SubstituteChoice from, SubstituteChoice to)
    {
        var parts = new List<string>();
        void Add(string label, string a, string b)
        {
            if (!string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase))
                parts.Add($"{label}: {(a.Length > 0 ? a : "—")} → {(b.Length > 0 ? b : "—")}");
        }
        Add("Değer", from.Value, to.Value);
        Add("Kılıf", from.Package, to.Package);
        Add("Üretici", from.Manufacturer, to.Manufacturer);
        Add("Tolerans", from.Tolerance, to.Tolerance);
        Add("Güç / gerilim", from.Rating, to.Rating);
        Add("Birim fiyat", from.PriceText, to.PriceText);
        Add("Min. alım", from.MinimumOrderQuantity.ToString(TrFormat.Culture), to.MinimumOrderQuantity.ToString(TrFormat.Culture));
        if (from.Available is not null) Add("Kullanılabilir stok", from.AvailableText, to.AvailableText);
        return string.Join("\n", parts);
    }
}

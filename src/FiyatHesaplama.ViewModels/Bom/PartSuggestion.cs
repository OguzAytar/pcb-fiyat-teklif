using System.Globalization;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.ViewModels.Bom;

/// <summary>
/// BOM satırına yazarken çıkan parça önerisi. Seçilince satırın Value'su ve ayak izi bu kayda bağlanacak şekilde dolar
/// (<see cref="BomLineViewModel.UsePartCommand"/>); marka alternatifi seçilirse satır o kaydı onaylı alternatif olarak kullanır.
/// </summary>
/// <param name="IsPrimary">Kendi Değer + Kılıf anahtarının ana kaydı. Değilse aynı anahtardaki başka marka (alternatif).</param>
/// <param name="Detail">"MAX3485ESA · Maxim · RS-485 alıcı-verici" gibi kısa tanım.</param>
public sealed record PartSuggestion(
    Guid PartId, string Value, string Package, string Detail, string PriceText, bool HasPrice, bool IsPrimary, string SearchText)
{
    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    private const CompareOptions IgnoreCase = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>Kaydın görünen etiketi: "Alternatif marka" ya da boş.</summary>
    public string RoleText => IsPrimary ? "" : "alternatif";

    /// <param name="part">Katalogdaki (tedarikçi fiyatı uygulanmış) kayıt: fiyat maliyete girenle aynı görünsün.</param>
    public static PartSuggestion From(Part part, bool isPrimary)
    {
        var name = part.ManufacturerPartNumber.Length > 0 && !Same(part.ManufacturerPartNumber, part.Value) ? part.ManufacturerPartNumber : "";
        var detail = string.Join(" · ", new[] { name, part.Manufacturer, part.Description }.Where(s => s.Trim().Length > 0));
        var price = part.PriceBreaks.Count > 0 ? part.PriceBreaks.MinBy(b => b.MinQuantity)!.UnitPrice : part.UnitPrice;
        var search = string.Join(" ", new[]
        {
            part.Value, part.Package, part.ManufacturerPartNumber, part.Manufacturer, part.Description, part.OzdisanCode,
        }.Concat(part.ValueAliases).Concat(part.SupplierCodes.Select(c => c.Code)));
        return new PartSuggestion(part.Id, part.Value.Trim(), part.Package, detail,
            price is { } p ? TrFormat.Money(p) : "fiyatsız", part.HasPrice, isPrimary, search);
    }

    /// <summary>
    /// Yazılan metne uyan öneriler. Metin boşluklarla parçalanır, her parça kaydın bir alanında geçmelidir ("100n 0805"
    /// → 100nF | C_0805). Sıra: değeri metnin aynısı → değeri metinle başlayan → diğerleri; eşitlikte ana kayıt ve değer sırası.
    /// </summary>
    public static IReadOnlyList<PartSuggestion> Filter(IEnumerable<PartSuggestion> all, string? text, int max = 60)
    {
        var query = (text ?? "").Trim();
        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all
            .Where(s => tokens.All(t => Compare.IndexOf(s.SearchText, t, IgnoreCase) >= 0))
            .OrderBy(s => query.Length == 0 ? 2 : Same(s.Value, query) ? 0 : Compare.IsPrefix(s.Value, query, IgnoreCase) ? 1 : 2)
            .ThenByDescending(s => s.IsPrimary)
            .ThenBy(s => s.Value, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true))
            .ThenBy(s => s.Package, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();
    }

    private static bool Same(string a, string b) => Compare.Compare(a.Trim(), b.Trim(), IgnoreCase) == 0;
}

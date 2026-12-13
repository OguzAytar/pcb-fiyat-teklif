using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Presentation;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Comparison;

/// <summary>Karşılaştırma tablosunun bir satırı: her ürün için bir hücre + toplam.</summary>
/// <param name="Cells">Ürün sırasıyla biçimlenmiş değerler (View sütunları "Cells[i]" ile bağlar).</param>
/// <param name="Total">Toplanabilir satırlarda "Tüm ürünler toplamı", diğerlerinde boş.</param>
public sealed record ComparisonRow(
    string Section, string Label, string Unit, IReadOnlyList<string> Cells, string Total,
    bool Emphasis, bool IsSectionHeader = false);

/// <summary>
/// Tüm ürünlerin yan yana karşılaştırması (prompt.md bölüm 2–3). Satırlar <see cref="PricingRows"/>'tan,
/// sütunlar ürünlerden üretilir. View, <see cref="Columns"/> değişince DataGrid sütunlarını yeniden kurar.
/// </summary>
public sealed partial class ComparisonPageViewModel : PageViewModel
{
    private readonly Workspace _workspace;

    public ComparisonPageViewModel(Workspace workspace) : base("Karşılaştırma")
    {
        _workspace = workspace;
        _workspace.Changed += (_, _) => Rebuild();
        Rebuild();
    }

    /// <summary>Ürün adları (sütun başlıkları).</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _columns = [];

    [ObservableProperty]
    private IReadOnlyList<ComparisonRow> _rows = [];

    public const string TotalColumnTitle = "Tüm ürünler toplamı";

    private void Rebuild()
    {
        var pricings = _workspace.Products.Select(p => _workspace.Price(p)).ToList();
        Rows = BuildRows(pricings);
        Columns = pricings.Select(p => p.Product.Name).ToList();   // en son: View sütunları kurarken satırlar hazır olsun
    }

    /// <summary>Saf fonksiyon (test edilebilir): fiyatlama sonuçlarından tablo satırları.</summary>
    public static IReadOnlyList<ComparisonRow> BuildRows(IReadOnlyList<ProductPricing> pricings)
    {
        var rows = new List<ComparisonRow>();
        foreach (var section in PricingRows.All.GroupBy(r => r.Section))
        {
            rows.Add(new ComparisonRow(section.Key, section.Key, "", [.. pricings.Select(_ => "")], "", false, IsSectionHeader: true));
            foreach (var def in section)
            {
                var values = pricings.Select(def.Value).ToList();
                var total = def.Summable && values.Count > 0
                    ? PricingRows.Format(values.Sum(v => v ?? 0m), def.Format)
                      + (values.Any(v => v is null) ? " (eksik)" : "")   // hesaplanamayan ürün varsa toplam eksiktir
                    : "";
                rows.Add(new ComparisonRow(section.Key, def.Label, def.Unit,
                    [.. values.Select(v => PricingRows.Format(v, def.Format))], total, def.Emphasis));
            }
        }
        return rows;
    }
}

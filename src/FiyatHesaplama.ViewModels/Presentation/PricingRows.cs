using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.ViewModels.Presentation;

public enum ValueFormat
{
    Money,
    Percent,
    Rate,
    Integer,
    Usd,
}

/// <summary>Hesap tablosundaki bir satırın tanımı (etiket, birim, değer seçici, biçim).</summary>
/// <param name="Summable">Karşılaştırma tablosunda "Tüm ürünler toplamı" sütununa girer mi.</param>
/// <param name="Emphasis">Ara/son toplam satırı (kalın gösterilir).</param>
/// <param name="IsInput">Girdi satırı: ürün ekranında girdi panelinde zaten var, yalnızca karşılaştırmada gösterilir.</param>
/// <param name="Tag">Değerin yanında küçük etiket (ör. "elle").</param>
public sealed record RowDefinition(
    string Section,
    string Label,
    string Unit,
    Func<ProductPricing, decimal?> Value,
    ValueFormat Format = ValueFormat.Money,
    bool Summable = false,
    bool Emphasis = false,
    bool IsInput = false,
    Func<ProductPricing, string?>? Tag = null);

/// <summary>
/// Hesap adımlarının TEK tanımı (prompt.md bölüm 6 gösterim sırası:
/// girdiler → malzeme → kart başına maliyet → satış fiyatı → iskonto → sipariş toplamları), sonda nihai fiyatın dolar karşılığı.
/// Ürün ekranı ve karşılaştırma tablosu bu listeden üretilir.
/// </summary>
public static class PricingRows
{
    public const string Inputs = "Girdiler";
    public const string Material = "Malzeme";
    public const string UnitCost = "Kart başına maliyet";
    public const string Sales = "Satış fiyatı";
    public const string Discount = "İskonto";
    public const string Totals = "Sipariş toplamları";
    public const string Usd = "Dolar karşılığı (USD)";

    public static IReadOnlyList<RowDefinition> All { get; } =
    [
        new(Inputs, "Kâr marjı", "", p => p.Product.Inputs.Margin, ValueFormat.Percent, IsInput: true),
        new(Inputs, "Hesap adedi", "kart", p => p.Quantity, ValueFormat.Integer, IsInput: true),
        new(Inputs, "PCB birim fiyatı", "USD/kart", p => p.Product.Inputs.PcbUnitPriceUsd, ValueFormat.Usd, IsInput: true),
        new(Inputs, "PCB sabit gider", "TRY/sipariş", p => p.Product.Inputs.PcbFixedCost, IsInput: true),
        new(Inputs, "PCB kargo + gümrük", "TRY/sipariş", p => p.Product.Inputs.PcbShipping, IsInput: true),
        new(Inputs, "Montaj / işçilik", "TRY/kart", p => p.Product.Inputs.AssemblyPerBoard, IsInput: true),
        new(Inputs, "Test / programlama", "TRY/kart", p => p.Product.Inputs.TestPerBoard, IsInput: true),
        new(Inputs, "Eşleşmeyen malzemeler tahmini", "TRY/kart", p => p.Product.Inputs.UnmatchedEstimatePerBoard, IsInput: true),
        new(Inputs, "Ambalaj + müşteriye kargo", "TRY/kart", p => p.Product.Inputs.PackagingPerBoard, IsInput: true),

        new(Material, "PCB birim fiyatı (TRY)", "TRY/kart", p => p.Cost?.PcbUnitPriceTry),
        new(Material, "BOM malzeme (fiyatlanan)", "TRY/kart", p => p.Bom.Summary.PricedTotal),
        new(Material, "Fiyatsız BOM satırı", "satır", p => p.Bom.Summary.UnpricedCount, ValueFormat.Integer),
        new(Material, "Malzeme toplamı", "TRY/kart", p => p.Cost?.MaterialTotal, Emphasis: true),
        new(Material, "Malzeme sipariş tutarı (KDV dahil)", "TRY/sipariş", p => p.Cost?.MaterialOrderInclVat),
        new(Material, "Malzeme kargosu", "TRY/sipariş", p => p.Cost?.MaterialShipping,
            Tag: p => p.Cost is { MaterialShippingIsManual: true } c
                ? (c.MaterialShipping == c.MaterialShippingCalculated ? "elle" : $"elle · kural: {TrFormat.Money(c.MaterialShippingCalculated)}")
                : null),

        new(UnitCost, "Malzeme", "TRY/kart", p => p.Cost?.CostMaterial),
        new(UnitCost, "PCB", "TRY/kart", p => p.Cost?.CostPcb),
        new(UnitCost, "PCB sabit gider + kargo (adede yayılmış)", "TRY/kart", p => p.Cost?.CostPcbFixedAndShippingSpread),
        new(UnitCost, "Malzeme kargosu (adede yayılmış)", "TRY/kart", p => p.Cost?.CostMaterialShippingSpread),
        new(UnitCost, "Montaj / işçilik", "TRY/kart", p => p.Cost?.CostAssembly),
        new(UnitCost, "Test / programlama", "TRY/kart", p => p.Cost?.CostTest),
        new(UnitCost, "Ambalaj + müşteriye kargo", "TRY/kart", p => p.Cost?.CostPackaging),
        new(UnitCost, "Direkt maliyet", "TRY/kart", p => p.Cost?.DirectCost, Emphasis: true),
        new(UnitCost, "Görünmeyen gider", "TRY/kart", p => p.Cost?.HiddenCost),
        new(UnitCost, "Toplam maliyet", "TRY/kart", p => p.Cost?.TotalCost, Emphasis: true),

        new(Sales, "Satış fiyatı (KDV hariç)", "TRY/kart", p => p.Cost?.PriceExclVat, Emphasis: true),
        new(Sales, "KDV", "TRY/kart", p => p.Cost?.Vat),
        new(Sales, "Satış fiyatı (KDV dahil)", "TRY/kart", p => p.Cost?.PriceInclVat, Emphasis: true),
        new(Sales, "Satış fiyatı (KDV hariç)", "USD/kart", p => p.Cost?.PriceExclVatUsd, ValueFormat.Usd),

        new(Discount, "İskonto", "", p => p.Discount?.Percent, ValueFormat.Percent),
        new(Discount, "İndirim tutarı", "TRY/kart", p => p.Discount?.Amount),
        new(Discount, "İskontolu fiyat (KDV dahil)", "TRY/kart", p => p.Discount?.DiscountedPrice, Emphasis: true),

        new(Totals, "Toplam sipariş maliyeti", "TRY/sipariş", p => p.Cost?.TotalOrderCost, Summable: true),
        new(Totals, "Satış toplamı (KDV hariç)", "TRY/sipariş", p => p.Cost?.SalesTotalExclVat, Summable: true),
        new(Totals, "Satış toplamı (KDV dahil)", "TRY/sipariş", p => p.Cost?.SalesTotalInclVat, Summable: true, Emphasis: true),
        new(Totals, "İskontolu toplam (KDV dahil)", "TRY/sipariş", p => p.DiscountedTotal, Summable: true, Emphasis: true),

        // Sonuç: iskonto sonrası fiyat, güncel kurla. Ara adımların dolar karşılığı bilerek yok.
        new(Usd, "USD/TRY kuru", "TRY/USD", p => p.Usd?.Rate, ValueFormat.Rate),
        new(Usd, "Birim fiyat (KDV hariç)", "USD/kart", p => p.Usd?.UnitExclVat, Tag: DiscountedTag),
        new(Usd, "Birim fiyat (KDV dahil)", "USD/kart", p => p.Usd?.UnitInclVat, Emphasis: true, Tag: DiscountedTag),
        new(Usd, "Sipariş toplamı (KDV hariç)", "USD/sipariş", p => p.Usd?.OrderExclVat, Summable: true, Tag: DiscountedTag),
        new(Usd, "Sipariş toplamı (KDV dahil)", "USD/sipariş", p => p.Usd?.OrderInclVat, Summable: true, Emphasis: true, Tag: DiscountedTag),
    ];

    private static string? DiscountedTag(ProductPricing p) => p.Discount is { Amount: not 0m } ? "iskontolu" : null;

    public static string Format(decimal? value, ValueFormat format) => value is not { } v ? "—" : format switch
    {
        ValueFormat.Money => TrFormat.Money(v),
        ValueFormat.Percent => TrFormat.Percent(v),
        ValueFormat.Rate => TrFormat.Rate(v),
        ValueFormat.Integer => v.ToString("#,##0", TrFormat.Culture),
        ValueFormat.Usd => TrFormat.Round(v, 4).ToString("#,##0.00##", TrFormat.Culture),
        _ => v.ToString(TrFormat.Culture),
    };
}

/// <summary>Ürün ekranındaki bir hesap satırı (gösterime hazır).</summary>
public sealed record ResultRow(string Label, string Value, string Unit, bool Emphasis, string? Tag, bool IsSectionHeader = false)
{
    public static ResultRow Header(string section) => new(section, "", "", false, null, IsSectionHeader: true);
}

using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;

namespace FiyatHesaplama.Tests;

/// <summary>prompt.md bölüm 8 doğrulama verisi (Excel'deki 4 ürün).</summary>
public static class ReferenceData
{
    public static readonly Assumptions Defaults = Assumptions.Default;

    public static readonly ProductInputs KartOkuyucu = new()
    {
        Name = "Kart Okuyucu V03",
        Margin = 0.80m,
        Quantity = 20,
        PcbUnitPriceUsd = 2m,
        PcbFixedCost = 300m,
        PcbShipping = 200m,
        AssemblyPerBoard = 150m,
        TestPerBoard = 50m,
        PackagingPerBoard = 140m,
        UnmatchedEstimatePerBoard = 0m,
        MaterialShippingManual = 150m, // Excel Maliyet Hesabı!B22: bilerek elle 150
    };

    public static readonly ProductInputs P10 = new()
    {
        Name = "P10 Max485 Entegre",
        Margin = 0.80m,
        Quantity = 20,
        PcbUnitPriceUsd = 1.25m,
        PcbFixedCost = 300m,
        PcbShipping = 200m,
        AssemblyPerBoard = 100m,
        TestPerBoard = 25m,
        PackagingPerBoard = 140m,
        UnmatchedEstimatePerBoard = 0m,
    };

    public static readonly ProductInputs Yukleyici = new()
    {
        Name = "YÜKLEYİCİ V0.2",
        Margin = 1.20m,
        Quantity = 20,
        PcbUnitPriceUsd = 2m,
        PcbFixedCost = 300m,
        PcbShipping = 200m,
        AssemblyPerBoard = 100m,
        TestPerBoard = 25m,
        PackagingPerBoard = 140m,
        UnmatchedEstimatePerBoard = 0m,
    };

    public static readonly ProductInputs Plc = new()
    {
        Name = "PLC",
        Margin = 0.80m,
        Quantity = 20,
        PcbUnitPriceUsd = 7.8m,
        PcbFixedCost = 300m,
        PcbShipping = 200m,
        AssemblyPerBoard = 600m,
        TestPerBoard = 150m,
        PackagingPerBoard = 160m,
        UnmatchedEstimatePerBoard = 200m,
    };

    /// <summary>BOM malzeme maliyeti (TRY/kart, KDV hariç). prompt.md'de 3 ondalıkla verilmiştir.</summary>
    public const decimal KartOkuyucuBom = 722.026m;
    public const decimal P10Bom = 865.520m;
    public const decimal YukleyiciBom = 506.419m;
    public const decimal PlcBom = 1180.468m;

    /// <summary>Test karşılaştırması: 2 ondalık, Excel ROUND gibi (hesabın kendisi yuvarlanmaz).</summary>
    public static decimal R2(decimal value) => TrFormat.Round(value);
}

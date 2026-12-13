using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Products;

/// <summary>Bir senaryonun girdileri: marj, kur, adet (ekrandaki bir sütun).</summary>
public sealed class ScenarioColumn
{
    public ScenarioColumn(string title, Scenario initial)
    {
        Title = title;
        Margin = new NumericInput(NumericKind.Percent, initial.Margin);
        Rate = new NumericInput(NumericKind.Rate, initial.UsdTry);
        Quantity = new NumericInput(NumericKind.Integer, initial.Quantity);
    }

    public string Title { get; }
    public NumericInput Margin { get; }
    public NumericInput Rate { get; }
    public NumericInput Quantity { get; }

    /// <summary>Geçerli girdilerden senaryo; bir alan geçersizse null.</summary>
    public Scenario? ToScenario() =>
        Margin.Value is { } m && Rate.Value is { } r && Quantity.Value is { } q && Margin.IsValid && Rate.IsValid && Quantity.IsValid
            ? new Scenario(m, r, (int)q)
            : null;

    public void Load(Scenario s)
    {
        Margin.Show(s.Margin);
        Rate.Show(s.UsdTry);
        Quantity.Show(s.Quantity);
    }
}

/// <param name="Difference">B − A, işaretli ("+125,40"); fark yoksa "—".</param>
/// <param name="DifferencePercent">Fiyat satırlarında B'nin A'ya göre yüzde farkı ("−%8,3"); diğerlerinde boş.</param>
/// <param name="IsBetter">Fark B lehine mi (kârda artış iyi; maliyet satırlarında nötr: null).</param>
public sealed record ScenarioRow(
    string Label, string Unit, string A, string B, string Difference, string DifferencePercent, bool? IsBetter, bool Emphasis);

/// <summary>
/// "Senaryo karşılaştır" (prompt.md bölüm 9): seçili ürün için iki marj/kur/adet senaryosu yan yana.
/// Hiçbir şey kaydedilmez; yalnızca "B marjını ürüne uygula" ürünün marjını değiştirir (kur genel ayardır, tüm ürünleri
/// etkileyeceği için buradan uygulanmaz). Fiyatlar iskontosuz liste fiyatıdır.
/// </summary>
public sealed partial class ScenarioCompareViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly Guid _productId;

    public ScenarioCompareViewModel(Workspace workspace, Guid productId)
    {
        _workspace = workspace;
        _productId = productId;
        var current = CurrentScenario() ?? new Scenario(0.5m, workspace.Assumptions.UsdTry, 1);
        A = new ScenarioColumn("A", current);
        B = new ScenarioColumn("B", current);
        foreach (var input in new[] { A.Margin, A.Rate, A.Quantity, B.Margin, B.Rate, B.Quantity })
            input.Edited += (_, _) => Recalculate();
        Recalculate();
    }

    public ScenarioColumn A { get; }

    public ScenarioColumn B { get; }

    public ObservableCollection<ScenarioRow> Rows { get; } = [];

    /// <summary>Senaryo hesaplanamıyorsa nedeni (ör. "A: Kur 0'dan büyük olmalı.").</summary>
    [ObservableProperty] private string? _error;

    /// <summary>Ürün ekranı her yeniden hesapladığında (BOM, parça fiyatı, varsayım değişti) çağrılır.</summary>
    public void Recalculate()
    {
        Rows.Clear();
        var product = _workspace.FindProduct(_productId);
        if (product is null) return;

        var a = A.ToScenario();
        var b = B.ToScenario();
        if (a is null || b is null)
        {
            Error = "Senaryo girdilerinden biri geçersiz.";
            return;
        }

        var ra = ScenarioComparison.Evaluate(product, _workspace.Catalog, _workspace.Assumptions, a);
        var rb = ScenarioComparison.Evaluate(product, _workspace.Catalog, _workspace.Assumptions, b);
        Error = (ra.Error, rb.Error) switch
        {
            (null, null) => null,
            (var ea, var eb) => string.Join(" ", new[] { ea is null ? null : "A: " + ea, eb is null ? null : "B: " + eb }.OfType<string>()),
        };
        if (Error is not null) return;

        Add("Birim maliyet", "TRY/kart", ra.UnitCost, rb.UnitCost, higherIsBetter: null);
        Add("Satış KDV hariç", "TRY/kart", ra.PriceExclVat, rb.PriceExclVat, higherIsBetter: null);
        Add("Satış KDV dahil", "TRY/kart", ra.PriceInclVat, rb.PriceInclVat, higherIsBetter: null, emphasis: true, percent: true);
        Add("Kâr", "TRY/kart", ra.UnitProfit, rb.UnitProfit, higherIsBetter: true);
        Add("Sipariş KDV dahil", "TRY", ra.OrderTotalInclVat, rb.OrderTotalInclVat, higherIsBetter: null);
        Add("Sipariş kârı", "TRY", ra.OrderProfit, rb.OrderProfit, higherIsBetter: true, emphasis: true);
    }

    private void Add(string label, string unit, decimal a, decimal b, bool? higherIsBetter, bool emphasis = false, bool percent = false)
    {
        var diff = b - a;
        var text = diff == 0 ? "—" : (diff > 0 ? "+" : "−") + TrFormat.Money(Math.Abs(diff));
        var pct = percent && diff != 0 && a != 0 ? (diff > 0 ? "+" : "−") + TrFormat.Percent(Math.Abs(diff / a)) : "";
        bool? better = diff == 0 || higherIsBetter is null ? null : (diff > 0) == higherIsBetter;
        Rows.Add(new ScenarioRow(label, unit, TrFormat.Money(a), TrFormat.Money(b), text, pct, better, emphasis));
    }

    /// <summary>Her iki sütunu ürünün ve varsayımların bugünkü değerlerine döndürür.</summary>
    [RelayCommand]
    private void Reset()
    {
        if (CurrentScenario() is not { } current) return;
        A.Load(current);
        B.Load(current);
        Recalculate();
    }

    /// <summary>B'nin marjını ürünün marjı yapar (kur ve adet değişmez). Ürün ekranı yeni marjla yeniden hesaplar.</summary>
    [RelayCommand]
    private void ApplyMarginB()
    {
        if (B.Margin.Value is not { } margin || !B.Margin.IsValid) return;
        _workspace.UpdateProduct(_productId, p => p with { Inputs = p.Inputs with { Margin = margin } });
    }

    private Scenario? CurrentScenario() =>
        _workspace.FindProduct(_productId) is { } p ? Scenario.Current(p, _workspace.Assumptions) : null;
}

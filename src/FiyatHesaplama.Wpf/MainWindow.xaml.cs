using System.Windows;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Wpf;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Geçici: hesap motorunun ve tr-TR biçiminin uygulamada çalıştığını göstermek için. Aşama 2'de kalkacak.
        var p10 = new ProductInputs
        {
            Name = "P10",
            Margin = 0.80m,
            Quantity = 20,
            PcbUnitPriceUsd = 1.25m,
            PcbFixedCost = 300m,
            PcbShipping = 200m,
            AssemblyPerBoard = 100m,
            TestPerBoard = 25m,
            PackagingPerBoard = 140m,
        };
        var r = CostCalculator.Calculate(p10, 865.520m, Assumptions.Default);
        StatusText.Text = $"Aşama 1 · hesap motoru hazır · P10 satış KDV dahil: {TrFormat.Money(r.PriceInclVat)} TL";
    }
}

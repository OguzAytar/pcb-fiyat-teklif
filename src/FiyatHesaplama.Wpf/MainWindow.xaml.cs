using System.Windows;

namespace FiyatHesaplama.Wpf;

/// <summary>Ana pencere. Tüm mantık ShellViewModel'de; DataContext App.OnStartup'ta verilir.</summary>
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();
}

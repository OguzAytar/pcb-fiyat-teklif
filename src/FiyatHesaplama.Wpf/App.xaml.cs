using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Data;
using FiyatHesaplama.Interop.Excel;
using FiyatHesaplama.Interop.Pdf;
using FiyatHesaplama.Interop.Rates;
using FiyatHesaplama.ViewModels.Backups;
using FiyatHesaplama.ViewModels.AiConnection;
using FiyatHesaplama.ViewModels;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Comparison;
using FiyatHesaplama.ViewModels.Import;
using FiyatHesaplama.ViewModels.Inventory;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Settings;
using FiyatHesaplama.Composition;
using FiyatHesaplama.Wpf.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FiyatHesaplama.Wpf;

/// <summary>
/// Kompozisyon kökü: tüm bağımlılıklar yalnızca burada birbirine bağlanır.
/// Katmanlar: Core (hesap) ← Data / Interop (dış dünya) ← ViewModels (sunum) ← Wpf (görünüm + bu dosya).
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    static App()
    {
        // WPF binding'leri CurrentCulture'ı değil, FrameworkElement.Language'ı (varsayılan en-US) kullanır.
        // Bu yapılmazsa "1,5" girdisi 15 olarak okunur ve sayılar 1,234.50 biçiminde görünür (prompt.md bölüm 1).
        CultureInfo.DefaultThreadCurrentCulture = TrFormat.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = TrFormat.Culture;
        CultureInfo.CurrentCulture = TrFormat.Culture;
        CultureInfo.CurrentUICulture = TrFormat.Culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(TrFormat.Culture.IetfLanguageTag)));
    }

    /// <summary>Veritabanı: %LOCALAPPDATA%\FiyatHesaplama\fiyat.db (FIYAT_DB ile değiştirilebilir).</summary>
    public static string DatabasePath { get; } = AppPaths.DatabasePath;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        Behaviors.DataGridColumnSizing.Register();   // tüm tablolar: başlık sığsın, kenara çift tık = sığdır
        Behaviors.DataGridPlus.Register();           // tüm tablolar: filtre, arama, sütun menüsü, kalıcı düzen
        Behaviors.HorizontalWheel.Register();        // dokunmatik yüzeyde yana kaydırma (WPF bu iletiyi işlemez)

        try
        {
            _services = ConfigureServices().BuildServiceProvider();
            _services.GetRequiredService<Workspace>().Load();
            _services.GetRequiredService<InventoryBook>().Load();
            _services.GetRequiredService<QuoteBook>().Load();   // teklifler ürünlere ve stoğa bakar: en son

            // Açılış yedeği (bölüm 20): saklama sayısı varsayımlardan okunduğu için veri yüklendikten sonra.
            _services.GetRequiredService<BackupsPageViewModel>().RunStartupBackup();

            // Yapay zeka (MCP) aynı veritabanına yazarsa ekran 2 sn içinde yenilenir.
            _services.GetRequiredService<ExternalChangeWatcher>().Start(TimeSpan.FromSeconds(2));

            var window = new MainWindow { DataContext = _services.GetRequiredService<ShellViewModel>() };
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Uygulama başlatılamadı:\n\n{ex.Message}\n\nVeritabanı: {DatabasePath}",
                "PCB Fiyat ve Teklif", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Bekleyen kayıtlar (son 500 ms içindeki değişiklikler) kapanmadan yazılır.
        _services?.Dispose();
        base.OnExit(e);
    }

    private static ServiceCollection ConfigureServices()
    {
        var services = new ServiceCollection();

        // Veri, dış dünya ve uygulama durumu (MCP sunucusuyla ortak)
        services.AddFiyatHesaplamaData(DatabasePath, SqliteDatabase.DesktopWriter);
        services.AddFiyatHesaplamaState();
        services.AddSingleton<DocumentExports>();
        services.AddSingleton<ProductSelection>();
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);

        // Arayüz servisleri (WPF uygulamaları)
        services.AddSingleton<IDialogService, WpfDialogService>();
        services.AddSingleton<IFilePickerService, WpfFilePickerService>();
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<ISystemShell, WindowsSystemShell>();
        services.AddSingleton<IClipboardService, WpfClipboardService>();

        // Sayfalar (uygulama boyunca tek örnek: sekme değişince durum korunur)
        services.AddSingleton<FiyatHesaplama.ViewModels.Dashboard.DashboardPageViewModel>();
        services.AddSingleton<ProductsPageViewModel>();
        services.AddSingleton<ComparisonPageViewModel>();
        services.AddSingleton<QuotesPageViewModel>();
        services.AddSingleton<RequirementsPageViewModel>();
        services.AddSingleton<StockPageViewModel>();
        services.AddSingleton<BomPageViewModel>();
        services.AddSingleton<PartsPageViewModel>();
        services.AddSingleton<AssumptionsPageViewModel>();
        services.AddSingleton<ImportPageViewModel>();
        services.AddSingleton<BackupsPageViewModel>();
        services.AddSingleton(new AiConnectionOptions(
            Path.Combine(AppContext.BaseDirectory, "PcbFiyatTeklif.Mcp.exe"), AiClientConfig.Discover()));
        services.AddSingleton<AiConnectionPageViewModel>();
        services.AddSingleton<ShellViewModel>();

        return services;
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Beklenmeyen hata uygulamayı kapatmasın; kullanıcı görsün, veri kaybı olmasın.
        MessageBox.Show(MainWindow, $"Beklenmeyen bir hata oluştu:\n\n{e.Exception.Message}", "Hata",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

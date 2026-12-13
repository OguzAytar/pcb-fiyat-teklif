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

    /// <summary>Veritabanı: %LOCALAPPDATA%\FiyatHesaplama\fiyat.db</summary>
    public static string DatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiyatHesaplama", "fiyat.db");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        Behaviors.DataGridColumnSizing.Register();   // tüm tablolar: başlık sığsın, kenara çift tık = sığdır

        try
        {
            _services = ConfigureServices().BuildServiceProvider();
            _services.GetRequiredService<Workspace>().Load();
            _services.GetRequiredService<InventoryBook>().Load();
            _services.GetRequiredService<QuoteBook>().Load();   // teklifler ürünlere ve stoğa bakar: en son

            // Açılış yedeği (bölüm 20): saklama sayısı varsayımlardan okunduğu için veri yüklendikten sonra.
            _services.GetRequiredService<BackupsPageViewModel>().RunStartupBackup();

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

        // Veri ve dış dünya
        services.AddSingleton(_ =>
        {
            var database = new SqliteDatabase(DatabasePath);
            database.Migrate();
            return database;
        });
        services.AddSingleton<IWorkspaceStore, SqliteWorkspaceStore>();
        services.AddSingleton<IQuoteStore, SqliteQuoteStore>();
        services.AddSingleton<IStockStore, SqliteStockStore>();
        services.AddSingleton<IStockCountReader, ClosedXmlStockCountReader>();
        services.AddSingleton<IRequirementExporter, ClosedXmlRequirementExporter>();
        services.AddSingleton<IQuotePdfWriter, QuestPdfQuoteWriter>();
        services.AddSingleton<IReportWorkbookWriter, ClosedXmlReportWriter>();
        services.AddSingleton<IWorkbookImporter, ClosedXmlWorkbookImporter>();
        services.AddSingleton<IExchangeRateStore, SqliteExchangeRateStore>();
        services.AddSingleton<IBackupService>(sp =>
            new SqliteBackupService(sp.GetRequiredService<SqliteDatabase>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(_ => new System.Net.Http.HttpClient());
        services.AddSingleton<IExchangeRateSource, TcmbExchangeRateSource>();

        // Uygulama durumu
        services.AddSingleton(_ => new DebouncedPersistence());
        services.AddSingleton<IPersistenceScheduler>(sp => sp.GetRequiredService<DebouncedPersistence>());
        services.AddSingleton<Workspace>();
        services.AddSingleton<InventoryBook>();
        services.AddSingleton<QuoteBook>();
        services.AddSingleton<PartMergeService>();
        services.AddSingleton<MaterialPlanner>();
        services.AddSingleton<DocumentExports>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ProductSelection>();
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);

        // Arayüz servisleri (WPF uygulamaları)
        services.AddSingleton<IDialogService, WpfDialogService>();
        services.AddSingleton<IFilePickerService, WpfFilePickerService>();
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<ISystemShell, WindowsSystemShell>();

        // Sayfalar (uygulama boyunca tek örnek: sekme değişince durum korunur)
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

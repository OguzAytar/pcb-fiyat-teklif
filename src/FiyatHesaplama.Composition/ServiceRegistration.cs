using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Data;
using FiyatHesaplama.Interop.Excel;
using FiyatHesaplama.Interop.Pdf;
using FiyatHesaplama.Interop.Rates;
using FiyatHesaplama.ViewModels.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FiyatHesaplama.Composition;

/// <summary>
/// Veri, dış dünya ve uygulama durumu kayıtları. Masaüstü uygulaması bunun üzerine arayüz servislerini ve sayfaları
/// ekler; MCP sunucusu yalnızca depoları kullanır (her araç çağrısında taze veri yükler).
/// </summary>
public static class ServiceRegistration
{
    /// <param name="databasePath">Veritabanı dosyası (<see cref="AppPaths.DatabasePath"/>).</param>
    /// <param name="writer">Yazmaların sahibi: <see cref="SqliteDatabase.DesktopWriter"/> ya da <see cref="SqliteDatabase.AiWriter"/>.</param>
    public static IServiceCollection AddFiyatHesaplamaData(this IServiceCollection services, string databasePath, string writer)
    {
        services.AddSingleton(_ =>
        {
            var database = new SqliteDatabase(databasePath, writer);
            database.Migrate();
            return database;
        });
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IWorkspaceStore, SqliteWorkspaceStore>();
        services.AddSingleton<IQuoteStore, SqliteQuoteStore>();
        services.AddSingleton<IStockStore, SqliteStockStore>();
        services.AddSingleton<IExchangeRateStore, SqliteExchangeRateStore>();
        services.AddSingleton<IAiLog, SqliteAiLog>();
        services.AddSingleton<IBackupService>(sp =>
            new SqliteBackupService(sp.GetRequiredService<SqliteDatabase>(), sp.GetRequiredService<TimeProvider>()));

        services.AddSingleton<IStockCountReader, ClosedXmlStockCountReader>();
        services.AddSingleton<IRequirementExporter, ClosedXmlRequirementExporter>();
        services.AddSingleton<IQuotePdfWriter, QuestPdfQuoteWriter>();
        services.AddSingleton<IReportWorkbookWriter, ClosedXmlReportWriter>();
        services.AddSingleton<IWorkbookImporter, ClosedXmlWorkbookImporter>();
        services.AddSingleton(_ => new System.Net.Http.HttpClient());
        services.AddSingleton<IExchangeRateSource, TcmbExchangeRateSource>();
        return services;
    }

    /// <summary>
    /// Bellekteki tek doğruluk kaynakları (masaüstü uygulaması): ürünler, stok, teklifler ve bunlara bağlı servisler.
    /// Kayıtlar gecikmeli yazılır (<see cref="DebouncedPersistence"/>).
    /// </summary>
    public static IServiceCollection AddFiyatHesaplamaState(this IServiceCollection services)
    {
        services.AddSingleton(_ => new DebouncedPersistence());
        services.AddSingleton<IPersistenceScheduler>(sp => sp.GetRequiredService<DebouncedPersistence>());
        services.AddSingleton<Workspace>();
        services.AddSingleton<InventoryBook>();
        services.AddSingleton<QuoteBook>();
        services.AddSingleton<PartMergeService>();
        services.AddSingleton<MaterialPlanner>();
        services.AddSingleton<IExternalChangeSource, SqliteExternalChangeSource>();
        services.AddSingleton<ExternalChangeWatcher>();
        return services;
    }
}

using System.Globalization;
using System.Reflection;
using FiyatHesaplama.Composition;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Data;
using FiyatHesaplama.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

// PCB Fiyat ve Teklif — MCP sunucusu (stdio). stdout protokole ayrılmıştır: günlükler yalnızca stderr'e yazılır.
CultureInfo.DefaultThreadCurrentCulture = TrFormat.Culture;
CultureInfo.DefaultThreadCurrentUICulture = TrFormat.Culture;
CultureInfo.CurrentCulture = TrFormat.Culture;
CultureInfo.CurrentUICulture = TrFormat.Culture;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

var databasePath = AppPaths.DatabasePath;
builder.Services.AddFiyatHesaplamaData(databasePath, SqliteDatabase.AiWriter);
builder.Services.AddSingleton(sp => new McpData(
    sp.GetRequiredService<IWorkspaceStore>(),
    sp.GetRequiredService<IQuoteStore>(),
    sp.GetRequiredService<IStockStore>(),
    sp.GetRequiredService<IAiLog>(),
    sp.GetRequiredService<IQuotePdfWriter>(),
    sp.GetRequiredService<IBackupService>(),
    sp.GetRequiredService<TimeProvider>(),
    McpData.UserFolders()));

var version = typeof(McpData).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    .Split('+')[0] ?? "1.0.0";

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation { Name = "pcb-fiyat", Title = "PCB Fiyat ve Teklif", Version = version };
        options.ServerInstructions = ServerInstructions.Text;
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly(serializerOptions: Json.Options);

await builder.Build().RunAsync();

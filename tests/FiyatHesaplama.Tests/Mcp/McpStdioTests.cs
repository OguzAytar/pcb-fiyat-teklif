using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Data;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace FiyatHesaplama.Tests.Mcp;

/// <summary>Uçtan uca: gerçek exe geçici veritabanıyla (FIYAT_DB) başlatılır, istemci stdio üzerinden konuşur.</summary>
public sealed class McpStdioTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fiyat-stdio-{Guid.NewGuid():N}");
    private string DbPath => Path.Combine(_folder, "fiyat.db");
    private McpClient? _client;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_folder);
        var db = new SqliteDatabase(DbPath, SqliteDatabase.DesktopWriter);
        db.Migrate();
        var inputs = new ProductInputs { Name = "Kart B", Margin = 0.8m, Quantity = 20, PcbUnitPriceUsd = 1m };
        new SqliteWorkspaceStore(db).ReplaceAll(new WorkspaceData(Assumptions.Default,
            [new Product { Inputs = inputs, Bom = [new BomLine { Ref = "R1", Value = "10K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 }] }],
            [new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m }]));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var exe = Path.Combine(AppContext.BaseDirectory, "PcbFiyatTeklif.Mcp.exe");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "pcb-fiyat-test",
            Command = exe,
            EnvironmentVariables = new Dictionary<string, string?> { ["FIYAT_DB"] = DbPath },
            ShutdownTimeout = TimeSpan.FromSeconds(10),
        });
        _client = await McpClient.CreateAsync(transport);
    }

    public async Task DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task AraclarListelenir_TalimatVeSurumGelir()
    {
        var tools = await _client!.ListToolsAsync();
        var names = tools.Select(t => t.Name).ToHashSet();

        string[] expected =
        [
            "search_parts", "get_part", "list_products", "get_product", "calculate_price", "list_quotes", "get_quote",
            "get_stock", "get_requirements", "get_assumptions",
            "upsert_part", "set_supplier_price", "delete_part", "create_product", "update_product", "archive_product",
            "set_cost_free_lines", "import_kicad_bom", "create_quote", "update_quote", "change_quote_status",
            "export_quote_pdf", "record_stock_movement",
        ];
        Assert.Empty(expected.Except(names));
        Assert.True(tools.Single(t => t.Name == "calculate_price").ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.True(tools.Single(t => t.Name == "delete_part").ProtocolTool.Annotations?.DestructiveHint);
        Assert.Contains("discount_percent", tools.Single(t => t.Name == "calculate_price").JsonSchema.GetRawText());

        Assert.Equal("pcb-fiyat", _client.ServerInfo.Name);
        Assert.Contains("Fiyat UYDURMAYIN", _client.ServerInstructions);
    }

    [Fact]
    public async Task TeklifOlusturulur_VeritabanindaGorunur()
    {
        var price = await _client!.CallToolAsync("calculate_price", new Dictionary<string, object?> { ["product"] = "Kart B", ["quantity"] = 10 });
        Assert.NotEqual(true, price.IsError);
        Assert.Contains("\"price_incl_vat\":", Text(price));

        var created = await _client.CallToolAsync("create_quote", new Dictionary<string, object?>
        {
            ["customer"] = "ABC Otomasyon",
            ["lines"] = new[] { new Dictionary<string, object?> { ["product"] = "Kart B", ["quantity"] = 25, ["discount_percent"] = 5 } },
        });
        Assert.NotEqual(true, created.IsError);
        Assert.Contains("oluşturuldu: ABC Otomasyon", Text(created));   // Türkçe karakterler kaçışsız

        var quote = Assert.Single(new SqliteQuoteStore(new SqliteDatabase(DbPath)).LoadQuotes());
        Assert.Equal(25, quote.Lines.Single().Quantity);
        Assert.Equal("create_quote", new SqliteAiLog(new SqliteDatabase(DbPath)).Recent(1).Single().Tool);
    }

    [Fact]
    public async Task Hata_TurkceMesajlaIsErrorDoner()
    {
        var result = await _client!.CallToolAsync("get_product", new Dictionary<string, object?> { ["product"] = "Olmayan Kart" });
        Assert.True(result.IsError);
        Assert.Contains("bulunamadı", Text(result));
    }

    private static string Text(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
}

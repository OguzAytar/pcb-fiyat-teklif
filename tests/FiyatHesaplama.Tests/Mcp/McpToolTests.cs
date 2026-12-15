using System.Text.Json;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Data;
using FiyatHesaplama.Interop.Pdf;
using FiyatHesaplama.Mcp;
using FiyatHesaplama.Mcp.Tools;
using ModelContextProtocol;

namespace FiyatHesaplama.Tests.Mcp;

/// <summary>
/// MCP araçları gerçek (geçici) SQLite veritabanıyla: ad çözümleme, önizleme, onay, fiyatsız teklif reddi, yedek ve geçmiş.
/// </summary>
public sealed class McpToolTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fiyat-mcp-{Guid.NewGuid():N}");
    private readonly SqliteDatabase _db;
    private readonly SqliteAiLog _log;
    private readonly SqliteBackupService _backups;
    private readonly McpData _data;

    public McpToolTests()
    {
        Directory.CreateDirectory(_folder);
        _db = new SqliteDatabase(Path.Combine(_folder, "fiyat.db"), SqliteDatabase.AiWriter);
        _db.Migrate();
        _log = new SqliteAiLog(_db);
        _backups = new SqliteBackupService(_db, TimeProvider.System);
        Seed();
        _data = new McpData(new SqliteWorkspaceStore(_db), new SqliteQuoteStore(_db), new SqliteStockStore(_db), _log,
            new QuestPdfQuoteWriter(), _backups, TimeProvider.System, [_folder]);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>"Kart A": 2 × 10K (fiyatlı) + 1 × 100nF (fiyatsız). "Kart B": yalnızca 10K. "Kart A Eski" arşivde.</summary>
    private void Seed()
    {
        var store = new SqliteWorkspaceStore(_db);
        var r10k = new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m, OzdisanCode = "OZ-10K", PriceDate = DateOnly.FromDateTime(DateTime.Today) };
        var c100n = new Part { Value = "100nF", Package = "C_0805" };
        var unused = new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.4m };
        var inputs = new ProductInputs { Name = "Kart A", Margin = 0.8m, Quantity = 20, PcbUnitPriceUsd = 1m, AssemblyPerBoard = 10m };
        BomLine Line(string r, string v, string fp, int q) => new() { Ref = r, Value = v, Footprint = fp, QuantityPerBoard = q };
        var a = new Product { SortOrder = 0, Inputs = inputs, Bom = [Line("R1, R2", "10K", "R_0805_2012Metric", 2), Line("C1", "100nF", "C_0805_2012Metric", 1)] };
        var b = new Product { SortOrder = 1, Inputs = inputs with { Name = "Kart B" }, Bom = [Line("R1", "10K", "R_0805_2012Metric", 1)] };
        var old = new Product { SortOrder = 2, Inputs = inputs with { Name = "Kart A Eski" }, IsArchived = true };
        store.ReplaceAll(new WorkspaceData(Assumptions.Default with { UsdTryDate = DateOnly.FromDateTime(DateTime.Today) }, [a, b, old], [r10k, c100n, unused]));
    }

    private ReadTools Read => new(_data);
    private QuoteWriteTools Quotes => new(_data);
    private PartWriteTools Parts => new(_data);
    private ProductWriteTools Products => new(_data);

    private static string Json(object o) => JsonSerializer.Serialize(o, global::FiyatHesaplama.Mcp.Json.Options);

    // ------------------------------------------------------------------ okuma

    [Fact]
    public void CalculatePrice_UygulamadakiHesaplaAyni()
    {
        var result = Read.CalculatePrice("kart b", quantity: 50);

        var data = new SqliteWorkspaceStore(_db).Load();
        var expected = ProductPricingService.Price(data.Products.Single(p => p.Name == "Kart B"), new PartCatalog(data.Parts), data.Assumptions, 50);
        Assert.Equal(Views.R(expected.Cost!.PriceInclVat), result.PriceInclVat);
        Assert.Equal(Views.R(expected.Cost.TotalCost), result.UnitCost);
        Assert.Null(result.UnpricedLines);
    }

    [Fact]
    public void CalculatePrice_FiyatsizSatirlariVeIskontoyuGosterir()
    {
        var result = Read.CalculatePrice("Kart A", discount_percent: 10);

        Assert.Equal(["C1 · 100nF | C_0805 (kayıt var, fiyat yok)"], result.UnpricedLines);
        Assert.Equal(10m, result.DiscountPercent);
        Assert.Contains(result.Warnings!, w => w.Contains("fiyatı yok"));
    }

    [Fact]
    public void Urun_KismiAdTekEtkinUrunuBulur_BelirsizseAdaylariSoyler()
    {
        Assert.Equal("Kart B", Read.GetProduct("art b").Name);
        // "Kart A" tam eşleşir (arşivdeki "Kart A Eski" karışmaz)
        Assert.Equal("Kart A", Read.GetProduct("Kart A").Name);
        var ex = Assert.Throws<McpException>(() => Read.GetProduct("Kart"));
        Assert.Contains("birden çok", ex.Message);
        Assert.Throws<McpException>(() => Read.GetProduct("Yok Böyle"));
    }

    [Fact]
    public void Parca_AnahtarKodVeDegerleBulunur_YanitTurkceKarakterKacismaz()
    {
        Assert.Equal("10K|R_0805", Read.GetPart("10k | r_0805").Part.Key);
        Assert.Equal("10K|R_0805", Read.GetPart("OZ-10K").Part.Key);
        Assert.Equal("100nF|C_0805", Read.GetPart("100nF").Part.Key);
        Assert.Contains("Kart A", Read.GetPart("10K|R_0805").UsedIn!);

        var json = Json(Read.SearchParts(only_unpriced: true));
        Assert.Contains("\"value\":\"100nF\"", json);
        Assert.DoesNotContain("10K", json);
        Assert.Contains("\"match_type\":\"Tam\"", json);
    }

    [Fact]
    public void ListProducts_ArsivVarsayilanGizli()
    {
        var json = Json(Read.ListProducts());
        Assert.Contains("Kart B", json);
        Assert.DoesNotContain("Kart A Eski", json);
        Assert.Contains("Kart A Eski", Json(Read.ListProducts(include_archived: true)));
    }

    // ------------------------------------------------------------------ teklif

    [Fact]
    public void CreateQuote_FiyatsizUrunuReddeder_IzinleOlusturur()
    {
        var lines = new[] { new QuoteLineInput("Kart A", 100, 5) };

        var ex = Assert.Throws<McpException>(() => Quotes.CreateQuote("ABC Otomasyon", lines));
        Assert.Contains("Fiyatsız BOM", ex.Message);
        Assert.Empty(new SqliteQuoteStore(_db).LoadQuotes());   // reddedilen hiçbir şey yazmaz
        Assert.Empty(_backups.List());

        var created = Quotes.CreateQuote("ABC Otomasyon", lines, allow_unpriced: true);
        Assert.False(created.DryRun);
        var quote = Assert.Single(new SqliteQuoteStore(_db).LoadQuotes());
        Assert.Equal("ABC Otomasyon", quote.Customer);
        Assert.Equal(0.05m, quote.Lines[0].Discount.Value);
        Assert.Single(_backups.List());                          // ilk yazmadan önce yedek
        Assert.Equal("create_quote", _log.Recent(1)[0].Tool);
    }

    [Fact]
    public void DryRun_HicbirSeyYazmaz_AmaSonucuGosterir()
    {
        var before = _db.ExternalRevision();
        var preview = Quotes.CreateQuote("Deneme", [new QuoteLineInput("Kart B", 10)], dry_run: true);

        Assert.True(preview.DryRun);
        Assert.StartsWith("Önizleme", preview.Summary);
        Assert.IsType<QuoteDetail>(preview.Details);
        Assert.Empty(new SqliteQuoteStore(_db).LoadQuotes());
        Assert.Empty(_log.Recent(10));
        Assert.Empty(_backups.List());
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT COALESCE(SUM(revision),0) FROM sync_state";
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);   // yalnızca tohum verisinin yazması
        }
        Assert.Equal(before, _db.ExternalRevision());
    }

    [Fact]
    public void DurumDegisikligi_OnaySiz_Reddedilir_OnaylaDondurulur()
    {
        var number = ((QuoteDetail)Quotes.CreateQuote("XYZ", [new QuoteLineInput("Kart B", 10)]).Details!).Number;

        var ex = Assert.Throws<McpException>(() => Quotes.ChangeQuoteStatus(number, "sent"));
        Assert.Contains("onay", ex.Message);
        Assert.Equal(QuoteStatus.Draft, new SqliteQuoteStore(_db).LoadQuotes().Single().Status);

        var preview = Quotes.ChangeQuoteStatus(number, "gönderildi", dry_run: true);   // önizleme onay istemez
        Assert.Contains("donduruldu", preview.Summary);

        Quotes.ChangeQuoteStatus(number, "sent", confirm: true);
        var sent = new SqliteQuoteStore(_db).LoadQuotes().Single();
        Assert.Equal(QuoteStatus.Sent, sent.Status);
        Assert.NotNull(sent.Snapshot);

        var invalid = Assert.Throws<McpException>(() => Quotes.ChangeQuoteStatus(number, "produced", confirm: true));
        Assert.Contains("approved", invalid.Message);
        Assert.Throws<McpException>(() => Quotes.UpdateQuote(number, customer: "Başka"));   // gönderilmiş teklif değişmez
        Assert.Single(_backups.List());                                                     // oturum başına bir yedek
    }

    [Fact]
    public void UpdateQuote_SatirEklerVeSiler()
    {
        var detail = (QuoteDetail)Quotes.CreateQuote("XYZ", [new QuoteLineInput("Kart B", 10)]).Details!;
        var updated = (QuoteDetail)Quotes.UpdateQuote(detail.Number, add_lines: [new QuoteLineInput("Kart B", 20, 10)],
            remove_line_ids: [detail.Lines[0].LineId.ToString()], basket_discount_percent: 2).Details!;

        var line = Assert.Single(updated.Lines);
        Assert.Equal(20, line.Quantity);
        Assert.Equal(2m, updated.Totals.BasketDiscountPercent);
    }

    [Fact]
    public void Pdf_IzinliKlasoreYazar_DisariyaYazmaz()
    {
        var number = ((QuoteDetail)Quotes.CreateQuote("XYZ", [new QuoteLineInput("Kart B", 10)]).Details!).Number;
        var path = Path.Combine(_folder, "teklif.pdf");

        var json = Json(Quotes.ExportQuotePdf(number, path));
        Assert.True(File.Exists(path));
        Assert.Contains("taslak", json);
        Assert.Throws<McpException>(() => Quotes.ExportQuotePdf(number, path));          // üzerine yazmaz
        Quotes.ExportQuotePdf(number, path, overwrite: true);

        var outside = Path.Combine(Path.GetTempPath(), $"disari-{Guid.NewGuid():N}.pdf");
        var ex = Assert.Throws<McpException>(() => Quotes.ExportQuotePdf(number, outside));
        Assert.Contains("erişim izni yok", ex.Message);
        Assert.False(File.Exists(outside));
    }

    // ------------------------------------------------------------------ parça

    [Fact]
    public void UpsertPart_EklerDuzenler_FiyatTarihiVurur()
    {
        var added = (PartDetail)Parts.UpsertPart("STM32F103C8T6", "LQFP-48_7x7mm", unit_price: 85.5m, ozdisan_code: "OZ-STM").Details!;
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), added.Part.PriceDate);

        var edited = Parts.UpsertPart(part: "100nF|C_0805", unit_price: 0.12m, price_breaks: "1:0,15; 100:0,10");
        Assert.Contains("güncellendi", edited.Summary);
        var saved = new SqliteWorkspaceStore(_db).Load().Parts.Single(p => p.Value == "100nF");
        Assert.Equal(2, saved.PriceBreaks.Count);
        Assert.Equal(0.12m, saved.UnitPrice);

        // Artık Kart A'nın fiyatsız satırı yok.
        Assert.Null(Read.CalculatePrice("Kart A").UnpricedLines);
        Assert.Throws<McpException>(() => Parts.UpsertPart("X", price_breaks: "abc"));
    }

    [Fact]
    public void TedarikciFiyati_UsdMaliyetteKurlaCevrilir()
    {
        Parts.SetSupplierPrice("1K|R_0805", "LCSC", 0.01m, "USD", use_for_cost: true);
        var part = Read.GetPart("1K|R_0805");
        var expected = Views.R(0.01m * Assumptions.Default.UsdTry);
        Assert.Equal(expected, part.Part.CostUnitPrice);
        Assert.True(Assert.Single(part.SupplierPrices!).UsedForCost);
    }

    [Fact]
    public void DeletePart_KullanimdaysaReddeder_OnaylaSiler()
    {
        Assert.Contains("kullanılıyor", Assert.Throws<McpException>(() => Parts.DeletePart("10K|R_0805", confirm: true)).Message);
        Assert.Contains("onay", Assert.Throws<McpException>(() => Parts.DeletePart("1K|R_0805")).Message);

        Parts.DeletePart("1K|R_0805", confirm: true);
        Assert.DoesNotContain(new SqliteWorkspaceStore(_db).Load().Parts, p => p.Value == "1K");
    }

    // ------------------------------------------------------------------ ürün ve BOM

    [Fact]
    public void Urun_OlusturDuzenleArsivle()
    {
        Products.CreateProduct("Kart C", quantity: 100, margin_percent: 50, assembly_per_board: 12.5m);
        Assert.Throws<McpException>(() => Products.CreateProduct("kart c"));

        var copy = (ProductDetail)Products.CreateProduct("Kart A2", copy_from: "Kart A").Details!;
        Assert.Equal(2, copy.Bom.Count);

        Products.UpdateProduct("Kart C", quantity: 250, discount_percent: 5);
        var c = new SqliteWorkspaceStore(_db).Load().Products.Single(p => p.Name == "Kart C");
        Assert.Equal((250, 0.5m, 12.5m, 0.05m), (c.Inputs.Quantity, c.Inputs.Margin, c.Inputs.AssemblyPerBoard, c.Discount.Value));

        Products.ArchiveProduct("Kart C");
        Assert.True(new SqliteWorkspaceStore(_db).Load().Products.Single(p => p.Name == "Kart C").IsArchived);
    }

    [Fact]
    public void KiCadBom_VarsayilanOnizleme_SonraUygular_TestNoktasiMaliyetsiz()
    {
        var csv = Path.Combine(_folder, "kart-b.csv");
        File.WriteAllText(csv,
            "\"Id\",\"Designator\",\"Footprint\",\"Quantity\",\"Designation\"\n" +
            "1,\"R1, R2\",\"Resistor_SMD:R_0805_2012Metric\",2,\"10K\"\n" +
            "2,\"U1\",\"Package_QFP:LQFP-48_7x7mm_P0.5mm\",1,\"STM32F103C8T6\"\n" +
            "3,\"TP1\",\"TestPoint:TestPoint_Pad_D1.0mm\",1,\"TestPoint\"\n");

        var preview = Products.ImportKiCadBom("Kart B", csv);
        Assert.True(preview.DryRun);
        Assert.Single(new SqliteWorkspaceStore(_db).Load().Products.Single(p => p.Name == "Kart B").Bom);

        var applied = Products.ImportKiCadBom("Kart B", csv, create_missing_parts: true, dry_run: false);
        Assert.False(applied.DryRun);
        var data = new SqliteWorkspaceStore(_db).Load();
        var bom = data.Products.Single(p => p.Name == "Kart B").Bom;
        Assert.Equal(3, bom.Count);
        Assert.True(bom.Single(l => l.Ref == "TP1").IsCostFree);
        Assert.Contains(data.Parts, p => p.Key == "STM32F103C8T6|LQFP-48_7x7mm" && !p.HasPrice);   // eksik parça fiyatsız açıldı

        var outside = Assert.Throws<McpException>(() => Products.ImportKiCadBom("Kart B", Path.Combine(Path.GetTempPath(), "x.csv")));
        Assert.Contains("erişim izni yok", outside.Message);
    }

    [Fact]
    public void KiCadBom_YeniRevizyon_EskisiniArsivler()
    {
        var csv = Path.Combine(_folder, "kart-b.csv");
        File.WriteAllText(csv, "\"Id\",\"Designator\",\"Footprint\",\"Quantity\",\"Designation\"\n1,\"R1\",\"R_0805_2012Metric\",1,\"1K\"\n");

        Products.ImportKiCadBom("Kart B", csv, mode: "new_revision", revision: "V02", dry_run: false);
        var products = new SqliteWorkspaceStore(_db).Load().Products;
        Assert.True(products.Single(p => p.Name == "Kart B").IsArchived);
        Assert.Equal("1K", products.Single(p => p.Name == "Kart B V02").Bom.Single().Value);
    }

    // ------------------------------------------------------------------ stok

    [Fact]
    public void StokHareketi_GirisVeSayim()
    {
        var stock = new StockWriteTools(_data);
        stock.RecordStockMovement("10K|R_0805", "receipt", 500, unit_price: 0.45m, source: "SIP-1");
        var count = stock.RecordStockMovement("OZ-10K", "count", 480);
        Assert.Contains("500 → 480", count.Summary);
        Assert.Contains("zaten 480", stock.RecordStockMovement("10K|R_0805", "count", 480).Summary);
        Assert.Throws<McpException>(() => stock.RecordStockMovement("10K|R_0805", "issue", 0));

        var movements = new SqliteStockStore(_db).LoadMovements();
        Assert.Equal(480, movements.Sum(m => m.Quantity));
    }
}

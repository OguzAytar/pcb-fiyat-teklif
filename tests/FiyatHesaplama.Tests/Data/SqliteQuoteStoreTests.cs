using System.Globalization;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Data;

namespace FiyatHesaplama.Tests.Data;

/// <summary>Teklif deposu: satırlar, iskontolar ve snapshot gidiş-dönüşü.</summary>
public sealed class SqliteQuoteStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-quote-test-{Guid.NewGuid():N}.db");
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly SqliteQuoteStore _store;

    public SqliteQuoteStoreTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        var db = new SqliteDatabase(_path);
        db.Migrate();
        _store = new SqliteQuoteStore(db);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _originalCulture;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    private static Quote Draft()
    {
        var line1 = new QuoteLine { ProductId = Guid.NewGuid(), Quantity = 5, Discount = new DiscountSetting(DiscountMode.Percent, 0.1m), Note = "a" };
        var line2 = new QuoteLine { ProductId = Guid.NewGuid(), Quantity = 10 };
        return new Quote
        {
            Number = "TKL-2026-0001",
            Customer = "Müşteri Ş.",
            Date = new DateOnly(2026, 12, 13),
            ValidUntil = new DateOnly(2027, 1, 12),
            Note = "not",
            Lines = [line1, line2],
            BasketDiscount = new DiscountSetting(DiscountMode.TargetPrice, 45000m),
        };
    }

    [Fact]
    public void Taslak_GidisDonus()
    {
        var quote = Draft();
        _store.SaveQuote(quote);

        var loaded = Assert.Single(_store.LoadQuotes());
        Assert.Equal(quote with { Lines = loaded.Lines }, loaded);
        Assert.Equal(quote.Lines, loaded.Lines);     // sıra ve alanlar korunur
        Assert.Null(loaded.Snapshot);
    }

    [Fact]
    public void Snapshot_TamHassasiyetleGeriGelir()
    {
        var quote = Draft();
        var assumptions = Assumptions.Default with { UsdTry = 51.0971234m, MarginMethod = MarginMethod.OnPrice };
        var values = new QuoteLineValues("P10", 5, 1617.987654321m, 2912.38m, 3494.856m, 3145.3704m);
        var snapshot = new QuoteSnapshot(new DateTime(2026, 12, 13, 10, 30, 0, DateTimeKind.Local), assumptions,
            new Dictionary<Guid, QuoteLineValues>
            {
                [quote.Lines[0].Id] = values,
                [quote.Lines[1].Id] = values with { ProductName = "YÜKLEYİCİ", Quantity = 10 },
            });
        _store.SaveQuote(quote with { Status = QuoteStatus.Sent, Snapshot = snapshot });

        var loaded = Assert.Single(_store.LoadQuotes());
        Assert.Equal(QuoteStatus.Sent, loaded.Status);
        Assert.Equal(assumptions, loaded.Snapshot!.Assumptions);
        Assert.Equal(snapshot.TakenAt, loaded.Snapshot.TakenAt);
        Assert.Equal(values, loaded.Snapshot.Lines[quote.Lines[0].Id]);
        Assert.Equal("YÜKLEYİCİ", loaded.Snapshot.Lines[quote.Lines[1].Id].ProductName);
    }

    [Fact]
    public void Sil_SatirlarlaBirlikte()
    {
        var quote = Draft();
        _store.SaveQuote(quote);
        _store.SaveQuote(quote with { Lines = [quote.Lines[1]] });     // satır silme = yeniden yazma
        Assert.Single(Assert.Single(_store.LoadQuotes()).Lines);

        _store.DeleteQuote(quote.Id);
        Assert.Empty(_store.LoadQuotes());
    }
}

/// <summary>Stok deposu: hareket gidiş-dönüşü, parça stok alanları ve sepet biçimi.</summary>
public sealed class SqliteStockStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-stock-test-{Guid.NewGuid():N}.db");
    private readonly SqliteDatabase _db;

    public SqliteStockStoreTests()
    {
        _db = new SqliteDatabase(_path);
        _db.Migrate();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public void Hareketler_GidisDonus()
    {
        var store = new SqliteStockStore(_db);
        var partId = Guid.NewGuid();
        var quoteId = Guid.NewGuid();
        var receipt = new FiyatHesaplama.Core.Inventory.StockMovement(Guid.NewGuid(), new DateTime(2026, 12, 13, 10, 0, 0),
            partId, FiyatHesaplama.Core.Inventory.StockMovementKind.Receipt, 100, 0.123456m, "SIP-1", "not");
        var reversal = receipt with
        {
            Id = Guid.NewGuid(), Kind = FiyatHesaplama.Core.Inventory.StockMovementKind.Reversal, Quantity = -3,
            UnitPrice = null, QuoteId = quoteId, ReversalOf = receipt.Id,
        };
        store.AddMovements([receipt, reversal]);

        Assert.Equal([receipt, reversal], new SqliteStockStore(_db).LoadMovements());
    }

    [Fact]
    public void SepetBicimi_VeParcaStokAlanlari()
    {
        var stock = new SqliteStockStore(_db);
        Assert.Equal(FiyatHesaplama.Core.Inventory.CartExportFormat.Default, stock.LoadCartFormat());
        var format = new FiyatHesaplama.Core.Inventory.CartExportFormat("Kod", "Miktar", ",");
        stock.SaveCartFormat(format);
        Assert.Equal(format, stock.LoadCartFormat());

        var workspace = new SqliteWorkspaceStore(_db);
        Assert.Equal(Assumptions.Default, workspace.Load().Assumptions);   // ayar satırı varsayılanlarla oluşturuldu
        var part = new FiyatHesaplama.Core.Bom.Part { Value = "X", CriticalLevel = 7, Location = "Raf 2" };
        workspace.SavePart(part);
        var loaded = Assert.Single(workspace.Load().Parts);
        Assert.Equal(7, loaded.CriticalLevel);
        Assert.Equal("Raf 2", loaded.Location);
    }
}

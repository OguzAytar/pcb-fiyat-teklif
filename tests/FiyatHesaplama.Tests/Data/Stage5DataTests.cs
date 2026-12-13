using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Rates;
using FiyatHesaplama.Data;
using FiyatHesaplama.Tests.ViewModels;

namespace FiyatHesaplama.Tests.Data;

/// <summary>Migration 4: yeni ayarlar, parça fiyat tarihi, kur geçmişi, yedekleme (bölüm 15, 18, 20).</summary>
public sealed class Stage5DataTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fiyat-s5-{Guid.NewGuid():N}");
    private readonly SqliteDatabase _db;
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 13, 9, 30, 0, TimeSpan.Zero));

    public Stage5DataTests()
    {
        _db = new SqliteDatabase(Path.Combine(_folder, "fiyat.db"));
        _db.Migrate();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void YeniAyarlar_VeFiyatTarihi_GidisDonus()
    {
        var store = new SqliteWorkspaceStore(_db);
        Assert.Equal(Assumptions.Default, store.Load().Assumptions);   // satır yok → varsayılan

        var a = Assumptions.Default with
        {
            UsdTryDate = new DateOnly(2026, 12, 12),
            RateKind = ExchangeRateKind.BanknoteSelling,
            PriceAgeWarningDays = 45,
            RateAgeWarningDays = 1,
            ShowQuantityTable = true,
            QuantityTiers = new QuantityTiers([1, 25, 250]),
            BackupKeepCount = 7,
        };
        store.SaveAssumptions(a);
        Assert.Equal(a, store.Load().Assumptions);

        var part = new Part { Value = "10K", UnitPrice = 0.5m, PriceDate = new DateOnly(2026, 11, 2) };
        store.SavePart(part);
        Assert.Equal(new DateOnly(2026, 11, 2), Assert.Single(store.Load().Parts).PriceDate);
    }

    [Fact]
    public void KurGecmisi_YenidenEskiye()
    {
        var store = new SqliteExchangeRateStore(_db);
        var first = new ExchangeRateRecord(Guid.NewGuid(), new DateOnly(2026, 12, 11), 52.1m, ExchangeRateKind.ForexSelling,
            TcmbRateParser.Source, new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.FromHours(3)));
        var second = first with
        {
            Id = Guid.NewGuid(),
            Date = new DateOnly(2026, 12, 12),
            Rate = 52.2173m,
            RecordedAt = first.RecordedAt.AddDays(1)
        };
        store.Add(first);
        store.Add(second);

        Assert.Equal([second, first], store.LoadHistory());
    }

    [Fact]
    public void Yedek_Al_Listele_Temizle()
    {
        var backups = new SqliteBackupService(_db, _clock);
        var a = backups.Create();
        var b = backups.Create();                                  // aynı saniye: "_2" eki
        var c = backups.Create();

        Assert.Equal("FiyatHesaplama_20261213_" + _clock.GetLocalNow().ToString("HHmmss") + ".db", a.FileName);
        Assert.EndsWith("_2.db", b.FileName);
        Assert.Equal(3, backups.List().Count);
        Assert.True(a.SizeBytes > 0);

        Assert.Equal(1, backups.Prune(2));
        Assert.Equal(2, backups.List().Count);
        Assert.Equal(1, backups.Prune(0));                         // en az 1 yedek kalır
        Assert.Single(backups.List());
    }

    [Fact]
    public void GeriYukle_VeriYedektekiHalineDoner()
    {
        var store = new SqliteWorkspaceStore(_db);
        store.SavePart(new Part { Value = "YEDEKTE-VAR" });
        var backups = new SqliteBackupService(_db, _clock);
        var backup = backups.Create();

        store.SavePart(new Part { Value = "SONRADAN-EKLENDI" });
        Assert.Equal(2, store.Load().Parts.Count);

        backups.Restore(backup.Path);
        Assert.Equal("YEDEKTE-VAR", Assert.Single(store.Load().Parts).Value);
    }

    [Fact]
    public void GeriYukle_YedekOlmayanDosyaReddedilir_VeriDegismez()
    {
        var store = new SqliteWorkspaceStore(_db);
        store.SavePart(new Part { Value = "KALMALI" });
        var bogus = Path.Combine(_folder, "bos.db");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={bogus};Pooling=False")) c.Open();

        Assert.Throws<InvalidOperationException>(() => new SqliteBackupService(_db, _clock).Restore(bogus));
        Assert.Equal("KALMALI", Assert.Single(store.Load().Parts).Value);
    }
}

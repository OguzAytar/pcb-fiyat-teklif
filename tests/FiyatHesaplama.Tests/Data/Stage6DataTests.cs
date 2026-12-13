using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Data;

namespace FiyatHesaplama.Tests.Data;

/// <summary>Migration 5: satırda "Kademeli fiyat ekle", donmuş kademe fiyatları, firma bilgileri.</summary>
public sealed class Stage6DataTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-s6-{Guid.NewGuid():N}.db");
    private readonly SqliteDatabase _db;

    public Stage6DataTests()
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
    public void KademeSecenegi_VeDonmusKademeler_GidisDonus()
    {
        var store = new SqliteQuoteStore(_db);
        var tiered = new QuoteLine { ProductId = Guid.NewGuid(), Quantity = 5, IncludeTierTable = true };
        var plain = new QuoteLine { ProductId = Guid.NewGuid(), Quantity = 10 };
        var values = new QuoteLineValues("P10", 5, 1617.99m, 2912.38m, 3494.856m, 3145.37m);
        IReadOnlyList<TierPrice> tiers = [new(5, 3494.856m), new(10, 3359.8612m), new(100, 3238.36m)];
        var quote = new Quote
        {
            Number = "TKL-2026-0001", Date = new DateOnly(2026, 12, 13), Status = QuoteStatus.Sent, Lines = [tiered, plain],
            Snapshot = new QuoteSnapshot(new DateTime(2026, 12, 13, 10, 0, 0), Assumptions.Default,
                new Dictionary<Guid, QuoteLineValues> { [tiered.Id] = values, [plain.Id] = values with { Quantity = 10 } },
                new Dictionary<Guid, IReadOnlyList<TierPrice>> { [tiered.Id] = tiers }),
        };

        store.SaveQuote(quote);
        store.SaveQuote(quote);                                              // yeniden kayıt kademeleri çoğaltmaz
        var loaded = Assert.Single(store.LoadQuotes());

        Assert.True(loaded.Lines[0].IncludeTierTable);
        Assert.False(loaded.Lines[1].IncludeTierTable);
        Assert.Equal(tiers, loaded.Snapshot!.TiersOf(tiered.Id));
        Assert.Empty(loaded.Snapshot.TiersOf(plain.Id));

        store.DeleteQuote(quote.Id);                                         // kademeler de silinir (CASCADE)
        store.SaveQuote(quote with { Status = QuoteStatus.Draft, Snapshot = null });
        Assert.Null(Assert.Single(store.LoadQuotes()).Snapshot);
    }

    [Fact]
    public void FirmaBilgileri_GidisDonus()
    {
        var store = new SqliteWorkspaceStore(_db);
        store.SaveAssumptions(Assumptions.Default);
        Assert.Equal(CompanyProfile.Empty, store.Load().Assumptions.Company);

        var company = new CompanyProfile("OPCE Otomasyon", "Örnek Mah.\nİstanbul", "0212 000 00 00", "Kadıköy VD 123", "Ödeme peşin.");
        store.SaveAssumptions(Assumptions.Default with { Company = company });
        Assert.Equal(company, store.Load().Assumptions.Company);
    }
}

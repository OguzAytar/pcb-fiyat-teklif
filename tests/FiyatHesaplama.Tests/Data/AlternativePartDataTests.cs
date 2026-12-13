using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Data;

namespace FiyatHesaplama.Tests.Data;

/// <summary>Migration 7: parça özellikleri, ana kayıt, elle bağlar, ürün ve teklif düzeyinde alternatif onayları.</summary>
public sealed class AlternativePartDataTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-alt-{Guid.NewGuid():N}.db");
    private readonly SqliteDatabase _db;

    public AlternativePartDataTests()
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
    public void ParcaOzellikleri_Baglar_VeUrunOnayi_GidisDonus()
    {
        var store = new SqliteWorkspaceStore(_db);
        var primary = new Part { Value = "1K", Package = "R_0805", Manufacturer = "ROYALOHM", UnitPrice = 0.05m, Tolerance = "%5", Rating = "1/8W" };
        var samsung = new Part
        {
            Value = "1K", Package = "R_0805", Manufacturer = "SAMSUNG", ManufacturerPartNumber = "RC2012F102CS",
            Tolerance = "%1", Rating = "1/8W", MinimumOrderQuantity = 50, IsPrimary = false,
        };
        var other = new Part { Value = "1K0", Package = "R_0805", LinkedAlternativeIds = [primary.Id] };
        foreach (var p in new[] { primary, samsung, other }) store.SavePart(p);

        var product = new Product
        {
            Inputs = ReferenceData.P10,
            Bom = [new BomLine { Ref = "R1", Value = "1K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 2, SubstitutePartId = samsung.Id }],
        };
        store.SaveProduct(product);

        var loaded = store.Load();
        var s = loaded.Parts.Single(p => p.Id == samsung.Id);
        Assert.Equal(("RC2012F102CS", "%1", "1/8W", false, 50), (s.ManufacturerPartNumber, s.Tolerance, s.Rating, s.IsPrimary, s.MinimumOrderQuantity));
        Assert.True(loaded.Parts.Single(p => p.Id == primary.Id).IsPrimary);
        Assert.Equal([primary.Id], loaded.Parts.Single(p => p.Id == other.Id).LinkedAlternativeIds);
        Assert.Equal(samsung.Id, Assert.Single(loaded.Products).Bom[0].SubstitutePartId);

        // Parça yeniden kaydedilince (INSERT OR REPLACE) bağ kaybolmaz; silinince bağlar da silinir.
        store.SavePart(other with { Note = "x" });
        Assert.Equal([primary.Id], store.Load().Parts.Single(p => p.Id == other.Id).LinkedAlternativeIds);
        store.DeletePart(primary.Id);
        Assert.Empty(store.Load().Parts.Single(p => p.Id == other.Id).LinkedAlternativeIds);
    }

    [Fact]
    public void TeklifOnaylari_GidisDonus_OnaysizSatirEsitKalir()
    {
        var store = new SqliteQuoteStore(_db);
        var (from, to) = (Guid.NewGuid(), Guid.NewGuid());
        var substituted = new QuoteLine { ProductId = Guid.NewGuid(), Quantity = 3, Substitutions = new Dictionary<Guid, Guid> { [from] = to } };
        var plain = new QuoteLine { ProductId = Guid.NewGuid(), Quantity = 1 };
        var quote = new Quote { Number = "TKL-2026-0009", Date = new DateOnly(2026, 12, 14), Lines = [substituted, plain] };
        store.SaveQuote(quote);

        var loaded = Assert.Single(store.LoadQuotes());
        Assert.Equal(to, loaded.Lines[0].Substitutions[from]);
        Assert.Equal(plain, loaded.Lines[1]);                                      // onaysız satır kayıt eşitliğini korur

        store.SaveQuote(loaded with { Lines = [loaded.Lines[0] with { Substitutions = QuoteLine.NoSubstitutions }, plain] });
        Assert.Empty(store.LoadQuotes()[0].Lines[0].Substitutions);
    }
}

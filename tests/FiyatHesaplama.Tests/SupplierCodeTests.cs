using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Data;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>Tedarikçi kodları (LCSC, Mouser…): metin biçimi, Özdisan ile ortak erişim, sepet, kayıt ve içe aktarma.</summary>
public sealed class SupplierCodeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-codes-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_path)) File.Delete(_path);
    }

    [Fact]
    public void Metin_AyristirmaVeBicim_IcerikleEsit()
    {
        Assert.True(SupplierCodeList.TryParse(" LCSC :C25804 ;Mouser: 603-RC0805FR-071KL; ; DigiKey: A:B ", out var codes, out var error));
        Assert.Null(error);
        Assert.Equal("LCSC: C25804; Mouser: 603-RC0805FR-071KL; DigiKey: A:B", codes.ToString());   // kodda ':' olabilir
        Assert.Equal("C25804", codes.Find("lcsc"));                                                // ad büyük/küçük harf duyarsız
        Assert.Null(codes.Find("Farnell"));

        Assert.True(SupplierCodeList.TryParse(codes.ToString(), out var again, out _));
        Assert.Equal(codes, again);                                                                // gidiş-dönüş, içerik eşitliği
        Assert.Equal(codes.GetHashCode(), again.GetHashCode());
        Assert.Same(SupplierCodeList.Empty, SupplierCodeList.ParseOrEmpty("  "));

        Assert.Equal("Mouser: 1; LCSC: C2", SupplierCodeList.Of([new("LCSC", "C1"), new("Mouser", "1")]).With("lcsc", "C2").ToString());
        Assert.Equal("LCSC: C1", SupplierCodeList.Of([new("LCSC", "C1"), new("Mouser", "1")]).With("Mouser", " ").ToString());
    }

    [Theory]
    [InlineData("C25804", "okunamadı")]
    [InlineData("LCSC:", "okunamadı")]
    [InlineData(": C25804", "okunamadı")]
    [InlineData("LCSC: C1; lcsc: C2", "iki kez")]
    [InlineData("Özdisan: OZ-1", "kendi sütununa")]
    [InlineData("ÖZDİSAN: OZ-1", "kendi sütununa")]
    public void Metin_HataliGirdiReddedilir(string text, string expected)
    {
        Assert.False(SupplierCodeList.TryParse(text, out var codes, out var error));
        Assert.Contains(expected, error);
        Assert.Empty(codes);
        Assert.Empty(SupplierCodeList.ParseOrEmpty(text));                       // veritabanında bozuk metin açılışı durdurmaz
    }

    [Fact]
    public void Parca_OzdisanVeDigerKodlarTekKapidan_TedarikciListesi()
    {
        var part = new Part { Value = "1K", OzdisanCode = " OZ-1K ", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C21190") };
        Assert.Equal("OZ-1K", part.CodeFor("özdisan"));
        Assert.Equal("C21190", part.CodeFor("LCSC"));
        Assert.Equal("", part.CodeFor("Mouser"));

        Part[] parts =
        [
            part,
            new() { Value = "2K", SupplierCodes = SupplierCodeList.ParseOrEmpty("lcsc: C1; Mouser: M1") },
            new() { Value = "3K" },
        ];
        Assert.Equal(["Özdisan", "LCSC", "Mouser"], Part.SuppliersIn(parts));   // Özdisan hep ilk; aynı ad bir kez
    }

    [Fact]
    public void Sepet_SecilenTedarikcininKodlariyla_KoduOlmayanAyri()
    {
        var withBoth = new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.1m, OzdisanCode = "OZ-1K", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C21190") };
        var onlyOz = new Part { Value = "2K", Package = "R_0805", UnitPrice = 0.1m, OzdisanCode = "OZ-2K" };
        var product = new Product
        {
            Inputs = P10,
            Bom =
            [
                new BomLine { Ref = "R1", Value = "1K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 3 },
                new BomLine { Ref = "R2", Value = "2K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
            ],
        };
        var result = MaterialRequirementService.Calculate([new Demand(product, 10)], new PartCatalog([withBoth, onlyOz]),
            new Dictionary<Guid, int>(), new Dictionary<Guid, IReadOnlyDictionary<Guid, int>>(), Defaults);

        var lcsc = SupplierCart.From(result.Lines, "LCSC");
        Assert.Equal("LCSC", lcsc.Supplier);
        Assert.Equal([new CartItem("C21190", 30)], lcsc.Items);
        Assert.Equal(onlyOz.Id, Assert.Single(lcsc.WithoutCode).Part.Id);

        var oz = SupplierCart.From(result.Lines);                                   // varsayılan Özdisan (eski davranış)
        Assert.Equal(["OZ-1K", "OZ-2K"], oz.Items.Select(i => i.Code).Order());
        Assert.Empty(oz.WithoutCode);
    }

    [Fact]
    public void Veritabani_GidisDonus_VeExcelIceAktarmadaKorunur()
    {
        var db = new SqliteDatabase(_path);
        db.Migrate();
        var store = new SqliteWorkspaceStore(db);
        var part = new Part { Value = "1K", Package = "R_0805", OzdisanCode = "OZ-1K", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C21190; Mouser: 603-1K") };
        store.SavePart(part);
        Assert.Equal(part.SupplierCodes, Assert.Single(store.Load().Parts).SupplierCodes);

        // Excel tedarikçi kodlarını bilmez: yeniden içe aktarınca uygulamadaki kodlar kalır.
        var existing = new WorkspaceData(Defaults, [], [part]);
        var imported = new WorkspaceData(Defaults, [], [new Part { Value = "1K", Package = "R_0805", OzdisanCode = "OZ-1K-YENI", UnitPrice = 0.2m }]);
        var merged = Assert.Single(WorkspaceMerge.PreserveIdentities(existing, imported, new HashSet<Guid>(), new DateOnly(2026, 12, 14)).Parts);
        Assert.Equal(("OZ-1K-YENI", "LCSC: C21190; Mouser: 603-1K"), (merged.OzdisanCode, merged.SupplierCodes.ToString()));
    }
}

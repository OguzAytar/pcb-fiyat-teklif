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
    public void SatinAlmaTedarikcisi_MaliyetTedarikcisi_SonraOzdisan_SonraIlkKod()
    {
        var both = new Part { Value = "1K", OzdisanCode = "OZ-1K", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C1; Mouser: M1") };
        Assert.Equal(["Özdisan", "LCSC", "Mouser"], both.AllSupplierCodes.Select(c => c.Supplier));
        Assert.Equal(new SupplierCode("Özdisan", "OZ-1K"), both.DefaultPurchaseCode);                    // Özdisan önce
        Assert.Equal(new SupplierCode("Mouser", "M1"), (both with { CostSupplier = "mouser" }).DefaultPurchaseCode);  // maliyet tedarikçisi
        Assert.Equal("OZ-1K", (both with { CostSupplier = "Farnell" }).DefaultPurchaseCode!.Code);       // orada kodu yok → Özdisan

        var noOzdisan = new Part { Value = "53.6k", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C204566; Elektromall: CR0805") };
        Assert.Equal(new SupplierCode("LCSC", "C204566"), noOzdisan.DefaultPurchaseCode);                // Özdisan kodu yok → ilk kod
        Assert.Equal("Özdisan: OZ-1K; Mouser: M1", PurchaseSuppliers.OtherCodes(both, new SupplierCode("LCSC", "C1")));

        Assert.Null(new Part { Value = "TP" }.DefaultPurchaseCode);
        Assert.Empty(new Part { Value = "TP", OzdisanCode = "  " }.AllSupplierCodes);
    }

    [Fact]
    public void Sepet_HerParcaTekTedarikciye_IkiSepeteBirdenGirmez()
    {
        var both = new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.1m, OzdisanCode = "OZ-1K", SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C21190") };
        var onlyLcsc = new Part { Value = "2K", Package = "R_0805", UnitPrice = 0.1m, SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: C2K") };
        var noCode = new Part { Value = "3K", Package = "R_0805", UnitPrice = 0.1m };
        var product = new Product
        {
            Inputs = P10,
            Bom =
            [
                new BomLine { Ref = "R1", Value = "1K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 3 },
                new BomLine { Ref = "R2", Value = "2K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
                new BomLine { Ref = "R3", Value = "3K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
            ],
        };
        var result = MaterialRequirementService.Calculate([new Demand(product, 10)], new PartCatalog([both, onlyLcsc, noCode]),
            new Dictionary<Guid, int>(), new Dictionary<Guid, IReadOnlyDictionary<Guid, int>>(), Defaults);

        // Varsayılan: iki kodlu parça Özdisan'a, yalnız LCSC kodlu parça LCSC'ye düşer; hiçbiri iki sepette birden yok.
        var oz = SupplierCart.From(result.Lines);
        Assert.Equal([new CartItem("OZ-1K", 30)], oz.Items);
        Assert.Equal([("LCSC", 1)], oz.OtherSuppliers);
        Assert.Equal(noCode.Id, Assert.Single(oz.WithoutCode).Part.Id);

        var lcsc = SupplierCart.From(result.Lines, "lcsc");
        Assert.Equal([new CartItem("C2K", 10)], lcsc.Items);
        Assert.Equal([("Özdisan", 1)], lcsc.OtherSuppliers);

        // Elle seçim: iki kodlu parça LCSC'ye alınır → Özdisan sepetinden çıkar.
        var choice = new PurchaseSuppliers();
        Assert.True(choice.Choose(both, "LCSC"));
        Assert.False(choice.Choose(onlyLcsc, "Özdisan"));                         // orada kodu yok: değişmez
        Assert.Equal(["C21190", "C2K"], SupplierCart.From(result.Lines, "LCSC", choice).Items.Select(i => i.Code).Order());
        Assert.Empty(SupplierCart.From(result.Lines, "Özdisan", choice).Items);

        Assert.True(choice.Choose(both, "Özdisan"));                              // varsayılana dönen seçim saklanmaz
        Assert.False(choice.HasChoices);
        Assert.Equal(2, choice.ChooseAll(result.Lines.Select(l => l.Part), "LCSC"));
        Assert.Equal("LCSC", choice.For(both)!.Supplier);
        choice.Reset();
        Assert.Equal("Özdisan", choice.For(both)!.Supplier);
    }

    [Fact]
    public void IhtiyacListesiExcel_TedarikciVeSiparisKoduSutunlari()
    {
        var onlyLcsc = new Part { Value = "2K", Package = "R_0805", UnitPrice = 0.1m, SupplierCodes = SupplierCodeList.ParseOrEmpty("LCSC: 0042; Mouser: M2") };
        var noCode = new Part { Value = "3K", Package = "R_0805", UnitPrice = 0.1m };
        var product = new Product
        {
            Inputs = P10,
            Bom =
            [
                new BomLine { Ref = "R2", Value = "2K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
                new BomLine { Ref = "R3", Value = "3K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
            ],
        };
        var result = MaterialRequirementService.Calculate([new Demand(product, 10)], new PartCatalog([onlyLcsc, noCode]),
            new Dictionary<Guid, int>(), new Dictionary<Guid, IReadOnlyDictionary<Guid, int>>(), Defaults);
        var xlsx = Path.ChangeExtension(_path, ".xlsx");
        try
        {
            new FiyatHesaplama.Interop.Excel.ClosedXmlRequirementExporter().ExportList(xlsx, result, "test", new PurchaseSuppliers());
            using var book = new ClosedXML.Excel.XLWorkbook(xlsx);
            var sheet = book.Worksheet(1);
            Assert.Equal(("Tedarikçi", "Sipariş kodu", "Value"), (sheet.Cell(3, 1).GetString(), sheet.Cell(3, 2).GetString(), sheet.Cell(3, 3).GetString()));
            var rows = Enumerable.Range(4, 2).Select(r => (sheet.Cell(r, 1).GetString(), sheet.Cell(r, 2).GetString(), sheet.Cell(r, 3).GetString(),
                sheet.Cell(r, 18).GetString())).OrderBy(x => x.Item3).ToList();
            Assert.Equal(("LCSC", "0042", "2K", "Mouser: M2"), rows[0]);           // kod metin olarak: baştaki sıfırlar korunur
            Assert.Equal(("kod yok", "", "3K", ""), rows[1]);
        }
        finally
        {
            if (File.Exists(xlsx)) File.Delete(xlsx);
        }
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

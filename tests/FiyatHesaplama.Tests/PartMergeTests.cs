using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Data;
using FiyatHesaplama.Tests.ViewModels;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests;

/// <summary>
/// Aynı fiziksel parçanın farklı değerlerle açılmış kayıtları (buton: ARTI, OK, BOOT → DTS-62R-V): eş değerler,
/// değerden bağımsız eşleşme, birleştirme (stok, onaylar, bağlar), veritabanı ve Excel'den yeniden içe aktarma.
/// </summary>
public sealed class PartMergeTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    private static Part Button(string value, string package = "SW_PUSH", string code = "DTS-62R-V", decimal price = 3.76m) =>
        new() { Value = value, Package = package, OzdisanCode = code, UnitPrice = price, Manufacturer = "DIPTRONICS" };

    private static BomLine Line(string value, string footprint = "Button_Switch_THT:SW_PUSH_6mm") =>
        new() { Ref = value, Value = value, Footprint = footprint, QuantityPerBoard = 1 };

    [Fact]
    public void Katalog_TamAnahtar_EsDeger_SonraKilif()
    {
        var boot = Button("BOOT") with { ValueAliases = ValueAliasList.Parse("ARTI; ok") };
        var reset = Button("RESET", code: "X");                                   // kendi tam anahtarı var
        var big = Button("Onay", "SW_PUSH-12mm", "DS1041") with { MatchAnyValue = true };
        var catalog = new PartCatalog([boot, reset, big]);

        Assert.Equal(boot.Id, catalog.Find("OK|SW_PUSH")!.Id);                    // eş değer (harf duyarsız)
        Assert.Equal(reset.Id, catalog.Find("RESET|SW_PUSH")!.Id);
        Assert.Null(catalog.Find("MENU|SW_PUSH"));                               // eş değer değil, kılıf "her değer" değil
        Assert.Equal(big.Id, catalog.Find("Yukarı|SW_PUSH-12mm")!.Id);           // değerden bağımsız
        Assert.Null(catalog.FindExact("ARTI|SW_PUSH"));
        Assert.Empty(catalog.DuplicateKeys);
    }

    [Fact]
    public void Katalog_TamAnahtarEsDegerdenOncelikli_CakismaUyarilir()
    {
        var a = Button("A") with { ValueAliases = ValueAliasList.Parse("B; C"), MatchAnyValue = true };
        var b = Button("B", code: "Y");
        var c = Button("D", code: "Z") with { ValueAliases = ValueAliasList.Parse("C"), MatchAnyValue = true };
        var catalog = new PartCatalog([a, b, c]);

        Assert.Equal(b.Id, catalog.Find("B|SW_PUSH")!.Id);
        Assert.Equal(["C|SW_PUSH", "(her değer)|SW_PUSH"], catalog.DuplicateKeys);
        Assert.Null(new PartCatalog([Button("E", package: "") with { MatchAnyValue = true }]).Find("X|"));  // kılıfsız kayıt her şeyi yutmaz
    }

    [Fact]
    public void EsDegerListesi_AyristirmaVeEsitlik()
    {
        var list = ValueAliasList.Parse(" ARTI ; ok;; OK ; MENU ");
        Assert.Equal(["ARTI", "ok", "MENU"], list);
        Assert.Equal("ARTI; ok; MENU", list.ToString());
        Assert.Equal(list, ValueAliasList.Parse("ARTI; ok; MENU"));
        Assert.Equal(["ARTI", "MENU"], list.Without("OK"));
    }

    [Fact]
    public void Birlestirme_Kurallari()
    {
        var other = Button("ST3485", "SOIC-8", "ST");
        var target = Button("BOOT") with { ValueAliases = ValueAliasList.Parse("PROG") };
        var arti = Button("ARTI") with
        {
            ValueAliases = ValueAliasList.Parse("PLUS"), MatchAnyValue = true, LinkedAlternativeIds = [other.Id],
            SupplierCodes = SupplierCodeList.Of([new("LCSC", "C1")]),
        };
        var ok = Button("OK") with { ManufacturerPartNumber = "DTS-62R-V", LinkedAlternativeIds = [arti.Id] };
        var wrongPackage = Button("Onay", "SW_PUSH-12mm");

        // Aday: aynı kılıftaki her kayıt (kod farklı olsa da); seçim kullanıcının. Farklı kılıf aday değildir.
        Assert.Equal(["ARTI", "OK"], PartMerge.Candidates(target, [target, ok, arti, other, wrongPackage]).Select(p => p.Value));
        Assert.Contains(PartMerge.Candidates(target, [target, Button("SIFIRLA", code: "BAŞKA")]), p => p.Value == "SIFIRLA");

        var merged = PartMerge.Merge(target, [arti, ok]);
        Assert.Equal(["PROG", "ARTI", "PLUS", "OK"], merged.ValueAliases);
        Assert.True(merged.MatchAnyValue);
        Assert.Equal((target.Id, "BOOT", 3.76m), (merged.Id, merged.Value, merged.UnitPrice!.Value));
        Assert.Equal("C1", merged.SupplierCodes.Find("LCSC"));
        Assert.Equal([other.Id], merged.LinkedAlternativeIds);                    // kendi içine bağ atılır
        Assert.Throws<ArgumentException>(() => PartMerge.Merge(target, [wrongPackage]));
    }

    [Fact]
    public void Birlestirme_StokOnaylarVeBaglarTasinir()
    {
        var boot = Button("BOOT");
        var arti = Button("ARTI");
        var ok = Button("OK", price: 9m);
        var alt = Button("KAYNAK", "SW_PUSH", "OTHER") with { LinkedAlternativeIds = [arti.Id] };
        var product = new Product
        {
            Inputs = ReferenceData.P10,
            Bom = [Line("BOOT"), Line("ARTI") with { SubstitutePartId = alt.Id }, Line("OK")],
        };
        var store = new InMemoryStore(new WorkspaceData(Assumptions.Default, [product], [boot, arti, ok, alt]));
        var workspace = new Workspace(store, new ImmediatePersistence(), Clock);
        workspace.Load();
        var stockStore = new InMemoryStockStore();
        var inventory = new InventoryBook(stockStore, new ImmediatePersistence());
        inventory.Load();
        var day = new DateTime(2026, 12, 1);
        inventory.Add([new StockMovement(Guid.NewGuid(), day, arti.Id, StockMovementKind.Receipt, 30),
                       new StockMovement(Guid.NewGuid(), day, ok.Id, StockMovementKind.Receipt, 12),
                       new StockMovement(Guid.NewGuid(), day, boot.Id, StockMovementKind.Receipt, 5)]);
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        var quote = quotes.Create();
        quotes.Update(quote.Id, q => q with
        {
            Lines = [new QuoteLine { ProductId = product.Id, Quantity = 2, Substitutions = new Dictionary<Guid, Guid> { [ok.Id] = alt.Id } }],
        });
        var service = new PartMergeService(workspace, inventory, quotes);

        Assert.Equal(["ARTI", "KAYNAK", "OK"], service.CandidatesFor(boot.Id).Select(p => p.Value));
        var merged = service.Merge(boot.Id, [arti.Id, ok.Id])!;

        Assert.Equal(["ARTI", "OK"], merged.ValueAliases);
        Assert.Equal(new[] { boot.Id, alt.Id }.Order(), workspace.Parts.Select(p => p.Id).Order());
        Assert.Equal((47, 0, 0), (inventory.StockOf(boot.Id), inventory.StockOf(arti.Id), inventory.StockOf(ok.Id)));
        Assert.All(stockStore.Saved, m => Assert.Equal(boot.Id, m.PartId));     // geçmiş de taşındı
        Assert.Equal([boot.Id], workspace.FindPart(alt.Id)!.LinkedAlternativeIds);
        Assert.Equal(alt.Id, workspace.FindProduct(product.Id)!.Bom[1].SubstitutePartId);   // onay alternatif tarafında kaldı
        Assert.Equal(alt.Id, quotes.Find(quote.Id)!.Lines[0].Substitutions[boot.Id]);     // teklif onayı hedefe çevrildi
        Assert.Equal(3, workspace.UsageOf(merged));

        var bom = workspace.Price(workspace.FindProduct(product.Id)!).Bom;
        Assert.Equal(0, bom.Summary.UnpricedCount);
        Assert.Equal(new[] { boot.Id, alt.Id, boot.Id }, bom.Lines.Select(l => l.Part!.Id));   // ARTI onaylı alternatifi kullanıyor
    }

    [Fact]
    public void Veritabani_EsDegerlerVeStokTasimaGidisDonus()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fiyat-merge-{Guid.NewGuid():N}.db");
        try
        {
            var db = new SqliteDatabase(path);
            db.Migrate();
            var store = new SqliteWorkspaceStore(db);
            var part = Button("BOOT") with { ValueAliases = ValueAliasList.Parse("ARTI; OK"), MatchAnyValue = true };
            store.SavePart(part);
            var loaded = store.Load().Parts.Single();
            Assert.Equal((part.ValueAliases, true), (loaded.ValueAliases, loaded.MatchAnyValue));

            var stock = new SqliteStockStore(db);
            Guid a = Guid.NewGuid(), b = Guid.NewGuid();
            stock.AddMovements([new StockMovement(Guid.NewGuid(), DateTime.Today, a, StockMovementKind.Receipt, 3),
                                new StockMovement(Guid.NewGuid(), DateTime.Today, b, StockMovementKind.Receipt, 4)]);
            stock.ReassignMovements([a], b);
            Assert.All(stock.LoadMovements(), m => Assert.Equal(b, m.PartId));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public void ExceldenYenidenIceAktarma_EsDegerYenidenKayitAcmaz()
    {
        var boot = Button("BOOT") with { ValueAliases = ValueAliasList.Parse("ARTI; OK"), MatchAnyValue = true };
        var existing = new WorkspaceData(Assumptions.Default, [], [boot]);
        var excel = new WorkspaceData(Assumptions.Default, [],
            [Button("ARTI", price: 4m), Button("OK", price: 4m), Button("YENI", code: "NEW")]);   // BOOT Excel'de yok

        var merged = WorkspaceMerge.PreserveIdentities(existing, excel, new HashSet<Guid>(), new DateOnly(2026, 12, 14)).Parts;

        Assert.Equal(["BOOT", "YENI"], merged.Select(p => p.Value).Order());   // eş değerler emildi, yeni parça kaldı
        Assert.Equal(boot.ValueAliases, merged.Single(p => p.Id == boot.Id).ValueAliases);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ParcaEkrani_KullaniciSecer_OtomatikSecimYok(bool confirm)
    {
        var boot = Button("BOOT");
        var store = new InMemoryStore(new WorkspaceData(Assumptions.Default, [],
            [boot, Button("ARTI"), Button("OK"), Button("SIFIRLA", code: "BAŞKA"), Button("Onay", "SW_PUSH-12mm", "DS1041")]));
        var workspace = new Workspace(store, new ImmediatePersistence(), Clock);
        workspace.Load();
        var dialogs = new FakeDialogs(confirm);
        var page = new PartsPageViewModel(workspace, dialogs, new WeakReferenceMessenger());
        Assert.Null(page.Warning);                                                // otomatik "tekrar kayıt" uyarısı yok

        page.SelectedPart = page.AllParts.Single(p => p.Value == "BOOT");
        var panel = page.Merge;
        Assert.Equal(["ARTI", "OK", "SIFIRLA"], panel.Rows.Select(r => r.Value));  // 12 mm (farklı kılıf) listede yok
        Assert.All(panel.Rows, r => Assert.False(r.IsChecked));                   // hiçbiri önceden işaretli değil
        Assert.False(panel.MergeCommand.CanExecute(null));

        panel.Rows.Single(r => r.Value == "ARTI").IsChecked = true;
        panel.Rows.Single(r => r.Value == "SIFIRLA").IsChecked = true;
        Assert.Equal("2 kayıt seçili.", panel.SelectionText);
        panel.MergeCommand.Execute(null);

        Assert.Contains("⚠ Özdisan kodu farklı olanlar var: SIFIRLA", dialogs.Messages.Single());
        Assert.Equal(confirm ? 3 : 5, workspace.Parts.Count);
        if (!confirm) return;
        Assert.Equal("ARTI; SIFIRLA", page.AllParts.Single(p => p.Value == "BOOT").ValueAliasesText);
        Assert.Equal(["OK"], panel.Rows.Select(r => r.Value));                    // OK işaretlenmediği için ayrı kaldı
        Assert.NotNull(workspace.Parts.SingleOrDefault(p => p.Value == "Onay"));
    }

    [Fact]
    public void Ayirma_EsDegerKendiKaydinaDoner_BomYeniKaydaBaglanir()
    {
        var boot = Button("BOOT") with { ValueAliases = ValueAliasList.Parse("ARTI; OK"), Description = "6x6" };
        var product = new Product { Inputs = ReferenceData.P10, Bom = [Line("BOOT"), Line("ARTI"), Line("OK")] };
        var workspace = new Workspace(new InMemoryStore(new WorkspaceData(Assumptions.Default, [product], [boot])), new ImmediatePersistence(), Clock);
        workspace.Load();
        Assert.Throws<ArgumentException>(() => PartMerge.Split(boot, "MENU"));

        var arti = workspace.SplitAlias(boot.Id, "arti")!;                         // harf duyarsız; ad özgün yazımıyla

        Assert.Equal(("ARTI", "SW_PUSH", "DTS-62R-V", "6x6", 3.76m), (arti.Value, arti.Package, arti.OzdisanCode, arti.Description, arti.UnitPrice!.Value));
        Assert.NotEqual(boot.Id, arti.Id);
        Assert.Empty(arti.ValueAliases);
        Assert.Equal(["OK"], workspace.FindPart(boot.Id)!.ValueAliases);
        var lines = workspace.Price(workspace.FindProduct(product.Id)!).Bom.Lines;
        Assert.Equal(new[] { boot.Id, arti.Id, boot.Id }, lines.Select(l => l.Part!.Id));
        Assert.Equal((2, 1), (workspace.UsageOf(workspace.FindPart(boot.Id)!), workspace.UsageOf(arti)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ParcaEkrani_BirlestirilenAdlarGorunur_AyirOnayla(bool confirm)
    {
        var boot = Button("BOOT") with { ValueAliases = ValueAliasList.Parse("ARTI; OK") };
        var product = new Product { Inputs = ReferenceData.P10, Bom = [Line("ARTI"), Line("ARTI") with { Ref = "SW9" }] };
        var workspace = new Workspace(new InMemoryStore(new WorkspaceData(Assumptions.Default, [product], [boot])), new ImmediatePersistence(), Clock);
        workspace.Load();
        var dialogs = new FakeDialogs(confirm);
        var page = new PartsPageViewModel(workspace, dialogs, new WeakReferenceMessenger());
        page.SelectedPart = page.AllParts.Single();
        var panel = page.Merge;

        Assert.Equal([new MergedAliasRow("ARTI", 2), new MergedAliasRow("OK", 0)], panel.Aliases);
        Assert.StartsWith("Bu kayda birleştirilmiş 2 ad var.", panel.AliasesText);

        panel.SplitCommand.Execute(panel.Aliases[0]);

        Assert.Contains("2 BOM satırı yeni kayda bağlanır", dialogs.Messages.Single());
        Assert.Equal(confirm ? 2 : 1, workspace.Parts.Count);
        Assert.Equal(confirm ? ["OK"] : ["ARTI", "OK"], panel.Aliases.Select(a => a.Value));
    }
}

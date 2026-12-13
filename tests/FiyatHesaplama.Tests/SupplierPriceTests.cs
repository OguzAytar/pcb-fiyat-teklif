using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Data;
using FiyatHesaplama.Tests.ViewModels;
using FiyatHesaplama.ViewModels.Parts;

namespace FiyatHesaplama.Tests;

/// <summary>
/// Tedarikçi fiyatları (TRY/USD, tarihli): saklama biçimi, tarih damgası, maliyette kullanılan tedarikçi, kurla
/// güncellenen TL maliyet, veritabanı (migration 9) ve Parça Veritabanı paneli.
/// </summary>
public sealed class SupplierPriceTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Liste_TedarikciBasinaTekFiyat_SaklamaBicimiGidisDonus()
    {
        var list = SupplierPriceList.Of(
        [
            new("LCSC", 0.0123m, PriceCurrency.USD, Today),
            new("Mouser", 0.05m, PriceCurrency.USD, null),
            new("lcsc", 0.011m, PriceCurrency.USD, Today),            // aynı tedarikçi: sonraki geçerli
            new("Direnç Dünyası", 0.45m, PriceCurrency.TRY, Today.AddDays(-3)),
        ]);

        Assert.Equal(3, list.Count);
        Assert.Equal(0.011m, list.Find("LCSC")!.Price);
        Assert.Equal(list, SupplierPriceList.FromStorage(list.ToStorage()));     // içerik eşitliği
        Assert.Equal(SupplierPriceList.Empty, SupplierPriceList.FromStorage("bozuk satır\nLCSC\tabc\tUSD\t"));
        Assert.Equal("Direnç Dünyası", list.Cheapest(51m)!.Supplier);           // 0,45 TL < 0,011 × 51 = 0,561 TL
        Assert.Equal("LCSC", list.Cheapest(30m)!.Supplier);                     // 0,33 TL < 0,45 TL
    }

    [Fact]
    public void TarihDamgasi_YalnizcaDegisenFiyataBugun()
    {
        var old = SupplierPriceList.Of([new("LCSC", 0.0123m, PriceCurrency.USD, Today.AddDays(-40)), new("Mouser", 0.05m, PriceCurrency.USD, Today.AddDays(-40))]);
        var edited = old.With(new SupplierPrice("mouser", 0.06m, PriceCurrency.USD, null)).With(new SupplierPrice("DigiKey", 0.07m, PriceCurrency.USD, null));

        var stamped = edited.Stamp(old, Today);

        Assert.Equal(Today.AddDays(-40), stamped.Find("LCSC")!.Date);           // değişmedi
        Assert.Equal((Today, "Mouser"), (stamped.Find("Mouser")!.Date, stamped.Find("Mouser")!.Supplier));   // değişti; adın yazımı korunur
        Assert.Equal(Today, stamped.Find("DigiKey")!.Date);                     // yeni
    }

    [Fact]
    public void EtkinFiyat_SeciliTedarikciKurlaCevrilir_KademelerDevreDisi()
    {
        var part = new Part
        {
            Value = "MAX485", Package = "SOIC-8_3.9x4.9mm", UnitPrice = 30m, PriceBreaks = [new PriceBreak(10, 25m)],
            SupplierPrices = SupplierPriceList.Of([new("LCSC", 0.5m, PriceCurrency.USD, Today)]),
        };

        Assert.Same(part, SupplierPricing.Effective(part, 50m));                // seçim yok → ana fiyat
        var effective = SupplierPricing.Effective(part with { CostSupplier = "lcsc" }, 50m);
        Assert.Equal((25m, 0, Today), (effective.UnitPrice!.Value, effective.PriceBreaks.Count, effective.PriceDate!.Value));

        var missing = part with { CostSupplier = "Mouser" };                    // seçili ama fiyatı yok → ana fiyat + uyarı
        Assert.Same(missing, SupplierPricing.Effective(missing, 50m));
        Assert.True(SupplierPricing.IsCostSupplierMissing(missing));
    }

    [Fact]
    public void Maliyet_SeciliTedarikcidenHesaplanir_KurDegisinceGuncellenir()
    {
        var (workspace, _, product, part) = TestWorkspace.Create(Clock);
        workspace.SavePart(workspace.FindPart(part.Id)! with
        {
            SupplierPrices = SupplierPriceList.Of([new("LCSC", 0.01m, PriceCurrency.USD, null)]),
        });
        Assert.Equal(1.0m, workspace.Price(product).Bom.Summary.PricedTotal);  // seçim yok: 2 × 0,50 TL

        workspace.SavePart(workspace.FindPart(part.Id)! with { CostSupplier = "LCSC" });
        Assert.Equal(2 * 0.01m * workspace.Assumptions.UsdTry, workspace.Price(product).Bom.Summary.PricedTotal);

        workspace.UpdateAssumptions(workspace.Assumptions with { UsdTry = 60m });
        Assert.Equal(1.2m, workspace.Price(product).Bom.Summary.PricedTotal);  // 2 × 0,01 × 60
        Assert.Equal(0.5m, workspace.FindPart(part.Id)!.UnitPrice);            // ham kayıt değişmez
        Assert.Equal(Today, workspace.FindPart(part.Id)!.SupplierPrices[0].Date);
    }

    [Fact]
    public void Veritabani_TedarikciFiyatlariVeSecimGidisDonus()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fiyat-sp-{Guid.NewGuid():N}.db");
        try
        {
            var db = new SqliteDatabase(path);
            db.Migrate();
            var store = new SqliteWorkspaceStore(db);
            var withPrices = new Part
            {
                Value = "10K", Package = "R_0805", UnitPrice = 0.5m, CostSupplier = "LCSC",
                SupplierPrices = SupplierPriceList.Of([new("LCSC", 0.0012m, PriceCurrency.USD, Today), new("Özdisan", 0.45m, PriceCurrency.TRY, null)]),
            };
            var plain = new Part { Value = "1K", Package = "R_0805" };
            store.SavePart(withPrices);
            store.SavePart(plain);

            var loaded = store.Load().Parts.ToDictionary(p => p.Id);
            Assert.Equal((withPrices.SupplierPrices, "LCSC"), (loaded[withPrices.Id].SupplierPrices, loaded[withPrices.Id].CostSupplier));
            Assert.Equal(Today, loaded[withPrices.Id].SupplierPrices.Find("LCSC")!.Date);
            Assert.Equal((SupplierPriceList.Empty, (string?)null), (loaded[plain.Id].SupplierPrices, loaded[plain.Id].CostSupplier));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public void Panel_KaydetMaliyetteKullanSil()
    {
        var (workspace, _, product, part) = TestWorkspace.Create(Clock);
        var panel = new PartSupplierPricesViewModel(workspace);
        panel.Show(part.Id);
        Assert.Equal("Maliyette: birim fiyat sütunu", panel.CostText);

        panel.NewSupplier = "LCSC";
        panel.NewPrice.Text = "0,01";
        panel.NewCurrency = PriceCurrency.USD;
        Assert.True(panel.SaveCommand.CanExecute(null));
        panel.SaveCommand.Execute(null);
        panel.Refresh();                                                       // sayfa Changed'de çağırır

        var row = Assert.Single(panel.Rows);
        Assert.Equal(("LCSC", "0,01 USD", "14.12.2026", ""), (row.Supplier, row.PriceText, row.DateText, row.Status));
        Assert.Equal("", panel.NewSupplier);                                   // form temizlendi

        panel.UseForCostCommand.Execute(row);
        panel.Refresh();
        Assert.Equal("✓ maliyette", panel.Rows[0].Status);
        Assert.StartsWith("Maliyette: LCSC — 0,01 USD × 51,097 = 0,511", panel.CostText);
        Assert.True(panel.UseMainPriceCommand.CanExecute(null));

        panel.RemoveCommand.Execute(panel.Rows[0]);                            // maliyetteki fiyat silinince ana fiyata döner
        panel.Refresh();
        Assert.Null(workspace.FindPart(part.Id)!.CostSupplier);
        Assert.Empty(panel.Rows);
        Assert.Equal(1.0m, workspace.Price(product).Bom.Summary.PricedTotal);
    }

    [Theory]
    [InlineData("", "0,01")]
    [InlineData("LCSC", "")]
    [InlineData("LCSC", "abc")]
    [InlineData("LCSC", "0")]
    public void Panel_GecersizGirisKaydedilmez(string supplier, string price)
    {
        var (workspace, _, _, part) = TestWorkspace.Create(Clock);
        var panel = new PartSupplierPricesViewModel(workspace);
        panel.Show(part.Id);
        panel.NewSupplier = supplier;
        panel.NewPrice.Text = price;

        Assert.False(panel.SaveCommand.CanExecute(null));
    }
}

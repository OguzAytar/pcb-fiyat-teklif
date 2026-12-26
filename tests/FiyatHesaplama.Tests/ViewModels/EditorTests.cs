using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.ViewModels.Shared;
using FiyatHesaplama.ViewModels.Comparison;
using FiyatHesaplama.ViewModels.Presentation;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

public class DiscountEditorTests
{
    [Fact]
    public void Yuzde_DigerIkiAlanHesaplanir()
    {
        var editor = new DiscountEditorViewModel();
        editor.UpdatePrice(1000m);
        editor.Percent.Text = "10";

        Assert.Equal(DiscountMode.Percent, editor.PinnedMode);
        Assert.Equal(100m, editor.Amount.Value);
        Assert.Equal(900m, editor.DiscountedPrice.Value);
    }

    [Fact]
    public void HedefFiyat_Sabitlenir_FiyatDegisinceKorunur()
    {
        var editor = new DiscountEditorViewModel();
        var changes = 0;
        editor.SettingChanged += (_, _) => changes++;
        editor.UpdatePrice(1000m);

        editor.DiscountedPrice.Text = "800";
        Assert.True(editor.IsPricePinned);
        Assert.Equal(0.20m, editor.Percent.Value);
        Assert.Equal(1, changes);

        // Adet/marj değişti → fiyat 2000 oldu: hedef fiyat 800 sabit kalır, yüzde yeniden hesaplanır.
        editor.UpdatePrice(2000m);
        Assert.Equal(800m, editor.DiscountedPrice.Value);
        Assert.Equal(0.60m, editor.Percent.Value);
        Assert.Equal(1, changes);   // fiyat güncellemesi kullanıcı değişikliği değildir
    }

    [Fact]
    public void Temizle_IskontoYok()
    {
        var editor = new DiscountEditorViewModel();
        editor.UpdatePrice(1000m);
        editor.Amount.Text = "50";
        editor.ClearCommand.Execute(null);
        Assert.Equal(0m, editor.Amount.Value);
        Assert.Equal(1000m, editor.DiscountedPrice.Value);
    }
}

public class WorkspaceTests
{
    [Fact]
    public void UrunGuncelleme_KaydedilirVeKaynakIleBildirilir()
    {
        var (ws, store, product, _) = TestWorkspace.Create();
        WorkspaceChangedEventArgs? seen = null;
        ws.Changed += (_, e) => seen = e;
        var source = new object();

        ws.UpdateProduct(product.Id, p => p with { Revision = "B" }, source);

        Assert.Equal("B", ws.FindProduct(product.Id)!.Revision);
        Assert.Contains($"product:{product.Name}", store.Log);
        Assert.Equal(WorkspaceChangeKind.Product, seen!.Kind);
        Assert.Same(source, seen.Source);
    }

    [Fact]
    public void DegisiklikYoksa_KayitVeOlayYok()
    {
        var (ws, store, product, _) = TestWorkspace.Create();
        var raised = false;
        ws.Changed += (_, _) => raised = true;
        ws.UpdateProduct(product.Id, p => p);
        Assert.False(raised);
        Assert.Empty(store.Log);
    }

    [Fact]
    public void ParcaFiyatiDegisince_UrunMaliyetiDegisir()
    {
        var (ws, _, product, part) = TestWorkspace.Create();
        Assert.Equal(1.0m, ws.Price(ws.FindProduct(product.Id)!).Bom.Summary.PricedTotal);   // 2 × 0,5 ("10k" ↔ "10K")

        ws.SavePart(part with { UnitPrice = 2m });
        Assert.Equal(4.0m, ws.Price(ws.FindProduct(product.Id)!).Bom.Summary.PricedTotal);
    }

    [Fact]
    public void KullanimSayisi_BomVeUrunSilinmesiyleGuncellenir()
    {
        var (ws, _, product, part) = TestWorkspace.Create();
        Assert.Equal(1, ws.UsageOf(part));

        ws.DuplicateProduct(product.Id);
        Assert.Equal(2, ws.UsageOf(part));

        ws.UpdateProduct(product.Id, p => p with { Bom = [] });
        Assert.Equal(1, ws.UsageOf(part));
    }

    [Fact]
    public void GecikmeliKayit_AyniAnahtardaSonuncuYazilir()
    {
        var written = new List<int>();
        using var persistence = new DebouncedPersistence(TimeSpan.FromHours(1));
        persistence.Schedule("a", () => written.Add(1));
        persistence.Schedule("b", () => written.Add(2));
        persistence.Schedule("a", () => written.Add(3));
        Assert.Empty(written);

        persistence.Flush();
        Assert.Equal([3, 2], written);
    }
}

public class ProductEditorTests
{
    [Fact]
    public void MarjDegisince_UrunKaydedilirVeFiyatYenilenir()
    {
        var (ws, store, product, _) = TestWorkspace.Create();
        using var editor = new ProductEditorViewModel(product, ws);
        var before = editor.Pricing!.Cost!.PriceInclVat;

        editor.Inputs.Single(i => i.Field == nameof(ProductInputs.Margin)).Input.Text = "100";

        Assert.Equal(1.00m, ws.FindProduct(product.Id)!.Inputs.Margin);
        Assert.True(editor.Pricing!.Cost!.PriceInclVat > before);
        Assert.Contains(store.Log, l => l.StartsWith("product:"));
    }

    [Fact]
    public void AdetSifir_AlanHatasiVeHesapYok()
    {
        var (ws, _, product, _) = TestWorkspace.Create();
        using var editor = new ProductEditorViewModel(product, ws);
        var quantity = editor.Inputs.Single(i => i.Field == nameof(ProductInputs.Quantity)).Input;

        quantity.Text = "0";

        Assert.NotNull(quantity.Error);
        Assert.NotNull(editor.Error);
        Assert.Null(editor.Pricing!.Cost);
    }

    [Fact]
    public void GecersizMetin_Kaydedilmez()
    {
        var (ws, store, product, _) = TestWorkspace.Create();
        using var editor = new ProductEditorViewModel(product, ws);
        editor.Inputs.Single(i => i.Field == nameof(ProductInputs.TestPerBoard)).Input.Text = "abc";
        Assert.Empty(store.Log);
    }

    [Fact]
    public void BaskaEkrandanParcaDegisince_EditorYenilenir()
    {
        var (ws, _, product, part) = TestWorkspace.Create();
        using var editor = new ProductEditorViewModel(product, ws);
        ws.SavePart(part with { UnitPrice = 10m });
        Assert.Equal(20m, editor.Pricing!.Bom.Summary.PricedTotal);
    }

    /// <summary>Hesap kartının son bölümü: nihai fiyatın dolar karşılığı. Kur ya da iskonto değişince yenilenir.</summary>
    [Fact]
    public void HesapKarti_SondaDolarKarsiligi()
    {
        var (ws, _, product, _) = TestWorkspace.Create();
        ws.UpdateAssumptions(ws.Assumptions with { UsdTry = 50m });
        using var editor = new ProductEditorViewModel(product, ws);

        ResultRow[] Usd() => [.. editor.Results.SkipWhile(r => r.Label != "Dolar karşılığı (USD)")];
        Assert.Equal(["Dolar karşılığı (USD)", "USD/TRY kuru", "Birim fiyat (KDV hariç)", "Birim fiyat (KDV dahil)",
            "Sipariş toplamı (KDV hariç)", "Sipariş toplamı (KDV dahil)"], Usd().Select(r => r.Label));
        Assert.Equal("50,000", Usd()[1].Value);
        Assert.Equal(TrFormat.Money(editor.Pricing!.Cost!.PriceInclVat / 50m), Usd()[3].Value);
        Assert.All(Usd(), r => Assert.Null(r.Tag));

        editor.Discount.DiscountedPrice.Text = "100";
        Assert.Equal("2,00", Usd()[3].Value);
        Assert.Equal("iskontolu", Usd()[3].Tag);

        ws.UpdateAssumptions(ws.Assumptions with { UsdTry = 40m });
        Assert.Equal("2,50", Usd()[3].Value);
    }
}

public class ComparisonTests
{
    [Fact]
    public void ToplanabilirSatirlar_ToplamSutunu()
    {
        var (ws, _, product, _) = TestWorkspace.Create();
        ws.DuplicateProduct(product.Id);
        var pricings = ws.Products.Select(p => ws.Price(p)).ToList();

        var rows = ComparisonPageViewModel.BuildRows(pricings);
        var total = rows.Single(r => r.Label == "Satış toplamı (KDV dahil)");
        var expected = pricings.Sum(p => p.Cost!.SalesTotalInclVat);

        Assert.Equal(2, total.Cells.Count);
        Assert.Equal(Core.Formatting.TrFormat.Money(expected), total.Total);
        Assert.Equal("", rows.Single(r => r.Label == "Toplam maliyet").Total);   // birim değerler toplanmaz
    }
}

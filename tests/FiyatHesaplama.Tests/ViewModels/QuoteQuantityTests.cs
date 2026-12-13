using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>
/// Ürün sayfasındaki adet ile teklif satırı adedi: fiyat her zaman satır adediyle hesaplanır; ürünün adedi ve iskontosu
/// yalnızca yeni satırın başlangıç değeridir; elle girilmiş kargo farklı adette uyarı verir.
/// </summary>
public class QuoteQuantityTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(150, 20, false)]     // elle kargo, ürünün kendi adedi
    [InlineData(150, 5, true)]       // elle kargo, farklı adet → uyarı
    [InlineData(null, 5, false)]     // kural (eşik) uygulanıyor → uyarı yok
    public void ElleKargo_FarkliAdetteIsaretlenir(int? manualShipping, int lineQuantity, bool expected)
    {
        var product = new Product { Inputs = KartOkuyucu with { MaterialShippingManual = manualShipping } };
        var pricing = QuotePricingService.PriceLive(new QuoteLine { ProductId = product.Id, Quantity = lineQuantity },
            product, new PartCatalog([]), Defaults);

        Assert.True(pricing.IsPriced);
        Assert.Equal(expected, pricing.ManualShippingAtOtherQuantity);
    }

    [Fact]
    public void UrunAdedi_TeklifFiyatiniDegistirmez()
    {
        var product = new Product { Inputs = P10 };
        var line = new QuoteLine { ProductId = product.Id, Quantity = 5 };
        var a = QuotePricingService.PriceLive(line, product, new PartCatalog([]), Defaults);
        var b = QuotePricingService.PriceLive(line, product with { Inputs = P10 with { Quantity = 500 } }, new PartCatalog([]), Defaults);

        Assert.Equal(a.Values!.UnitPriceInclVat, b.Values!.UnitPriceInclVat);   // yalnızca bilgi etiketi değişir
        Assert.NotEqual(a.ProductUnitPriceInclVat, b.ProductUnitPriceInclVat);
    }

    [Fact]
    public void SatirEkle_AdetVeIskontoUrundenBaslar_Degistirilebilir()
    {
        var (workspace, _, product, _) = TestWorkspace.Create(Clock);
        var discount = new DiscountSetting(DiscountMode.Percent, 0.10m);
        workspace.UpdateProduct(product.Id, p => p with { Inputs = P10 with { Quantity = 25 }, Discount = discount });
        var inventory = new InventoryBook(new InMemoryStockStore(), new ImmediatePersistence());
        inventory.Load();
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        var quote = quotes.Create();

        using var editor = new QuoteEditorViewModel(quote.Id, quotes, workspace, new FakeDialogs());
        Assert.Equal(product.Id, editor.ProductToAdd!.Id);
        Assert.Equal(25m, editor.AddQuantity.Value);                               // ürünün hesap adedi

        editor.AddQuantity.Text = "7";                                              // kullanıcı değiştirir
        editor.AddLineCommand.Execute(null);

        var line = Assert.Single(quotes.Find(quote.Id)!.Lines);
        Assert.Equal((7, discount), (line.Quantity, line.Discount));
        Assert.Equal(0.10m, editor.Lines[0].Discount.Setting.Value);
        Assert.Null(editor.Lines[0].Warning);                                       // P10'da elle kargo yok
    }
}

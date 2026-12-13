using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.ViewModels;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Ürün ekranındaki "fiyatsız BOM satırı" uyarısından BOM'a geçiş.</summary>
public class BomNavigationTests
{
    [Fact]
    public void BomaGit_UrunuSecerVeYalnizcaFiyatsizSatirlariGosterir()
    {
        var (workspace, _, product, _) = TestWorkspace.Create();
        workspace.UpdateProduct(product.Id, p => p with
        {
            Bom = [.. p.Bom, new BomLine { Number = "2", Ref = "U1", Value = "MAX485", Footprint = "SOIC-8_3.9x4.9mm", QuantityPerBoard = 1 }],
        });
        var other = workspace.AddProduct("Diğer");

        var messenger = new WeakReferenceMessenger();
        Type? navigatedTo = null;
        var recipient = new object();
        messenger.Register<object, NavigateMessage>(recipient, (_, m) => navigatedTo = m.PageType);

        // Ayrı seçim nesneleri: BOM sayfası başka bir üründe dururken istek gelir.
        var bom = new BomPageViewModel(workspace, new ProductSelection(), new FakeDialogs(), new FakeFiles(null), messenger);
        bom.SelectedProduct = bom.Products.Single(p => p.Id == other.Id);
        var page = new ProductsPageViewModel(workspace, new ProductSelection(), new FakeDialogs(), messenger: messenger);
        page.SelectedProduct = page.Products.Single(p => p.Id == product.Id);
        Assert.Equal("1 BOM satırı fiyatsız, maliyet eksik olabilir.", page.Editor!.Warning);

        page.OpenBomCommand.Execute(null);

        Assert.Equal(typeof(BomPageViewModel), navigatedTo);
        Assert.Equal(product.Id, bom.SelectedProduct!.Id);
        Assert.True(bom.OnlyUnpriced);
        Assert.Equal("MAX485", Assert.Single(bom.VisibleLines).Value);
        Assert.Equal(2, bom.Lines.Count);                                          // filtre kaldırılınca hepsi görünür
        GC.KeepAlive(recipient);
    }
}

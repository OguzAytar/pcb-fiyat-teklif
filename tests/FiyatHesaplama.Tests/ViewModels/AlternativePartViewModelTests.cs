using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Alternatif parçalar: parça ekranı, BOM'da ürün onayı, teklifte teklife özel onay.</summary>
public class AlternativePartViewModelTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    private sealed record Env(Workspace Workspace, QuoteBook Quotes, InventoryBook Inventory, MaterialPlanner Planner,
        Core.Domain.Product Product, Part Royal, Part Samsung);

    /// <summary>Ürün BOM'u 2 × "10K|R_0805". ROYALOHM ana (0,50, stok 0), SAMSUNG alternatif (0,80, stok 100).</summary>
    private static Env Create()
    {
        var (workspace, _, product, royal) = TestWorkspace.Create(Clock);
        workspace.SavePart(royal with { Manufacturer = "ROYALOHM", Tolerance = "%5" });
        var samsung = new Part { Value = "10K", Package = "R_0805", Manufacturer = "SAMSUNG", Tolerance = "%1", UnitPrice = 0.8m };
        workspace.SavePart(samsung);                                   // yeni kayıt anayı ele geçirmez

        var stockStore = new InMemoryStockStore();
        stockStore.Saved.Add(StockMovement.Manual(Clock.GetLocalNow().DateTime, samsung.Id, StockMovementKind.Receipt, 100, null, "", ""));
        var inventory = new InventoryBook(stockStore, new ImmediatePersistence());
        inventory.Load();
        var quotes = new QuoteBook(new InMemoryQuoteStore(), new ImmediatePersistence(), workspace, inventory, Clock);
        quotes.Load();
        return new Env(workspace, quotes, inventory, new MaterialPlanner(workspace, quotes, inventory),
            workspace.FindProduct(product.Id)!, workspace.FindPart(royal.Id)!, workspace.FindPart(samsung.Id)!);
    }

    [Fact]
    public void Workspace_YeniMarkaAlternatifOlur_AnaYap_BaglaKaldir()
    {
        var env = Create();
        var ws = env.Workspace;
        Assert.False(env.Samsung.IsPrimary);
        Assert.Equal(env.Royal.Id, ws.Catalog.Find(env.Royal.Key)!.Id);
        Assert.Empty(ws.Catalog.DuplicateKeys);

        ws.SetPrimary(env.Samsung.Id);
        Assert.Equal(env.Samsung.Id, ws.Catalog.Find(env.Royal.Key)!.Id);
        Assert.False(ws.FindPart(env.Royal.Id)!.IsPrimary);
        Assert.Equal(0.8m * 2, ws.Price(env.Product).Bom.Summary.PricedTotal);    // maliyet artık SAMSUNG'dan

        var other = new Part { Value = "10K0", Package = "R_0805", UnitPrice = 0.4m };
        ws.SavePart(other);
        ws.LinkAlternatives(other.Id, env.Royal.Id);
        Assert.True(ws.Catalog.AreAlternatives(other.Id, env.Samsung.Id));      // geçişli
        ws.UnlinkAlternatives(env.Royal.Id, other.Id);                          // hangi tarafta saklandığı fark etmez
        Assert.False(ws.Catalog.AreAlternatives(other.Id, env.Royal.Id));

        ws.LinkAlternatives(other.Id, env.Royal.Id);
        ws.DeletePart(env.Royal.Id);
        Assert.Empty(ws.FindPart(other.Id)!.LinkedAlternativeIds);
    }

    [Fact]
    public void ParcaEkrani_MarkaAlternatifiEkle_PanelVeElleBag()
    {
        var env = Create();
        var page = new PartsPageViewModel(env.Workspace, new FakeDialogs(), new WeakReferenceMessenger());
        page.SelectedPart = page.AllParts.Single(p => p.Id == env.Royal.Id);
        Assert.Equal("Ana", page.SelectedPart.RoleText);
        Assert.Equal(1, page.SelectedPart.AlternativeCount);
        var row = Assert.Single(page.Alternatives.Rows);
        Assert.Equal((env.Samsung.Id, "Aynı değer", true), (row.Id, row.Relation, row.CanMakePrimary));

        page.AddBrandAlternativeCommand.Execute(null);
        var added = env.Workspace.Parts.Single(p => p.Id != env.Royal.Id && p.Id != env.Samsung.Id);
        Assert.Equal((env.Royal.Key, false), (added.Key, added.IsPrimary));
        Assert.Equal(added.Id, page.SelectedPart!.Id);
        Assert.True(page.Alternatives.IsSelectedAlternate);

        var max = new Part { Value = "MAX485", Package = "SOIC-8" };
        env.Workspace.SavePart(max);
        page.Alternatives.LinkCandidate = page.Alternatives.LinkCandidates.Single(c => c.Id == max.Id);
        page.Alternatives.LinkCommand.Execute(null);
        Assert.Contains(page.Alternatives.Rows, r => r.Id == max.Id && r.Relation == "Elle bağlı" && r.CanUnlink);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bom_BuUrundeKullan_OnaylaVeyaVazgec(bool confirm)
    {
        var env = Create();
        var page = new BomPageViewModel(env.Workspace, new ProductSelection(), new FakeDialogs(confirm), new FakeFiles(null),
            new WeakReferenceMessenger(), env.Planner);
        page.SelectedProduct = page.Products.Single(p => p.Id == env.Product.Id);
        page.SelectedLine = page.Lines[0];
        Assert.Equal(1, page.Lines[0].AlternativeCount);

        Assert.Equal([env.Royal.Id, env.Samsung.Id], page.LineChoices.Select(c => c.PartId));
        Assert.True(page.LineChoices[0].IsCurrent);
        Assert.Equal((0, 100), (page.LineChoices[0].Available, page.LineChoices[1].Available));

        page.UseChoiceCommand.Execute(page.LineChoices[1]);

        var line = env.Workspace.FindProduct(env.Product.Id)!.Bom[0];
        Assert.Equal(confirm ? env.Samsung.Id : null, line.SubstitutePartId);
        Assert.Equal(confirm, page.Lines[0].IsSubstitute);
        Assert.Equal(confirm ? 1.6m : 1.0m, env.Workspace.Price(env.Workspace.FindProduct(env.Product.Id)!).Bom.Summary.PricedTotal);
        if (!confirm) return;

        // Satırda not değişince onay korunur; değer değişince (başka parça) onay düşer.
        page.Lines[0].Note = "not";
        Assert.Equal(env.Samsung.Id, env.Workspace.FindProduct(env.Product.Id)!.Bom[0].SubstitutePartId);
        page.Lines[0].Value = "22k";
        Assert.Null(env.Workspace.FindProduct(env.Product.Id)!.Bom[0].SubstitutePartId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Teklif_OnayliTeklifteAlternatif_FiyatDegismez_RezervasyonTasinir(bool confirm)
    {
        var env = Create();
        var quote = env.Quotes.Create();
        env.Quotes.Update(quote.Id, q => q with { Lines = [new QuoteLine { ProductId = env.Product.Id, Quantity = 10 }] });
        env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Sent);
        quote = env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Approved);
        var totalBefore = env.Quotes.Price(quote).Totals.GrandTotalInclVat;
        Assert.Equal(20, env.Planner.StockStatus()[env.Royal.Id].Reserved);
        Assert.Contains(env.Royal.Id, env.Quotes.ProductionShortages(quote.Id).Select(l => l.Part.Id));

        using var editor = new QuoteEditorViewModel(quote.Id, env.Quotes, env.Workspace, new FakeDialogs(confirm), planner: env.Planner);
        editor.SelectedLine = editor.Lines[0];
        Assert.True(editor.CanSubstitute);
        var row = Assert.Single(editor.SubstitutionRows);
        Assert.Equal((20, true), (row.Needed, row.IsShort));                       // ROYALOHM stokta yok

        row.Selected = row.Choices.Single(c => c.PartId == env.Samsung.Id);

        var saved = env.Quotes.Find(quote.Id)!;
        Assert.Equal(confirm, saved.Lines[0].Substitutions.ContainsKey(env.Royal.Id));
        Assert.Equal(totalBefore, env.Quotes.Price(saved).Totals.GrandTotalInclVat);   // müşteri fiyatı değişmez
        if (!confirm)
        {
            Assert.Equal(env.Royal.Id, editor.SubstitutionRows[0].Selected!.PartId);   // seçim geri alındı
            return;
        }

        Assert.Equal(20, env.Planner.StockStatus()[env.Samsung.Id].Reserved);
        Assert.Equal(0, env.Planner.StockStatus()[env.Royal.Id].Reserved);
        Assert.Empty(env.Quotes.ProductionShortages(quote.Id));                     // alternatif stokta yeterli
        Assert.False(editor.SubstitutionRows[0].IsShort);
        Assert.StartsWith("Alternatiflerle birim maliyet +", editor.SubstitutionCostText);

        env.Quotes.ChangeStatus(quote.Id, QuoteStatus.Produced);
        Assert.Equal(80, env.Inventory.StockOf(env.Samsung.Id));                    // üretimde alternatiften düşer
        Assert.False(editor.CanSubstitute);
    }
}

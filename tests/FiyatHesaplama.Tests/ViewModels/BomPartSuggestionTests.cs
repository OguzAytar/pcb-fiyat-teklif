using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>BOM'da satır eklerken parça veritabanından seçim (Value hücresindeki öneriler).</summary>
public class BomPartSuggestionTests
{
    private static BomPageViewModel Page(Workspace workspace) =>
        new(workspace, new ProductSelection(), new FakeDialogs(), new FakeFiles(null), new WeakReferenceMessenger());

    [Fact]
    public void SatirEkle_YeniSatiriBildirir_OnerilerParcaVeritabanindanGelir()
    {
        var (workspace, _, _, _) = TestWorkspace.Create();
        workspace.SavePart(new Part { Value = "MAX485ED-HTC", Package = "SOIC-8_3.9x4.9mm", Manufacturer = "HTC", UnitPrice = 14.76m });
        var page = Page(workspace);
        BomLineViewModel? added = null;
        page.LineAdded += (_, line) => added = line;

        page.AddLineCommand.Execute(null);

        Assert.Same(page.SelectedLine, added);
        Assert.Equal(["10K", "MAX485ED-HTC"], page.PartSuggestions.Select(s => s.Value).Order());
        var max = page.PartSuggestions.Single(s => s.Value == "MAX485ED-HTC");
        Assert.Equal("14,76", max.PriceText);
        Assert.Equal("HTC", max.Detail);
    }

    [Fact]
    public void ParcaSecilince_ValueVeAyakIziDolar_SatirTamEslesir()
    {
        var (workspace, _, product, _) = TestWorkspace.Create();
        workspace.SavePart(new Part { Value = "100nF", Package = "C_0805", UnitPrice = 1.59m });
        var page = Page(workspace);
        page.AddLineCommand.Execute(null);
        var line = page.Lines.Last();

        line.UsePartCommand.Execute(page.PartSuggestions.Single(s => s.Value == "100nF"));

        Assert.Equal("100nF", line.Value);
        Assert.Equal("C_0805", line.Footprint);
        Assert.Equal(PartMatchType.Exact, line.Status);
        Assert.Equal("1,59", line.UnitPriceText);
        Assert.Equal("C_0805", workspace.FindProduct(product.Id)!.Bom.Last().Footprint);   // kaydedildi
    }

    /// <summary>Kılıfı üç parçalı kayıt (P10 | LED_Panel_320x160) seçilince satır "Yok" kalmaz, fiyatı dolar.</summary>
    [Fact]
    public void KilifiUcParcaliKayitSecilince_SatirEslesirVeFiyatDolar()
    {
        var (workspace, _, _, _) = TestWorkspace.Create();
        workspace.SavePart(new Part { Value = "P10", Package = "LED_Panel_320x160", UnitPrice = 309.95m });
        var page = Page(workspace);
        page.AddLineCommand.Execute(null);
        var line = page.Lines.Last();

        line.UsePartCommand.Execute(page.PartSuggestions.Single(s => s.Value == "P10"));

        Assert.Equal("LED_Panel_320x160", line.Footprint);
        Assert.Equal("LED_Panel_320x160", line.Package);
        Assert.Equal(PartMatchType.Exact, line.Status);
        Assert.Equal("309,95", line.UnitPriceText);
        Assert.Equal("309,95", line.LineTotalExclVatText);
        Assert.Null(page.Warning);
    }

    [Fact]
    public void KilifiUyanAyakIziKorunur()
    {
        var (workspace, _, _, _) = TestWorkspace.Create();
        var page = Page(workspace);
        var line = page.Lines.Single();   // 10k | R_0805_2012Metric
        line.Value = "";

        line.UsePartCommand.Execute(page.PartSuggestions.Single());

        Assert.Equal("10K", line.Value);
        Assert.Equal("R_0805_2012Metric", line.Footprint);
        Assert.Equal(PartMatchType.Exact, line.Status);
    }

    [Fact]
    public void AlternatifMarkaSecilince_SatirOnuOnayliAlternatifOlarakKullanir()
    {
        var (workspace, _, product, primary) = TestWorkspace.Create();
        var other = new Part { Value = "10K", Package = "R_0805", Manufacturer = "SAMSUNG", UnitPrice = 0.7m, IsPrimary = false };
        workspace.SavePart(other);
        var page = Page(workspace);
        page.AddLineCommand.Execute(null);
        var line = page.Lines.Last();

        var suggestion = page.PartSuggestions.Single(s => s.PartId == other.Id);
        Assert.False(suggestion.IsPrimary);
        Assert.Equal("alternatif", suggestion.RoleText);
        line.UsePartCommand.Execute(suggestion);

        Assert.True(line.IsSubstitute);
        Assert.Equal("0,70", line.UnitPriceText);
        Assert.Equal(other.Id, workspace.FindProduct(product.Id)!.Bom.Last().SubstitutePartId);

        line.UsePartCommand.Execute(page.PartSuggestions.Single(s => s.PartId == primary.Id));   // ana kayda dönüş
        Assert.False(line.IsSubstitute);
        Assert.Null(workspace.FindProduct(product.Id)!.Bom.Last().SubstitutePartId);
    }

    [Fact]
    public void ParcaDegisinceOneriListesiYenilenir()
    {
        var (workspace, _, _, part) = TestWorkspace.Create();
        var page = Page(workspace);
        Assert.Equal("0,50", page.PartSuggestions.Single().PriceText);

        workspace.SavePart(part with { UnitPrice = null });

        Assert.Equal("fiyatsız", page.PartSuggestions.Single().PriceText);
        Assert.False(page.PartSuggestions.Single().HasPrice);
    }

    [Fact]
    public void Suzme_ParcalarinHepsiAlanlardaAranir_TamVeBaslayanOnde()
    {
        PartSuggestion S(string value, string package, string manufacturer = "", bool primary = true) =>
            PartSuggestion.From(new Part { Value = value, Package = package, Manufacturer = manufacturer }, primary);
        var all = new[]
        {
            S("1100nF", "C_1206"), S("100nF", "C_0603"), S("100nF", "C_0805"), S("100nF", "C_0805", "Yageo", primary: false),
            S("10uF", "C_0805"), S("İŞLEMCİ", "QFN-32_5x5mm", "Microchip"),
        };

        Assert.Equal(["100nF|C_0603", "100nF|C_0805", "100nF|C_0805", "1100nF|C_1206"],
            PartSuggestion.Filter(all, "100n").Select(s => s.Value + "|" + s.Package));
        Assert.True(PartSuggestion.Filter(all, "100n")[1].IsPrimary);                      // aynı anahtarda ana kayıt önce
        Assert.Equal(["100nF|C_0805", "100nF|C_0805"], PartSuggestion.Filter(all, "100N 0805").Select(s => s.Value + "|" + s.Package));
        Assert.Equal("İŞLEMCİ", Assert.Single(PartSuggestion.Filter(all, "işlemci")).Value);   // Türkçe büyük/küçük harf
        Assert.Equal("İŞLEMCİ", Assert.Single(PartSuggestion.Filter(all, "microchip")).Value);
        Assert.Equal(6, PartSuggestion.Filter(all, "  ").Count);
        Assert.Equal(2, PartSuggestion.Filter(all, "", max: 2).Count);
    }
}

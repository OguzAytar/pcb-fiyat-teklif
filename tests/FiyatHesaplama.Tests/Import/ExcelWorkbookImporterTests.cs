using ClosedXML.Excel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Interop.Excel;
using Xunit.Abstractions;

namespace FiyatHesaplama.Tests.Import;

public sealed class ExcelWorkbookImporterTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-test-{Guid.NewGuid():N}.xlsx");

    public void Dispose() => File.Delete(_path);

    /// <summary>Excel'deki yapının küçük bir kopyası: 2 ürün, BOM sayfaları, parça sayfası.</summary>
    private void CreateMiniWorkbook()
    {
        using var wb = new XLWorkbook();

        var v = wb.AddWorksheet("Varsayımlar");
        v.Cell("A4").Value = "KDV oranı"; v.Cell("B4").Value = 0.2;
        v.Cell("A5").Value = "Marj yöntemi"; v.Cell("B5").Value = "Maliyet üzerinden";
        v.Cell("A6").Value = "Görünmeyen gider oranı"; v.Cell("B6").Value = 0.25;
        v.Cell("A7").Value = "USD/TRY kuru"; v.Cell("B7").Value = 51.097;
        v.Cell("A8").Value = "Özdisan ücretsiz kargo eşiği (TRY, KDV dahil)"; v.Cell("B8").Value = 1500;
        v.Cell("A9").Value = "Özdisan malzeme kargo ücreti (TRY / sipariş)"; v.Cell("B9").Value = 150;

        var bom = wb.AddWorksheet("Kart A");
        string[] bomHeader = ["Id", "Ref", "Tasarım (Value)", "Ayak izi", "Kartta adet", "Eşleşme", "Not"];
        for (var i = 0; i < bomHeader.Length; i++) bom.Cell(6, i + 1).Value = bomHeader[i];
        bom.Cell("A7").Value = 1; bom.Cell("B7").Value = "R1, R2"; bom.Cell("C7").Value = "10K";
        bom.Cell("D7").Value = "R_0805_2012Metric"; bom.Cell("E7").Value = 2; bom.Cell("G7").Value = "not 1";
        bom.Cell("A8").Value = 2; bom.Cell("B8").Value = "U1"; bom.Cell("C8").Value = "Yok";
        bom.Cell("D8").Value = "SOIC-8_3.9x4.9mm_P1.27mm"; bom.Cell("E8").Value = 1;
        bom.Cell("I10").Value = "Fiyatlanan toplam"; bom.Cell("L10").Value = 0.2;   // tablonun altındaki özet

        var parts = wb.AddWorksheet("Ürünler");
        string[] partHeader = ["Tasarım (Value)", "Kılıf", "Anahtar", "Özdisan ürün kodu", "Üretici",
            "Ürün açıklaması", "Birim fiyat TRY (KDV hariç)", "Eşleşme türü", "Kullanıldığı satır sayısı", "Not"];
        for (var i = 0; i < partHeader.Length; i++) parts.Cell(4, i + 1).Value = partHeader[i];
        parts.Cell("A5").Value = "10K"; parts.Cell("B5").Value = "R_0805"; parts.Cell("D5").Value = "OZ-10K";
        parts.Cell("G5").Value = 0.1; parts.Cell("H5").Value = "Tam";
        parts.Cell("A6").Value = "Fiyatsız"; parts.Cell("B6").Value = "X"; parts.Cell("H6").Value = "Yaklaşık";

        var m = wb.AddWorksheet("Maliyet Hesabı");
        m.Cell("A4").Value = "Kalem"; m.Cell("B4").Value = "Kart A"; m.Cell("C4").Value = "Kart B"; m.Cell("D4").Value = "Birim / açıklama";
        (string Label, double A, double B)[] inputs =
        [
            ("Kar marjı (siz belirleyin)", 0.8, 1.2), ("Sipariş adedi", 20, 10), ("PCB birim fiyatı (USD)", 2, 1.25),
            ("PCB sabit gider (stencil, kurulum)", 300, 300), ("PCB kargo + gümrük", 200, 200),
            ("Montaj / işçilik", 150, 100), ("Test / programlama", 50, 25),
            ("Eşleşmeyen malzemeler tahmini", 0, 200), ("Ambalaj + müşteriye kargo", 140, 160),
        ];
        for (var i = 0; i < inputs.Length; i++)
        {
            m.Cell(6 + i, 1).Value = inputs[i].Label; m.Cell(6 + i, 2).Value = inputs[i].A; m.Cell(6 + i, 3).Value = inputs[i].B;
        }
        m.Cell("A18").Value = "BOM malzeme maliyeti (Tam + Yaklaşık eşleşenler)"; m.Cell("B18").FormulaA1 = "='Kart A'!L10";
        m.Cell("A22").Value = "Malzeme kargosu";
        m.Cell("B22").Value = 150;                                     // elle
        m.Cell("C22").FormulaA1 = "=IF(1>=1500,0,150)";                // formül → elle değil
        m.Cell("A29").Value = "Montaj / işçilik"; m.Cell("B29").Value = 999;   // maliyet bölümü: okunmamalı

        wb.SaveAs(_path);
    }

    [Fact]
    public void MiniCalismaKitabi_IceAktarilir()
    {
        CreateMiniWorkbook();
        var result = new ClosedXmlWorkbookImporter().Import(_path);
        var data = result.Data;

        Assert.Equal(51.097m, data.Assumptions.UsdTry);
        Assert.Equal(2, data.Products.Count);

        var a = data.Products[0];
        Assert.Equal("Kart A", a.Name);
        Assert.Equal(0.8m, a.Inputs.Margin);
        Assert.Equal(150m, a.Inputs.AssemblyPerBoard);          // girdi satırı, maliyet bölümündeki 999 değil
        Assert.Equal(150m, a.Inputs.MaterialShippingManual);    // sabit sayı → elle
        Assert.Equal(2, a.Bom.Count);                           // özet satırı BOM'a girmedi
        Assert.Equal(("R1, R2", "10K", 2, "not 1"), (a.Bom[0].Ref, a.Bom[0].Value, a.Bom[0].QuantityPerBoard, a.Bom[0].Note));

        var b = data.Products[1];
        Assert.Null(b.Inputs.MaterialShippingManual);           // formül → hesaplanan
        Assert.Empty(b.Bom);
        Assert.Contains(result.Warnings, w => w.Contains("Kart B") && w.Contains("BOM"));

        Assert.Equal(2, data.Parts.Count);
        Assert.Equal(PartMatchType.Exact, data.Parts[0].MatchType);
        Assert.Null(data.Parts[1].UnitPrice);
    }

    [Fact]
    public void YanlisDosya_AnlasilirHata()
    {
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("Sayfa1"); wb.SaveAs(_path); }
        var ex = Assert.Throws<FiyatHesaplama.Core.Abstractions.WorkbookImportException>(
            () => new ClosedXmlWorkbookImporter().Import(_path));
        Assert.Contains("Varsayımlar", ex.Message);
    }

    /// <summary>
    /// Gerçek çalışma kitabıyla uçtan uca tutarlılık: içe aktarılan veriyle uygulamanın hesapladığı
    /// BOM toplamı, toplam maliyet ve KDV dahil fiyat, Excel'in kendi hesapladığı değerlerle aynı olmalı.
    /// Dosya yolu FIYAT_EXCEL ortam değişkeninden okunur; tanımlı değilse test hiçbir şey yapmadan geçer.
    /// </summary>
    [Fact]
    public void GercekCalismaKitabi_ExcelIleAyniSonuclar()
    {
        var path = Environment.GetEnvironmentVariable("FIYAT_EXCEL");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            output.WriteLine("FIYAT_EXCEL tanımlı değil; gerçek çalışma kitabı testi atlandı.");
            return;
        }

        var result = new ClosedXmlWorkbookImporter().Import(path);
        var catalog = new PartCatalog(result.Data.Parts);
        foreach (var w in result.Warnings) output.WriteLine("UYARI: " + w);

        foreach (var product in result.Data.Products)
        {
            var excel = result.ExcelValues.Single(e => e.ProductName == product.Name);
            var app = ProductPricingService.Price(product, catalog, result.Data.Assumptions);
            output.WriteLine($"{product.Name}: BOM {app.Bom.Summary.PricedTotal} / Excel {excel.BomPricedTotal}; " +
                             $"maliyet {app.Cost?.TotalCost} / {excel.TotalCost}; KDV dahil {app.Cost?.PriceInclVat} / {excel.PriceInclVat}");

            Assert.Equal(R6(excel.BomPricedTotal), R6(app.Bom.Summary.PricedTotal));
            Assert.Equal(R6(excel.TotalCost), R6(app.Cost!.TotalCost));
            Assert.Equal(R6(excel.PriceInclVat), R6(app.Cost.PriceInclVat));
        }

        // Excel double ile hesaplar (15 anlamlı basamak); 6 ondalıkta karşılaştırmak bu gürültüyü eler.
        static decimal? R6(decimal? v) => v is null ? null : Math.Round(v.Value, 6, MidpointRounding.AwayFromZero);
    }
}

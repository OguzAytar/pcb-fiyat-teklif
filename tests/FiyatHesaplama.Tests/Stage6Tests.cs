using ClosedXML.Excel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.Core.Reports;
using FiyatHesaplama.Interop.Excel;
using FiyatHesaplama.Interop.Pdf;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>Aşama 6: müşteri belgesi (bölüm 11), kademeli fiyat (bölüm 15), PDF ve iç kullanım Excel'leri.</summary>
public sealed class Stage6Tests : IDisposable
{
    private static readonly Product P10Product = WithBom("P10 Max485 Entegre", P10, "P10BOM");
    private static readonly Product YukleyiciProduct = WithBom("YÜKLEYİCİ V0.2", Yukleyici, "YUKBOM");

    private static readonly PartCatalog Catalog = new([
        new Part { Value = "P10BOM", Package = "PKG_A", UnitPrice = P10Bom },
        new Part { Value = "YUKBOM", Package = "PKG_A", UnitPrice = YukleyiciBom },
    ]);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fiyat-s6-{Guid.NewGuid():N}");

    public Stage6Tests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Product WithBom(string name, ProductInputs inputs, string value) => new()
    {
        Inputs = inputs with { Name = name },
        Bom = [new BomLine { Ref = "U1", Value = value, Footprint = "PKG_A_1", QuantityPerBoard = 1 }],
    };

    private static Product? Find(Guid id) => new[] { P10Product, YukleyiciProduct }.FirstOrDefault(p => p.Id == id);

    /// <summary>Bölüm 11 örneği; P10 satırında "Kademeli fiyat ekle" işaretli.</summary>
    private static Quote ExampleQuote() => new()
    {
        Number = "TKL-2026-0001",
        Customer = "Örnek Şirketi A.Ş.",
        Date = new DateOnly(2026, 12, 13),
        ValidUntil = new DateOnly(2026, 12, 27),
        Lines =
        [
            new QuoteLine
            {
                ProductId = P10Product.Id, Quantity = 5, Discount = new DiscountSetting(DiscountMode.Percent, 0.10m),
                IncludeTierTable = true, Note = "Kutulu",
            },
            new QuoteLine { ProductId = YukleyiciProduct.Id, Quantity = 10 },
        ],
        BasketDiscount = new DiscountSetting(DiscountMode.TargetPrice, 45000m),
    };

    private static QuotePricing Price(Quote quote, Assumptions? a = null) =>
        QuotePricingService.Price(quote, Find, Catalog, a ?? Defaults);

    // ------------------------------------------------------------ müşteri belgesi

    [Fact]
    public void Belge_Bolum11OrnegiyleAyniToplamlar()
    {
        var doc = QuoteDocument.FromQuote(Price(ExampleQuote()));

        Assert.Equal("TKL-2026-0001", doc.Number);
        Assert.Equal(2, doc.Lines.Count);
        var p10 = doc.Lines[0];
        Assert.Equal(("P10 Max485 Entegre", 5, "Kutulu"), (p10.ProductName, p10.Quantity, p10.Note));
        Assert.Equal(3494.86m, R2(p10.UnitPriceInclVat));
        Assert.Equal(0.10m, R2(p10.DiscountPercent));
        Assert.Equal(15726.85m, R2(p10.LineTotalInclVat));
        Assert.False(doc.Lines[1].HasDiscount);

        Assert.Equal(46206.08m, R2(doc.SubtotalInclVat));
        Assert.Equal(1206.08m, R2(doc.BasketDiscountAmount));
        Assert.Equal(45000.00m, R2(doc.GrandTotalInclVat));
        Assert.Equal(37500.00m, R2(doc.GrandTotalExclVat));
        Assert.Equal(7500.00m, R2(doc.Vat));
    }

    [Fact]
    public void Belge_MaliyetVeKarAlaniTasimaz()
    {
        string[] forbidden = ["Cost", "Profit", "Margin", "Maliyet"];
        var properties = typeof(QuoteDocument).GetProperties().Concat(typeof(QuoteDocumentLine).GetProperties())
            .Select(p => p.Name);

        Assert.DoesNotContain(properties, name => forbidden.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Belge_HesaplanamayanSatirVarsaOlusturulmaz()
    {
        var quote = ExampleQuote() with { Lines = [.. ExampleQuote().Lines, new QuoteLine { ProductId = Guid.NewGuid() }] };

        var ex = Assert.Throws<InvalidOperationException>(() => QuoteDocument.FromQuote(Price(quote)));
        Assert.Contains("Ürün bulunamadı", ex.Message);
    }

    [Fact]
    public void FiyatOzeti_HerUrunKendiAdediVeIskontosuyla()
    {
        var discounted = P10Product with { Discount = new DiscountSetting(DiscountMode.Percent, 0.10m) };
        var pricings = new[] { discounted, YukleyiciProduct }.Select(p => ProductPricingService.Price(p, Catalog, Defaults)).ToList();

        var doc = QuoteDocument.FromProducts(pricings, Defaults, new DateOnly(2026, 12, 13));

        Assert.Equal("FİYAT ÖZETİ", doc.Title);
        Assert.Equal(20, doc.Lines[0].Quantity);                                  // ürünün kendi adedi
        Assert.Equal(3292.36m, R2(doc.Lines[0].UnitPriceInclVat));                 // bölüm 8: P10 KDV dahil
        Assert.Equal(R2(3292.36m * 0.9m), R2(doc.Lines[0].DiscountedUnitPrice));
        Assert.Equal(doc.Lines.Sum(l => l.LineTotalInclVat), doc.GrandTotalInclVat);
        Assert.False(doc.HasBasketDiscount);
    }

    // ------------------------------------------------------------ kademeli fiyat (bölüm 15)

    [Fact]
    public void KademeliFiyat_YalnizcaIsaretliSatirda_Bolum15Degerleri()
    {
        var pricing = Price(ExampleQuote());

        Assert.Empty(pricing.Lines[1].Tiers);
        var tiers = pricing.Lines[0].Tiers;
        Assert.Equal([5, 10, 20, 50, 100], tiers.Select(t => t.Quantity));
        Assert.Equal([3494.86m, 3359.86m, 3292.36m, 3251.86m, 3238.36m], tiers.Select(t => R2(t.UnitPriceInclVat)));

        // Satır adedi kademelerde yoksa o da eklenir; toplam her zaman satırın gerçek adediyle.
        var odd = ExampleQuote() with { Lines = [ExampleQuote().Lines[0] with { Quantity = 7 }] };
        Assert.Contains(7, Price(odd).Lines[0].Tiers.Select(t => t.Quantity));
    }

    [Fact]
    public void KademeliFiyat_GonderilinceDonar()
    {
        var draft = ExampleQuote();
        var sent = draft with
        {
            Status = QuoteStatus.Sent,
            Snapshot = QuotePricingService.TakeSnapshot(draft, Find, Catalog, Defaults, DateTime.Now),
        };

        var later = QuotePricingService.Price(sent, _ => null, new PartCatalog([]), Defaults with { UsdTry = 70m });
        Assert.Equal(3494.86m, R2(later.Lines[0].Tiers[0].UnitPriceInclVat));
        Assert.Empty(later.Lines[1].Tiers);
    }

    // ------------------------------------------------------------ PDF

    [Fact]
    public void Pdf_GecerliDosyaUretir()
    {
        var company = new CompanyProfile("OPCE Otomasyon", "Örnek Mah. 1\nİstanbul", "0212 000 00 00", "Kadıköy VD 123", "Ödeme: peşin");
        var writer = new QuestPdfQuoteWriter();

        var bytes = writer.Render(QuoteDocument.FromQuote(Price(ExampleQuote())), company);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));

        var path = Path.Combine(_folder, "teklif.pdf");
        writer.Write(QuoteDocument.FromProducts(
            [ProductPricingService.Price(P10Product, Catalog, Defaults)], Defaults, new DateOnly(2026, 12, 13)), CompanyProfile.Empty, path);
        Assert.True(new FileInfo(path).Length > 1000);
    }

    [Fact]
    public void Pdf_CokKademeVeUzunMetinTasmaz()
    {
        IReadOnlyList<TierPrice> tiers = [.. Enumerable.Range(1, 14).Select(i => new TierPrice(i * 1000, 123456.78m))];
        var line = new QuoteDocumentLine(1, new string('Ş', 200), 99999, 1234567.89m, 0.5m, 617283.95m, 61727777777.77m,
            string.Join(" ", Enumerable.Repeat("uzun not", 80)), tiers);
        var doc = new QuoteDocument("TEKLİF", "TKL-2026-9999", new string('Ğ', 120), new DateOnly(2026, 12, 13), null, "",
            [.. Enumerable.Repeat(line, 40)], 1m, 0m, 0m, 1m, 0.2m, 0m, 1m);

        var bytes = new QuestPdfQuoteWriter().Render(doc, CompanyProfile.Empty);   // birden çok sayfa, istisna yok
        Assert.True(bytes.Length > 0);
    }

    // ------------------------------------------------------------ Excel (iç kullanım)

    [Fact]
    public void TeklifExceli_MaliyetVeKarIcerir()
    {
        var path = Path.Combine(_folder, "teklif.xlsx");
        new ClosedXmlReportWriter().WriteQuote(Price(ExampleQuote()), path);

        using var wb = new XLWorkbook(path);
        var sheet = wb.Worksheet("Teklif");
        var header = sheet.RowsUsed().First(r => r.Cell(2).GetString() == "Ürün");
        var p10 = header.RowBelow();
        Assert.Equal("P10 Max485 Entegre", p10.Cell(2).GetString());
        Assert.Equal(1617.99m, R2((decimal)p10.Cell(4).GetDouble()));               // birim maliyet
        Assert.Equal("Evet", p10.Cell(14).GetString());                            // kademeli fiyat

        decimal Total(string label) =>
            (decimal)sheet.RowsUsed().First(r => r.Cell(9).GetString() == label).Cell(10).GetDouble();
        Assert.Equal(45000.00m, R2(Total("Genel toplam (KDV dahil)")));
        Assert.Equal(19635.11m, R2(Total("Toplam maliyet")));
        Assert.Equal(17864.89m, R2(Total("Sepet kârı")));
    }

    [Fact]
    public void UrunRaporu_KarsilastirmaVeBomSayfalari()
    {
        var pricings = new[] { P10Product, YukleyiciProduct }.Select(p => ProductPricingService.Price(p, Catalog, Defaults)).ToList();
        var report = new ProductReport(new DateTime(2026, 12, 13, 10, 0, 0), Defaults, ["P10", "YÜK"],
            [new ReportRow("Satış fiyatı", "Satış KDV dahil", "TRY/kart", [3292.36m, 2965.42m], null, ReportFormat.Money, true)],
            pricings.Select(ReportBom.From).ToList());
        var path = Path.Combine(_folder, "rapor.xlsx");

        new ClosedXmlReportWriter().WriteProducts(report, path);

        using var wb = new XLWorkbook(path);
        Assert.Equal(["Karşılaştırma", "BOM P10 Max485 Entegre", "BOM YÜKLEYİCİ V0.2"], wb.Worksheets.Select(s => s.Name));
        var row = wb.Worksheet(1).RowsUsed().First(r => r.Cell(1).GetString() == "Satış KDV dahil");
        Assert.Equal(3292.36, row.Cell(3).GetDouble(), 2);
        Assert.Equal("Tam", wb.Worksheet(2).Cell(4, 6).GetString());
    }

    [Theory]
    [InlineData("BOM Kart: Okuyucu [V3]", "BOM Kart- Okuyucu -V3-")]
    [InlineData("BOM Çok uzun bir ürün adı ki otuz bir karakteri aşar", "BOM Çok uzun bir ürün adı ki ot")]
    public void SayfaAdi_ExcelKurallarina_Uyar(string wanted, string expected)
    {
        Assert.Equal(expected, ClosedXmlReportWriter.SheetName(wanted, new HashSet<string>()));
    }

    [Fact]
    public void SayfaAdi_AyniAdlarNumaralanir()
    {
        var used = new HashSet<string>();
        Assert.Equal("BOM A", ClosedXmlReportWriter.SheetName("BOM A", used));
        Assert.Equal("BOM A (2)", ClosedXmlReportWriter.SheetName("BOM A", used));
    }
}

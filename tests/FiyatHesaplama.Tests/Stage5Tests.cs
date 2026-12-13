using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Rates;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>Bölüm 15: adet–fiyat tablosu.</summary>
public class QuantityPriceTableTests
{
    /// <summary>P10, bölüm 8 girdileri; BOM tek satır olarak P10 BOM_malzeme değerinde (kademeli parça fiyatı yok).</summary>
    private static (Product Product, PartCatalog Catalog) P10Product()
    {
        var part = new Part { Value = "P10-BOM", Package = "X_1", UnitPrice = P10Bom };
        var product = new Product
        {
            Inputs = P10,
            Bom = [new BomLine { Ref = "U1", Value = "P10-BOM", Footprint = "X_1", QuantityPerBoard = 1 }],
        };
        return (product, new PartCatalog([part]));
    }

    [Theory]
    [InlineData(5, 1617.99, 3494.86)]
    [InlineData(10, 1555.49, 3359.86)]
    [InlineData(20, 1524.24, 3292.36)]
    [InlineData(50, 1505.49, 3251.86)]
    [InlineData(100, 1499.24, 3238.36)]
    public void Bolum15_P10Dogrulama(int quantity, decimal unitCost, decimal priceInclVat)
    {
        var (product, catalog) = P10Product();
        var row = Assert.Single(QuantityPriceTable.Build(product, catalog, Defaults, [quantity]));

        Assert.Equal(unitCost, R2(row.UnitCost));
        Assert.Equal(priceInclVat, R2(row.PriceInclVat));
    }

    [Fact]
    public void KendiAdediIsaretlenir_FarkKendiFiyatinaGore()
    {
        var (product, catalog) = P10Product();          // P10 kendi adedi 20
        var rows = QuantityPriceTable.Build(product, catalog, Defaults, [100, 5, 20, 20]);

        Assert.Equal([5, 20, 100], rows.Select(r => r.Quantity));   // sıralı, tekrarsız
        var own = rows.Single(r => r.IsOwnQuantity);
        Assert.Equal(20, own.Quantity);
        Assert.Equal(0m, own.DifferenceFromOwn);
        Assert.True(rows[0].DifferenceFromOwn > 0);                 // 5 adet daha pahalı
        Assert.True(rows[2].DifferenceFromOwn < 0);                 // 100 adet daha ucuz
    }

    [Fact]
    public void Kademeler_MetindenOkunur_DegerEsitligi()
    {
        Assert.True(QuantityTiers.TryParse("100; 5, 10 10", out var tiers, out _));
        Assert.Equal([5, 10, 100], tiers.Values);
        Assert.Equal("5; 10; 100", tiers.ToString());
        Assert.Equal(new QuantityTiers([100, 10, 5]), tiers);
        Assert.Equal(Assumptions.Default, Assumptions.Default with { QuantityTiers = new QuantityTiers([5, 10, 20, 50, 100]) });

        Assert.False(QuantityTiers.TryParse("5; abc", out _, out var error));
        Assert.Contains("abc", error);
        Assert.False(QuantityTiers.TryParse("  ", out _, out _));
    }
}

/// <summary>Bölüm 18: kur ve fiyat yaşı.</summary>
public class RateAndPriceAgeTests
{
    private const string TcmbSample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Tarih_Date Tarih="12.12.2026" Date="12/12/2026" Bulten_No="2026/235">
          <Currency CrossOrder="0" Kod="USD" CurrencyCode="USD">
            <Unit>1</Unit><Isim>ABD DOLARI</Isim><CurrencyName>US DOLLAR</CurrencyName>
            <ForexBuying>52.1234</ForexBuying><ForexSelling>52.2173</ForexSelling>
            <BanknoteBuying>52.0869</BanknoteBuying><BanknoteSelling>52.2956</BanknoteSelling>
          </Currency>
          <Currency CrossOrder="1" Kod="JPY" CurrencyCode="JPY"><Unit>100</Unit><ForexSelling>33.5</ForexSelling></Currency>
        </Tarih_Date>
        """;

    [Fact]
    public void Tcmb_UsdSecilenKurTuruyleOkunur()
    {
        var selling = TcmbRateParser.ParseUsd(TcmbSample, ExchangeRateKind.ForexSelling);
        Assert.Equal(new DateOnly(2026, 12, 12), selling.Date);
        Assert.Equal(52.2173m, selling.Rate);
        Assert.Equal(52.1234m, TcmbRateParser.ParseUsd(TcmbSample, ExchangeRateKind.ForexBuying).Rate);
    }

    [Fact]
    public void Tcmb_BirimeBolunur_VeBozukDosyaAnlasilirHataVerir()
    {
        var hundred = TcmbSample.Replace("<Unit>1</Unit>", "<Unit>100</Unit>");
        Assert.Equal(0.522173m, TcmbRateParser.ParseUsd(hundred, ExchangeRateKind.ForexSelling).Rate);

        Assert.Throws<ExchangeRateException>(() => TcmbRateParser.ParseUsd("<html>bakım</html", ExchangeRateKind.ForexSelling));
        var noUsd = TcmbSample.Replace("Kod=\"USD\"", "Kod=\"EUR\"");
        Assert.Contains("USD", Assert.Throws<ExchangeRateException>(() => TcmbRateParser.ParseUsd(noUsd, ExchangeRateKind.ForexSelling)).Message);
    }

    [Fact]
    public void KurYasi_EsikVeBilinmeyenTarih()
    {
        var today = new DateOnly(2026, 12, 13);
        Assert.False(ExchangeRates.IsStale(new DateOnly(2026, 12, 10), today, 3));   // 3 gün: sınırda değil
        Assert.True(ExchangeRates.IsStale(new DateOnly(2026, 12, 9), today, 3));
        Assert.True(ExchangeRates.IsStale(null, today, 3));
    }

    [Fact]
    public void KurEtkisi_KurArtinciFiyatArtar()
    {
        var product = new Product { Inputs = P10 };
        var row = Assert.Single(RateImpact.Compute([product], new PartCatalog([]), Defaults, Defaults.UsdTry * 1.1m));
        Assert.True(row.Difference > 0);   // PCB fiyatı USD: kur artınca maliyet ve fiyat artar
    }

    [Fact]
    public void FiyatTarihi_YalnizcaFiyatDegisinceYenilenir()
    {
        var today = new DateOnly(2026, 12, 13);
        var old = new Part { Value = "10K", UnitPrice = 0.5m, PriceDate = new DateOnly(2026, 1, 1) };

        Assert.Equal(old.PriceDate, PriceAge.Stamp(old with { Note = "not" }, old, today).PriceDate);       // fiyat aynı
        Assert.Equal(today, PriceAge.Stamp(old with { UnitPrice = 0.6m }, old, today).PriceDate);          // fiyat değişti
        Assert.Equal(today, PriceAge.Stamp(old with { PriceBreaks = [new PriceBreak(10, 0.4m)] }, old, today).PriceDate);
        Assert.Equal(today, PriceAge.Stamp(new Part { Value = "X", UnitPrice = 1m }, null, today).PriceDate);   // yeni parça
        Assert.Null(PriceAge.Stamp(old with { UnitPrice = null }, old, today).PriceDate);                   // fiyatsız
        Assert.Equal(today, PriceAge.Stamp(old with { PriceDate = null }, old with { PriceDate = null }, today).PriceDate);
    }

    [Fact]
    public void EskiFiyatliParcalar_UrunBomundanBulunur()
    {
        var today = new DateOnly(2026, 12, 13);
        var stale = new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m, PriceDate = today.AddDays(-61) };
        var fresh = new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.5m, PriceDate = today.AddDays(-60) };
        var unknown = new Part { Value = "2K", Package = "R_0805", UnitPrice = 0.5m };
        var product = new Product
        {
            Bom =
            [
                new BomLine { Ref = "R1", Value = "10k", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
                new BomLine { Ref = "R2", Value = "10K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
                new BomLine { Ref = "R3", Value = "1K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
                new BomLine { Ref = "R4", Value = "2K", Footprint = "R_0805_2012Metric", QuantityPerBoard = 1 },
            ],
        };

        var result = PriceAge.StaleParts(product, new PartCatalog([stale, fresh, unknown]), today, 60);
        Assert.Equal(stale.Id, Assert.Single(result).Id);   // aynı parça iki satırda: bir kez
    }

    [Fact]
    public void IceAktarma_UygulamaAyarlariniVeKurTarihiniKorur()
    {
        var today = new DateOnly(2026, 12, 13);
        var existing = new WorkspaceData(Defaults with
        {
            MinimumMarginWarning = 0.30m,
            ShowQuantityTable = true,
            BackupKeepCount = 10,
            PriceAgeWarningDays = 90,
            UsdTryDate = new DateOnly(2026, 12, 1),
        }, [], []);
        var excel = new WorkspaceData(Defaults with { VatRate = 0.10m }, [], []);   // kur aynı

        var merged = WorkspaceMerge.PreserveIdentities(existing, excel, new HashSet<Guid>(), today).Assumptions;
        Assert.Equal(0.10m, merged.VatRate);
        Assert.Equal(0.30m, merged.MinimumMarginWarning);
        Assert.True(merged.ShowQuantityTable);
        Assert.Equal(10, merged.BackupKeepCount);
        Assert.Equal(90, merged.PriceAgeWarningDays);
        Assert.Equal(new DateOnly(2026, 12, 1), merged.UsdTryDate);

        var newRate = new WorkspaceData(Defaults with { UsdTry = 55m }, [], []);
        Assert.Equal(today, WorkspaceMerge.PreserveIdentities(existing, newRate, new HashSet<Guid>(), today).Assumptions.UsdTryDate);
    }
}

/// <summary>Bölüm 19: BOM revizyon karşılaştırması.</summary>
public class BomComparisonTests
{
    private static BomLine Line(string refs, string value, string footprint, int qty, string note = "") =>
        new() { Ref = refs, Value = value, Footprint = footprint, QuantityPerBoard = qty, Note = note };

    private static readonly PartCatalog Catalog = new(
    [
        new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.10m },
        new Part { Value = "100nF", Package = "C_0805", UnitPrice = 0.20m },
        new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.10m },
    ]);

    [Fact]
    public void RefBazindaKarsilastirma()
    {
        IReadOnlyList<BomLine> oldBom =
        [
            Line("R1, R2, R3", "10K", "R_0805_2012Metric", 3),
            Line("C1", "100nF", "C_0805_2012Metric", 1),
            Line("J1", "Conn", "Conn_01x02", 1),
        ];
        IReadOnlyList<BomLine> newBom =
        [
            Line("R1, R2", "10K", "R_0805_2012Metric", 2),        // R3 çıktı
            Line("R3", "1K", "R_0805_2012Metric", 1),             // R3 yeniden eklendi ama değeri değişti
            Line("C1", "100nF", "C_0805_2012Metric", 2),          // adet değişti
            Line("C2", "100nF", "C_0603_1608Metric", 1),          // yeni ve fiyatsız (kılıf farklı)
            Line("J1", "Conn", "Conn_01x02", 1),
        ];

        var r = BomComparer.Compare(oldBom, newBom, Catalog, 20, 0.20m);

        Assert.Equal(BomChangeKind.Changed, r.Rows.Single(x => x.Ref == "R3").Kind);
        Assert.Equal("10K", r.Rows.Single(x => x.Ref == "R3").Old!.Value);
        Assert.Equal(BomChangeKind.QuantityChanged, r.Rows.Single(x => x.Ref == "C1").Kind);
        Assert.Equal(BomChangeKind.Added, r.Rows.Single(x => x.Ref == "C2").Kind);
        Assert.Equal(3, r.UnchangedCount);                          // R1, R2, J1
        Assert.Equal(1, r.NewUnpricedCount);                        // C2 (J1 iki BOM'da da fiyatsız: yeni değil)
        Assert.Equal(0.50m, r.OldMaterialPerBoard);                 // 3 × 0,10 + 0,20
        Assert.Equal(0.70m, r.NewMaterialPerBoard);                 // 2 × 0,10 + 0,10 + 2 × 0,20
        Assert.Equal(0.20m, r.Difference);
        Assert.Equal([BomChangeKind.Added, BomChangeKind.Changed, BomChangeKind.QuantityChanged], r.Rows.Select(x => x.Kind));
    }

    [Fact]
    public void CikanSatir_VeRefsizSatirAnahtarlaTaninir()
    {
        var r = BomComparer.Compare(
            [Line("R1", "10K", "R_0805_2012Metric", 1), Line("", "Vida", "M3", 4)],
            [Line("", "Vida", "M3", 6)],
            Catalog, 1, 0.20m);

        Assert.Equal(BomChangeKind.Removed, r.Rows.Single(x => x.Ref == "R1").Kind);
        Assert.Equal(BomChangeKind.QuantityChanged, r.Rows.Single(x => x.Ref.Contains("Vida")).Kind);
    }

    [Fact]
    public void NotlarAnahtarDegismeyenSatirlardaKorunur()
    {
        var updated = BomComparer.CarryNotes(
            [Line("R1", "10K", "R_0805_2012Metric", 1, "Yerine 1206 olabilir"), Line("C1", "100nF", "C_0805_2012Metric", 1, "eski not")],
            [Line("R1, R5", "10k", "R_0805_2012Metric", 2), Line("C1", "100nF", "C_0603_1608Metric", 1), Line("D1", "LED", "LED_0805", 1, "KiCad notu")]);

        Assert.Equal("Yerine 1206 olabilir", updated[0].Note);   // anahtar aynı (büyük/küçük harf duyarsız)
        Assert.Equal("", updated[1].Note);                        // kılıf değişti: anahtar farklı
        Assert.Equal("KiCad notu", updated[2].Note);
    }

    [Theory]
    [InlineData("V03", "V04")]
    [InlineData("V09", "V10")]
    [InlineData("rev9", "rev10")]
    [InlineData("A", "A2")]
    [InlineData("", "V01")]
    public void SonrakiRevizyonAdi(string current, string expected) => Assert.Equal(expected, RevisionName.Next(current));

    [Fact]
    public void YeniRevizyon_AyriUrun_AdiGuncellenir()
    {
        var product = new Product { Revision = "V03", Inputs = P10 with { Name = "Kart Okuyucu V03" }, Bom = [Line("R1", "10K", "R_0805", 1)] };
        var copy = product.NewRevision("V04", [Line("R1", "1K", "R_0805", 1)], sortOrder: 5);

        Assert.NotEqual(product.Id, copy.Id);
        Assert.Equal("Kart Okuyucu V04", copy.Name);
        Assert.Equal("V04", copy.Revision);
        Assert.Equal("1K", Assert.Single(copy.Bom).Value);
        Assert.Equal(product.Inputs with { Name = copy.Name }, copy.Inputs);

        var unnamed = (product with { Inputs = P10 with { Name = "Kart" } }).NewRevision("V04", [], 6);
        Assert.Equal("Kart V04", unnamed.Name);
    }
}

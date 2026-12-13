using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Quotes;
using static FiyatHesaplama.Tests.ReferenceData;

namespace FiyatHesaplama.Tests;

/// <summary>prompt.md bölüm 12–14: stok, MOQ/paket, malzeme ihtiyacı ve rezervasyon.</summary>
public class InventoryTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 10, 0, 0);

    // Bölüm 14 örnek parçaları
    private static readonly Part A = new() { Value = "A", Package = "R_0603", UnitPrice = 0.12m, OrderMultiple = 100, OzdisanCode = "OZ-A" };
    private static readonly Part B = new() { Value = "B", Package = "SOIC_8", UnitPrice = 45.50m, MinimumOrderQuantity = 5, OrderMultiple = 5, OzdisanCode = "OZ-B" };
    private static readonly Part C = new() { Value = "C", Package = "C_0805", UnitPrice = 2.40m, OzdisanCode = "OZ-C" };
    private static readonly Part D = new() { Value = "D", Package = "D_SMA", UnitPrice = 3.00m, OzdisanCode = "OZ-D" };
    private static readonly Part E = new() { Value = "E", Package = "SOT_23", UnitPrice = 8.00m, MinimumOrderQuantity = 10, OrderMultiple = 4 };
    private static readonly PartCatalog Catalog = new([A, B, C, D, E]);

    private static BomLine Line(Part part, int perBoard, string reference = "X1") =>
        new() { Ref = reference, Value = part.Value, Footprint = part.Package + "_x", QuantityPerBoard = perBoard };

    /// <summary>1 kart için brüt: A 60, B 12, C 8, D 10, E 3 (+ bir eşleşmeyen satır).</summary>
    private static readonly Product Board = new()
    {
        Inputs = P10 with { Name = "Örnek kart" },
        Bom = [Line(A, 60), Line(B, 12), Line(C, 8), Line(D, 10), Line(E, 3),
               new BomLine { Ref = "J1", Value = "KONNEKTÖR", Footprint = "Conn_01x02", QuantityPerBoard = 1 }],
    };

    /// <summary>C'nin 15 adedini rezerve eden onaylı teklif T2 (C × 15 adet karta 1).</summary>
    private static readonly Product CBoard = new() { Inputs = P10 with { Name = "C kartı" }, Bom = [Line(C, 1)] };

    private static readonly Quote T2 = new()
    {
        Number = "TKL-2026-0002",
        Status = QuoteStatus.Approved,
        Lines = [new QuoteLine { ProductId = CBoard.Id, Quantity = 15 }],
    };

    private static Product? Find(Guid id) => new[] { Board, CBoard }.FirstOrDefault(p => p.Id == id);

    private static readonly IReadOnlyDictionary<Guid, int> Stock = new Dictionary<Guid, int>
    {
        [A.Id] = 30,
        [C.Id] = 20,
        [D.Id] = 50,
    };

    private static RequirementResult Example(params Demand[] extra)
    {
        var reservations = MaterialRequirementService.Reservations([T2], Find, Catalog);
        return MaterialRequirementService.Calculate([new Demand(Board, 1), .. extra], Catalog, Stock, reservations, Defaults);
    }

    private static RequirementLine Row(RequirementResult r, Part p) => r.Lines.Single(l => l.Part.Id == p.Id);

    [Theory]
    [InlineData("A", 60, 30, 0, 30, 100, 70, 12.00)]
    [InlineData("B", 12, 0, 0, 12, 15, 3, 682.50)]
    [InlineData("C", 8, 20, 15, 3, 3, 0, 7.20)]
    [InlineData("D", 10, 50, 0, 0, 0, 0, 0.00)]
    [InlineData("E", 3, 0, 0, 3, 12, 9, 96.00)]
    public void Bolum14Ornegi_Satirlar(string value, int gross, int stock, int reserved, int net, int toBuy, int excess, double amount)
    {
        var row = Example().Lines.Single(l => l.Part.Value == value);
        Assert.Equal(gross, row.Gross);
        Assert.Equal(stock, row.Stock);
        Assert.Equal(reserved, row.Reserved);
        Assert.Equal(net, row.Net);
        Assert.Equal(toBuy, row.ToBuy);
        Assert.Equal(excess, row.Excess);
        Assert.Equal((decimal)amount, R2(row.Amount));
    }

    [Fact]
    public void Bolum14Ornegi_Toplamlar()
    {
        var r = Example();
        Assert.Equal(797.70m, R2(r.TotalExclVat));
        Assert.Equal(957.24m, R2(r.TotalInclVat));
        Assert.Equal(150m, r.ShippingInfo);                  // 957,24 < 1.500 eşik
        Assert.Equal(216.90m, R2(r.ExcessAmount));           // A 8,40 + B 136,50 + E 72,00
        Assert.True(Row(r, D).CoveredByStock);
    }

    [Fact]
    public void EslesmeyenSatirlar_AyriListelenir()
    {
        var unmatched = Assert.Single(Example().Unmatched);
        Assert.Equal("J1", unmatched.Ref);
        Assert.Equal("Örnek kart", unmatched.ProductName);
    }

    [Fact]
    public void Rezervasyon_KaynakSecilenOnayliTeklifCiftSayilmaz()
    {
        // T2 de kaynak: onun 15'i stoktan düşülmez, brüte eklenir → Brüt 23, Kullanılabilir 20, Net 3.
        var withT2 = Example([.. Demand.FromQuote(T2, Find)]);
        var c = Row(withT2, C);
        Assert.Equal(23, c.Gross);
        Assert.Equal(20, c.Available);
        Assert.Equal(3, c.Net);
        Assert.Equal(Row(Example(), C).Net, c.Net);          // T2 seçilmediği durumla aynı
    }

    [Fact]
    public void Rezervasyon_YalnizcaOnayliTeklifler()
    {
        var quotes = new[]
        {
            T2,
            T2 with { Id = Guid.NewGuid(), Status = QuoteStatus.Sent },
            T2 with { Id = Guid.NewGuid(), Status = QuoteStatus.Produced },
        };
        var total = MaterialRequirementService.TotalReserved(MaterialRequirementService.Reservations(quotes, Find, Catalog));
        Assert.Equal(15, total[C.Id]);
    }

    [Fact]
    public void KademeliFiyat_AlinacakAdedeGoreSecilir()
    {
        var tiered = A with { PriceBreaks = [new(1, 0.50m), new(100, 0.12m)] };
        var catalog = new PartCatalog([tiered]);
        var r = MaterialRequirementService.Calculate([new Demand(Board with { Bom = [Line(tiered, 60)] }, 1)],
            catalog, new Dictionary<Guid, int>(), new Dictionary<Guid, IReadOnlyDictionary<Guid, int>>(), Defaults);
        Assert.Equal(100, r.Lines[0].ToBuy);
        Assert.Equal(0.12m, r.Lines[0].UnitPrice);
    }

    // ------------------------------------------------------------ hareketler

    [Fact]
    public void Stok_HareketlerinToplamidir()
    {
        var movements = new[]
        {
            StockMovement.Manual(Now, A.Id, StockMovementKind.Receipt, 100, 0.12m, "SIP-1", ""),
            StockMovement.Manual(Now, A.Id, StockMovementKind.Issue, 30, 0.5m, "", ""),
            StockMovement.Manual(Now, A.Id, StockMovementKind.CountAdjustment, -5, null, "", ""),
        };
        Assert.Equal(65, StockLedger.OnHand(movements)[A.Id]);
        Assert.Null(movements[1].UnitPrice);                 // alış fiyatı yalnızca girişte
    }

    [Theory]
    [InlineData(StockMovementKind.Receipt, 0)]
    [InlineData(StockMovementKind.Issue, -3)]
    [InlineData(StockMovementKind.CountAdjustment, 0)]
    [InlineData(StockMovementKind.ProductionConsumption, 5)]
    public void ElleHareket_GecersizAdet(StockMovementKind kind, int quantity) =>
        Assert.Throws<ArgumentException>(() => StockMovement.Manual(Now, A.Id, kind, quantity, null, "", ""));

    [Fact]
    public void Uretim_TuketimVeTersKayit()
    {
        var produced = T2 with { Status = QuoteStatus.Produced };
        var consumption = MaterialRequirementService.ProductionConsumption(produced, Find, Catalog, Now);
        var movement = Assert.Single(consumption);
        Assert.Equal(-15, movement.Quantity);
        Assert.Equal("TKL-2026-0002", movement.Source);

        var reversal = StockLedger.ReverseProduction(consumption, T2.Id, T2.Number, Now);
        Assert.Equal(15, Assert.Single(reversal).Quantity);

        // İkinci kez iptal edilirse yeniden ters kayıt yazılmaz.
        Assert.Empty(StockLedger.ReverseProduction([.. consumption, .. reversal], T2.Id, T2.Number, Now));
        Assert.Equal(0, StockLedger.OnHand([.. consumption, .. reversal])[C.Id]);
    }

    [Fact]
    public void Sayim_FarkKadarDuzeltme()
    {
        var counts = new[] { new CountedItem("oz-a", 25), new CountedItem("OZ-C", 20), new CountedItem("OZ-D", 40),
                             new CountedItem("OZ-D", 15), new CountedItem("YOK-1", 3) };
        var r = StockCount.Reconcile(counts, [A, B, C, D, E], Stock, Now, "Sayım 2026");

        Assert.Equal(-5, r.Adjustments.Single(m => m.PartId == A.Id).Quantity);   // 25 − 30
        Assert.Equal(5, r.Adjustments.Single(m => m.PartId == D.Id).Quantity);    // (40 + 15) − 50
        Assert.Equal(1, r.Unchanged);                                             // C
        Assert.Equal(["YOK-1"], r.UnknownCodes);
    }

    [Fact]
    public void OzdisanSepeti_YalnizcaAlinacaklar_KoduOlmayanAyri()
    {
        var cart = SupplierCart.From(Example().Lines);
        Assert.Equal(["OZ-A", "OZ-B", "OZ-C"], cart.Items.Select(i => i.Code));
        Assert.Equal(E.Id, Assert.Single(cart.WithoutCode).Part.Id);
        Assert.Equal("Ürün Kodu;Adet\r\nOZ-A;100\r\nOZ-B;15\r\nOZ-C;3\r\n", cart.ToCsv(CartExportFormat.Default));
    }
}

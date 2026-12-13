using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;

namespace FiyatHesaplama.Core.Inventory;

/// <summary>
/// İhtiyaç kaynağı: bir ürün × kart adedi. Teklif satırları da buna çevrilir (<see cref="Demand.FromQuote"/>).
/// </summary>
/// <param name="QuoteId">Kaynak bir teklif satırıysa teklifin kimliği (rezervasyonun çift sayılmaması için).</param>
/// <param name="Substitutions">Teklif satırının onaylı alternatifleri (<see cref="QuoteLine.Substitutions"/>).</param>
public sealed record Demand(Product Product, int Boards, Guid? QuoteId = null, IReadOnlyDictionary<Guid, Guid>? Substitutions = null)
{
    /// <summary>Teklifin satırları → ihtiyaçlar. Silinmiş ürünlü satırlar atlanır.</summary>
    public static IEnumerable<Demand> FromQuote(Quote quote, Func<Guid, Product?> findProduct) =>
        quote.Lines
            .Select(l => (Line: l, Product: findProduct(l.ProductId)))
            .Where(x => x.Product is not null && x.Line.Quantity > 0)
            .Select(x => new Demand(x.Product!, x.Line.Quantity, quote.Id, x.Line.Substitutions));
}

/// <summary>Parça kaydıyla eşleşmeyen BOM satırı: ihtiyacı hesaplanamaz, ayrı listelenir.</summary>
public sealed record UnmatchedBomLine(string ProductName, string Ref, string Value, string Footprint, int Quantity);

/// <summary>Bir parçanın ihtiyaç satırı (bölüm 14 liste sütunları).</summary>
/// <param name="Reserved">Seçili kaynaklara AİT OLMAYAN onaylı tekliflerin rezervasyonu.</param>
/// <param name="UnitPrice">Alınacak adede göre seçilen fiyat (kademe varsa); fiyatsız parçada null.</param>
public sealed record RequirementLine(
    Part Part,
    int Gross,
    int Stock,
    int Reserved,
    int Net,
    int ToBuy,
    decimal? UnitPrice,
    IReadOnlyList<string> UsedIn)
{
    /// <summary>Kullanılabilir_stok = Stok − Rezerve (negatif olabilir).</summary>
    public int Available => Stock - Reserved;

    /// <summary>Fazla = Alınacak − Net_ihtiyaç (MOQ / paket fazlası, stoğa girer).</summary>
    public int Excess => ToBuy - Net;

    /// <summary>Satın alma tutarı (KDV hariç) = Alınacak × Birim fiyat.</summary>
    public decimal Amount => ToBuy * (UnitPrice ?? 0m);

    public decimal ExcessAmount => Excess * (UnitPrice ?? 0m);

    /// <summary>Stoktan karşılanıyor (yeşil).</summary>
    public bool CoveredByStock => Net == 0;
}

/// <param name="ShippingInfo">Satın alma kargosu (bilgi): KDV dahil tutar eşiğin altındaysa kargo ücreti.</param>
public sealed record RequirementResult(
    IReadOnlyList<RequirementLine> Lines,
    IReadOnlyList<UnmatchedBomLine> Unmatched,
    decimal TotalExclVat,
    decimal TotalInclVat,
    decimal ShippingInfo,
    decimal ExcessAmount)
{
    /// <summary>Alınacak > 0 ama fiyatı olmayan satırlar (tutar eksik).</summary>
    public int UnpricedPurchaseCount => Lines.Count(l => l.ToBuy > 0 && l.UnitPrice is null);
}

/// <summary>
/// Malzeme ihtiyacı ve satın alma listesi (prompt.md bölüm 13–14) ile rezervasyon (bölüm 12).
/// Ürün maliyetini ETKİLEMEZ; yalnızca ne alınacağını söyler.
/// </summary>
public static class MaterialRequirementService
{
    /// <summary>Parça kimliği → brüt ihtiyaç; eşleşmeyen satırlar ayrıca.</summary>
    public sealed record GrossNeeds(
        IReadOnlyDictionary<Guid, int> ByPart,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> UsedIn,
        IReadOnlyList<UnmatchedBomLine> Unmatched);

    /// <summary>
    /// Brüt_ihtiyaç = Σ (Kartta adet × kart adedi), yalnızca bir parça kaydıyla eşleşen BOM satırları için.
    /// Aynı parça birden çok üründe veya satırda geçiyorsa toplanır. Fiyatsız kayıt da sayılır (alınması gerekir).
    /// </summary>
    public static GrossNeeds Gross(IEnumerable<Demand> demands, PartCatalog catalog)
    {
        var byPart = new Dictionary<Guid, int>();
        var usedIn = new Dictionary<Guid, SortedSet<string>>();
        var unmatched = new List<UnmatchedBomLine>();

        foreach (var demand in demands)
        {
            foreach (var line in demand.Product.Bom)
            {
                if (line.IsCostFree) continue;   // test noktası, montaj deliği: alınmaz, stoktan düşülmez
                var quantity = line.QuantityPerBoard * demand.Boards;
                // Onaylı alternatif (teklif ya da ürün düzeyinde) varsa ihtiyaç ve stok o parçadan düşer.
                var part = catalog.Resolve(line, demand.Substitutions).Effective;
                if (part is null)
                {
                    unmatched.Add(new UnmatchedBomLine(demand.Product.Name, line.Ref, line.Value, line.Footprint, quantity));
                    continue;
                }

                byPart[part.Id] = byPart.GetValueOrDefault(part.Id) + quantity;
                if (!usedIn.TryGetValue(part.Id, out var names)) usedIn[part.Id] = names = new SortedSet<string>(StringComparer.CurrentCulture);
                names.Add(demand.Product.Name);
            }
        }

        return new GrossNeeds(byPart, usedIn.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.ToList()), unmatched);
    }

    /// <summary>
    /// Onaylı tekliflerin rezervasyonları: teklif kimliği → (parça → adet).
    /// Ayrı kayıt tutulmaz; Rezerve her zaman bu formülle hesaplanır (bölüm 12).
    /// </summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, int>> Reservations(
        IEnumerable<Quote> quotes, Func<Guid, Product?> findProduct, PartCatalog catalog) =>
        quotes
            .Where(q => q.Status == QuoteStatus.Approved)
            .ToDictionary(q => q.Id, q => Gross(Demand.FromQuote(q, findProduct), catalog).ByPart);

    /// <summary>Parça → toplam rezerve (isteğe bağlı olarak bazı tekliflerin rezervasyonu hariç).</summary>
    public static IReadOnlyDictionary<Guid, int> TotalReserved(
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, int>> reservations, ICollection<Guid>? excludeQuotes = null)
    {
        var total = new Dictionary<Guid, int>();
        foreach (var (quoteId, parts) in reservations)
        {
            if (excludeQuotes?.Contains(quoteId) == true) continue;
            foreach (var (partId, quantity) in parts) total[partId] = total.GetValueOrDefault(partId) + quantity;
        }
        return total;
    }

    /// <summary>İhtiyaç listesini hesaplar.</summary>
    /// <param name="onHand">Parça → stok (hareketlerden).</param>
    /// <param name="reservations">Onaylı tekliflerin rezervasyonları (<see cref="Reservations"/>).</param>
    public static RequirementResult Calculate(
        IReadOnlyList<Demand> demands,
        PartCatalog catalog,
        IReadOnlyDictionary<Guid, int> onHand,
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, int>> reservations,
        Assumptions assumptions)
    {
        var gross = Gross(demands, catalog);

        // Seçilen kaynaklar arasındaki onaylı tekliflerin kendi rezervasyonu düşülmez: ihtiyaçları zaten brüte giriyor.
        var selectedQuotes = demands.Where(d => d.QuoteId is not null).Select(d => d.QuoteId!.Value).ToHashSet();
        var reserved = TotalReserved(reservations, selectedQuotes);
        var partsById = catalog.Parts.ToDictionary(p => p.Id);

        var lines = new List<RequirementLine>();
        foreach (var (partId, grossQuantity) in gross.ByPart)
        {
            var part = partsById[partId];
            var stock = onHand.GetValueOrDefault(partId);
            var reservedQuantity = reserved.GetValueOrDefault(partId);
            var net = Math.Max(0, grossQuantity - (stock - reservedQuantity));          // Net = Maks(0, Brüt − Kullanılabilir)
            var toBuy = OrderQuantity.RoundUp(net, part.MinimumOrderQuantity, part.OrderMultiple);   // bölüm 13
            var price = PartPricing.ForPurchase(part, Math.Max(toBuy, 1)).UnitPrice;  // kademe: alınacak adede göre

            lines.Add(new RequirementLine(part, grossQuantity, stock, reservedQuantity, net, toBuy, price, gross.UsedIn[partId]));
        }

        lines.Sort((a, b) => string.Compare(a.Part.Key, b.Part.Key, StringComparison.CurrentCultureIgnoreCase));

        var totalExcl = lines.Sum(l => l.Amount);
        var totalIncl = totalExcl * (1 + assumptions.VatRate);
        var shipping = totalIncl == 0 || totalIncl >= assumptions.FreeShippingThresholdInclVat ? 0m : assumptions.MaterialShippingFee;

        return new RequirementResult(lines, gross.Unmatched, totalExcl, totalIncl, shipping, lines.Sum(l => l.ExcessAmount));
    }

    /// <summary>
    /// "Üretildi" için tüketim hareketleri: teklifin her parçası için brüt ihtiyaç kadar eksi hareket (kaynak = teklif no).
    /// </summary>
    public static IReadOnlyList<StockMovement> ProductionConsumption(Quote quote, Func<Guid, Product?> findProduct,
        PartCatalog catalog, DateTime date) =>
        Gross(Demand.FromQuote(quote, findProduct), catalog).ByPart
            .Where(kv => kv.Value > 0)
            .Select(kv => new StockMovement(Guid.NewGuid(), date, kv.Key, StockMovementKind.ProductionConsumption,
                -kv.Value, Source: quote.Number, Note: "Üretim", QuoteId: quote.Id))
            .ToList();
}

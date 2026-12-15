using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;

namespace FiyatHesaplama.Mcp;

// Araç yanıtlarının biçimleri. Tutarlar TRY, ham değer (yuvarlanmamış hesap 4 ondalığa) ve bazılarında tr-TR metin.

public sealed record PartRow(
    Guid Id,
    string Key,
    string Value,
    string Package,
    IReadOnlyList<string>? ValueAliases,
    bool? MatchAnyValue,
    string? ManufacturerPartNumber,
    string? Manufacturer,
    string? Description,
    string? OzdisanCode,
    decimal? UnitPrice,
    decimal? CostUnitPrice,
    string? CostSupplier,
    DateOnly? PriceDate,
    bool? PriceStale,
    string MatchType,
    bool IsPrimary,
    int Stock,
    int Usage);

public sealed record SupplierPriceRow(string Supplier, decimal Price, string Currency, decimal? PriceTry, DateOnly? Date, bool UsedForCost);

public sealed record PartDetail(
    PartRow Part,
    IReadOnlyList<PriceBreakRow>? PriceBreaks,
    IReadOnlyList<SupplierPriceRow>? SupplierPrices,
    IReadOnlyList<string>? SupplierCodes,
    int MinimumOrderQuantity,
    int OrderMultiple,
    int? CriticalLevel,
    string? Location,
    string? Tolerance,
    string? Rating,
    string? Note,
    IReadOnlyList<string>? Alternatives,
    IReadOnlyList<string>? UsedIn);

public sealed record PriceBreakRow(int MinQuantity, decimal UnitPrice);

public sealed record ProductRow(
    Guid Id,
    string Name,
    string? Revision,
    bool Archived,
    int Quantity,
    int BomLines,
    int UnpricedLines,
    decimal? PriceInclVat,
    string? PriceText);

public sealed record BomLineRow(
    string Ref,
    string Value,
    string Package,
    int QuantityPerBoard,
    string Status,
    string? Part,
    decimal? UnitPrice,
    decimal LineTotalExclVat,
    bool? CostFree,
    bool? Substitute,
    string? Note);

public sealed record CostBreakdown(
    decimal Material,
    decimal Pcb,
    decimal PcbFixedAndShipping,
    decimal MaterialShipping,
    decimal Assembly,
    decimal Test,
    decimal Packaging,
    decimal DirectCost,
    decimal HiddenCost,
    decimal TotalCost);

public sealed record PriceResult(
    string Product,
    int Quantity,
    decimal? UnitCost,
    decimal? PriceExclVat,
    decimal? PriceInclVat,
    decimal? DiscountPercent,
    decimal? DiscountedPriceInclVat,
    decimal? OrderTotalInclVat,
    decimal? EffectiveMargin,
    decimal? UnitProfit,
    decimal? OrderProfit,
    string? MarginLevel,
    decimal? BreakEvenPriceInclVat,
    decimal? MinimumMarginPriceInclVat,
    CostBreakdown? Cost,
    string Summary,
    IReadOnlyList<string>? Errors,
    IReadOnlyList<string>? Warnings,
    IReadOnlyList<string>? UnpricedLines,
    IReadOnlyList<string>? StaleParts);

public sealed record ProductDetail(
    Guid Id,
    string Name,
    string? Revision,
    bool Archived,
    InputsView Inputs,
    string Discount,
    PriceResult Pricing,
    IReadOnlyList<BomLineRow> Bom);

public sealed record InputsView(
    int Quantity,
    decimal MarginPercent,
    decimal PcbUnitPriceUsd,
    decimal PcbFixedCost,
    decimal PcbShipping,
    decimal AssemblyPerBoard,
    decimal TestPerBoard,
    decimal UnmatchedEstimatePerBoard,
    decimal PackagingPerBoard,
    decimal? MaterialShippingManual);

public sealed record QuoteRow(
    Guid Id,
    string Number,
    string Customer,
    DateOnly Date,
    string Status,
    int Lines,
    decimal GrandTotalInclVat,
    string GrandTotalText,
    bool Complete);

public sealed record QuoteLineRow(
    Guid LineId,
    string Product,
    int Quantity,
    decimal? DiscountPercent,
    decimal? UnitPriceInclVat,
    decimal? DiscountedUnitPriceInclVat,
    decimal? LineTotalInclVat,
    decimal? UnitCost,
    decimal? EffectiveMargin,
    string? MarginLevel,
    int? UnpricedBomLines,
    bool? TierTable,
    string? Note,
    string? Error);

public sealed record QuoteDetail(
    Guid Id,
    string Number,
    string Customer,
    DateOnly Date,
    DateOnly? ValidUntil,
    string Status,
    bool Frozen,
    string? Note,
    IReadOnlyList<QuoteLineRow> Lines,
    QuoteTotalsView Totals,
    IReadOnlyList<string>? Warnings,
    IReadOnlyList<string>? ProductionShortages);

public sealed record QuoteTotalsView(
    decimal SubtotalInclVat,
    decimal BasketDiscountAmount,
    decimal BasketDiscountPercent,
    decimal GrandTotalInclVat,
    decimal GrandTotalExclVat,
    decimal Vat,
    decimal TotalCost,
    decimal Profit,
    decimal? ProfitRate,
    string MarginLevel,
    bool Complete,
    string Summary);

public static class Views
{
    public static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static decimal R(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);

    public static decimal? R(decimal? v) => v is { } x ? R(x) : null;

    public static IReadOnlyList<T>? NonEmpty<T>(IReadOnlyList<T> list) => list.Count == 0 ? null : list;

    public static string Tl(decimal v) => $"{TrFormat.Money(v)} TL";

    public static string Level(MarginLevel level) => level switch
    {
        MarginLevel.Loss => "ZARAR",
        MarginLevel.BelowMinimum => "minimum marjın altında",
        _ => "normal",
    };

    // ------------------------------------------------------------------ parça

    public static PartRow Part(Session s, Part p)
    {
        var effective = s.Workspace.Catalog.FindById(p.Id);
        return new PartRow(p.Id, p.Key, p.Value, p.Package,
            p.ValueAliases.Count == 0 ? null : p.ValueAliases.ToList(),
            p.MatchAnyValue ? true : null,
            N(p.ManufacturerPartNumber), N(p.Manufacturer), N(p.Description), N(p.OzdisanCode),
            p.UnitPrice,
            effective?.UnitPrice is { } cost && cost != p.UnitPrice ? R(cost) : null,
            N(p.CostSupplier),
            p.PriceDate,
            s.Workspace.IsPriceStale(p) ? true : null,
            p.MatchType.DisplayName(),
            s.Workspace.Catalog.IsPrimaryOfKey(p),
            s.Inventory.StockOf(p.Id),
            s.Workspace.UsageOf(p));
    }

    public static PartDetail PartDetail(Session s, Part p)
    {
        var usdTry = s.Workspace.Assumptions.UsdTry;
        var usedIn = s.Workspace.Products
            .Where(prod => prod.Bom.Any(l => s.Workspace.Catalog.Resolve(l).Effective?.Id == p.Id))
            .Select(prod => prod.Name + (prod.IsArchived ? " (arşivde)" : ""))
            .ToList();
        return new PartDetail(
            Part(s, p),
            NonEmpty(p.PriceBreaks.Select(b => new PriceBreakRow(b.MinQuantity, b.UnitPrice)).ToList()),
            NonEmpty(p.SupplierPrices.Select(x => new SupplierPriceRow(x.Supplier, x.Price, x.Currency.ToString(), R(x.ToTry(usdTry)), x.Date,
                SupplierPriceList.SameSupplier(x.Supplier, p.CostSupplier ?? ""))).ToList()),
            NonEmpty(p.SupplierCodes.Select(c => $"{c.Supplier}: {c.Code}").ToList()),
            p.MinimumOrderQuantity, p.OrderMultiple, p.CriticalLevel, N(p.Location), N(p.Tolerance), N(p.Rating), N(p.Note),
            NonEmpty(s.Workspace.Catalog.Alternatives(p).Select(a => $"{a.Key} ({a.Id})").ToList()),
            NonEmpty(usedIn));
    }

    // ------------------------------------------------------------------ ürün

    public static ProductRow Product(Session s, Product p)
    {
        var pricing = s.Workspace.Price(p);
        return new ProductRow(p.Id, p.Name, N(p.Revision), p.IsArchived, p.Inputs.Quantity, p.Bom.Count,
            pricing.Bom.Summary.UnpricedCount, R(pricing.Cost?.PriceInclVat),
            pricing.Cost is { } c ? $"{Tl(c.PriceInclVat)}/adet KDV dahil ({p.Inputs.Quantity} adette)" : null);
    }

    public static PriceResult Price(Session s, ProductPricing pricing)
    {
        var product = pricing.Product;
        var errors = pricing.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message).ToList();
        var warnings = pricing.Issues.Where(i => i.Severity == IssueSeverity.Warning).Select(i => i.Message).ToList();
        if (s.Workspace.IsRateStale)
            warnings.Add($"USD/TRY kuru ({TrFormat.Rate(s.Workspace.Assumptions.UsdTry)}) güncel değil " +
                         $"(tarih: {s.Workspace.Assumptions.UsdTryDate?.ToString("dd.MM.yyyy") ?? "bilinmiyor"}). Kullanıcıya söyleyin.");
        if (pricing.Margin?.Level == MarginLevel.Loss) warnings.Add("Bu fiyatla ZARAR ediliyor.");
        else if (pricing.Margin?.Level == MarginLevel.BelowMinimum) warnings.Add("Marj minimum marj uyarı eşiğinin altında.");

        var unpriced = pricing.Bom.Lines.Where(l => l.Status == PartMatchType.None)
            .Select(l => $"{l.Line.Ref} · {l.Line.Value} | {l.Package}" + (l.Part is null ? " (kayıt yok)" : " (kayıt var, fiyat yok)"))
            .ToList();
        if (unpriced.Count > 0)
            warnings.Add($"{unpriced.Count} BOM satırının fiyatı yok; maliyete 0 giriyor, fiyat olması gerekenden düşük çıkabilir.");
        var stale = s.Workspace.StalePartsOf(product).Select(p => $"{p.Key} ({p.PriceDate:dd.MM.yyyy})").ToList();

        var c = pricing.Cost;
        var d = pricing.Discount;
        var m = pricing.Margin;
        var summary = c is null
            ? $"{product.Name}: hesaplanamıyor ({string.Join(" ", errors)})"
            : $"{product.Name}, {pricing.Quantity} adet: birim maliyet {Tl(c.TotalCost)}, satış {Tl(c.PriceExclVat)} KDV hariç / " +
              $"{Tl(c.PriceInclVat)} KDV dahil" +
              (d is { Amount: > 0 } ? $", iskontolu {Tl(d.DiscountedPrice)} ({TrFormat.Percent(d.Percent)})" : "") +
              $", sipariş toplamı {Tl(pricing.DiscountedTotal ?? c.SalesTotalInclVat)} KDV dahil" +
              (m?.EffectiveMargin is { } em ? $", marj {TrFormat.Percent(em)}" : "") + ".";

        return new PriceResult(
            product.Name, pricing.Quantity,
            R(c?.TotalCost), R(c?.PriceExclVat), R(c?.PriceInclVat),
            d is null ? null : R(d.Percent * 100), R(d?.DiscountedPrice), R(pricing.DiscountedTotal),
            m?.EffectiveMargin is { } margin ? R(margin * 100) : null, R(m?.UnitProfit), R(m?.OrderProfit),
            m is null ? null : Level(m.Level), R(m?.BreakEvenPriceInclVat), R(m?.MinimumMarginPriceInclVat),
            c is null ? null : new CostBreakdown(R(c.CostMaterial), R(c.CostPcb), R(c.CostPcbFixedAndShippingSpread),
                R(c.CostMaterialShippingSpread), R(c.CostAssembly), R(c.CostTest), R(c.CostPackaging),
                R(c.DirectCost), R(c.HiddenCost), R(c.TotalCost)),
            summary, NonEmpty(errors), NonEmpty(warnings), NonEmpty(unpriced), NonEmpty(stale));
    }

    public static InputsView Inputs(ProductInputs i) => new(i.Quantity, R(i.Margin * 100), i.PcbUnitPriceUsd, i.PcbFixedCost,
        i.PcbShipping, i.AssemblyPerBoard, i.TestPerBoard, i.UnmatchedEstimatePerBoard, i.PackagingPerBoard, i.MaterialShippingManual);

    public static string Discount(DiscountSetting d) => d.Mode switch
    {
        _ when d.Value == 0 => "yok",
        DiscountMode.Percent => $"%{R(d.Value * 100)}",
        DiscountMode.Amount => $"{Tl(d.Value)} indirim",
        _ => $"hedef fiyat {Tl(d.Value)}",
    };

    public static ProductDetail ProductDetail(Session s, Product p, int? quantity)
    {
        var pricing = s.Workspace.Price(p, quantity);
        var bom = pricing.Bom.Lines.Select(l => new BomLineRow(
            l.Line.Ref, l.Line.Value, l.Package, l.Line.QuantityPerBoard, l.Status.DisplayName(),
            l.Part?.Key, R(l.Price?.UnitPrice), R(l.LineTotalExclVat),
            l.Line.IsCostFree ? true : null, l.IsSubstitute ? true : null, N(l.Line.Note))).ToList();
        return new ProductDetail(p.Id, p.Name, N(p.Revision), p.IsArchived, Inputs(p.Inputs), Discount(p.Discount),
            Price(s, pricing), bom);
    }

    // ------------------------------------------------------------------ teklif

    public static string Status(QuoteStatus status) => $"{status.ToString().ToLowerInvariant()} ({QuoteWorkflow.DisplayName(status)})";

    public static QuoteRow Quote(Session s, Quote q)
    {
        var totals = s.Quotes.Price(q).Totals;
        return new QuoteRow(q.Id, q.Number, q.Customer, q.Date, Status(q.Status), q.Lines.Count,
            R(totals.GrandTotalInclVat), Tl(totals.GrandTotalInclVat) + " KDV dahil", totals.IsComplete);
    }

    public static QuoteDetail QuoteDetail(Session s, Quote q)
    {
        var pricing = s.Quotes.Price(q);
        var lines = pricing.Lines.Select(l => new QuoteLineRow(
            l.Line.Id,
            l.Values?.ProductName ?? s.Workspace.FindProduct(l.Line.ProductId)?.Name ?? "(silinmiş ürün)",
            l.Line.Quantity,
            l.Values is { } v ? R(v.DiscountPercent * 100) : null,
            R(l.Values?.UnitPriceInclVat), R(l.Values?.DiscountedUnitPrice), R(l.Values?.LineTotalInclVat), R(l.Values?.UnitCost),
            l.Margin?.EffectiveMargin is { } em ? R(em * 100) : null,
            l.Margin is null ? null : Level(l.Margin.Level),
            l.UnpricedBomLines > 0 ? l.UnpricedBomLines : null,
            l.Line.IncludeTierTable ? true : null,
            N(l.Line.Note), l.Error)).ToList();

        var t = pricing.Totals;
        var totals = new QuoteTotalsView(R(t.SubtotalInclVat), R(t.BasketDiscount.Amount), R(t.BasketDiscount.Percent * 100),
            R(t.GrandTotalInclVat), R(t.GrandTotalExclVat), R(t.Vat), R(t.TotalCost), R(t.Profit),
            t.ProfitRate is { } pr ? R(pr * 100) : null, Level(t.Level), t.IsComplete,
            $"Genel toplam {Tl(t.GrandTotalInclVat)} KDV dahil ({Tl(t.GrandTotalExclVat)} + KDV {Tl(t.Vat)}); " +
            $"maliyet {Tl(t.TotalCost)}, kâr {Tl(t.Profit)}" + (t.ProfitRate is { } rate ? $" ({TrFormat.Percent(rate)})" : "") + ".");

        var warnings = QuoteWarnings(s, pricing);
        IReadOnlyList<string>? shortages = q.Status == QuoteStatus.Approved
            ? NonEmpty(s.Quotes.ProductionShortages(q.Id).Select(l => $"{l.Part.Key}: {l.Net} adet eksik").ToList())
            : null;

        return new QuoteDetail(q.Id, q.Number, q.Customer, q.Date, q.ValidUntil, Status(q.Status), q.IsFrozen, N(q.Note),
            lines, totals, NonEmpty(warnings), shortages);
    }

    /// <summary>Teklif uyarıları: fiyatsız BOM satırları (masaüstündeki "Gönderildi" uyarısıyla aynı kural), hesaplanamayan satırlar, marj.</summary>
    public static List<string> QuoteWarnings(Session s, QuotePricing pricing)
    {
        var warnings = new List<string>();
        if (!pricing.IsFrozen)
        {
            foreach (var l in pricing.Lines.Where(l => l.UnpricedBomLines > 0))
                warnings.Add($"{l.Values?.ProductName ?? s.Workspace.FindProduct(l.Line.ProductId)?.Name}: {l.UnpricedBomLines} fiyatsız BOM satırı " +
                             "(maliyete 0 giriyor; teklif fiyatı olması gerekenden düşük olabilir).");
            foreach (var l in pricing.Lines.Where(l => l.ManualShippingAtOtherQuantity))
                warnings.Add($"{l.Values?.ProductName}: üründe malzeme kargosu elle girilmiş ve satır adedi ürünün adedinden farklı.");
            if (s.Workspace.IsRateStale) warnings.Add("USD/TRY kuru güncel değil.");
        }
        foreach (var l in pricing.Lines.Where(l => l.Error is not null)) warnings.Add(l.Error!);
        if (pricing.Totals.Level == MarginLevel.Loss) warnings.Add("Teklif ZARARLI.");
        else if (pricing.Totals.Level == MarginLevel.BelowMinimum) warnings.Add("Teklif marjı minimum marj uyarı eşiğinin altında.");
        if (pricing.Totals.BelowLowestLineMargin) warnings.Add("Sepet iskontosu kâr oranını en düşük satırın altına indirdi.");
        return warnings;
    }
}

using System.ComponentModel;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace FiyatHesaplama.Mcp.Tools;

/// <summary>Yan etkisiz araçlar: veritabanını değiştirmez, yedek almaz, geçmişe yazmaz.</summary>
[McpServerToolType]
public sealed class ReadTools(McpData data)
{
    // ------------------------------------------------------------------ parçalar

    [McpServerTool(Name = "search_parts", Title = "Parça ara", ReadOnly = true, Idempotent = true)]
    [Description("Parça Veritabanı'nda arar. Değer, eş değerler, kılıf, üretici parça no, üretici, açıklama, Özdisan ve diğer " +
                 "tedarikçi kodlarında geçen metni bulur. Fiyatlar TRY/adet, KDV hariç. cost_unit_price: maliyette kullanılan " +
                 "fiyat (tedarikçi fiyatı seçiliyse güncel kurla TL), unit_price'tan farklıysa yazılır. usage: kaç BOM satırında kullanıldığı.")]
    public object SearchParts(
        [Description("Aranacak metin (boş = hepsi).")] string? query = null,
        [Description("Yalnızca bu kılıf (ör. R_0805). Kısmi eşleşme.")] string? package = null,
        [Description("true: yalnızca fiyatı olmayan parçalar.")] bool only_unpriced = false,
        [Description("En çok kaç kayıt (varsayılan 50).")] int limit = 50,
        [Description("Sayfalama: atlanacak kayıt sayısı.")] int offset = 0)
    {
        var s = data.Read();
        var q = query?.Trim() ?? "";
        var matches = s.Workspace.Parts
            .Where(p => q.Length == 0
                        || Find.Contains(p.Value, q) || p.ValueAliases.Any(a => Find.Contains(a, q)) || Find.Contains(p.Package, q)
                        || Find.Contains(p.Key, q) || Find.Contains(p.ManufacturerPartNumber, q) || Find.Contains(p.Manufacturer, q)
                        || Find.Contains(p.Description, q) || Find.Contains(p.OzdisanCode, q)
                        || p.SupplierCodes.Any(c => Find.Contains(c.Code, q)))
            .Where(p => string.IsNullOrWhiteSpace(package) || Find.Contains(p.Package, package.Trim()))
            .Where(p => !only_unpriced || !p.HasPrice)
            .OrderBy(p => p.Package, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Page(matches, limit, offset, p => Views.Part(s, p));
    }

    [McpServerTool(Name = "get_part", Title = "Parça ayrıntısı", ReadOnly = true, Idempotent = true)]
    [Description("Bir parçanın tüm alanları: fiyat kademeleri, tedarikçi fiyatları (TRY/USD, tarihli), tedarikçi kodları, " +
                 "min. alım, sipariş katı, kritik stok, alternatifler ve kullanıldığı ürünler.")]
    public PartDetail GetPart(
        [Description("Parça: \"DEĞER|KILIF\" (ör. \"10K|R_0805\"), kimlik, Özdisan kodu ya da üretici parça no.")] string part)
    {
        var s = data.Read();
        return Views.PartDetail(s, Find.Part(s, part));
    }

    // ------------------------------------------------------------------ ürünler

    [McpServerTool(Name = "list_products", Title = "Ürünleri listele", ReadOnly = true, Idempotent = true)]
    [Description("Ürünler (PCB kartları): ad, revizyon, kendi sipariş adedi, BOM satır sayısı, fiyatsız satır sayısı ve kendi " +
                 "adedindeki KDV dahil birim fiyat. Arşivdekiler varsayılan olarak gelmez.")]
    public object ListProducts(
        [Description("true: arşivlenmiş ürünler de gelsin.")] bool include_archived = false,
        [Description("Ad içinde aranacak metin.")] string? query = null)
    {
        var s = data.Read();
        var products = s.Workspace.Products
            .Where(p => include_archived || !p.IsArchived)
            .Where(p => string.IsNullOrWhiteSpace(query) || Find.Contains(p.Name, query.Trim()))
            .ToList();
        return new { count = products.Count, products = products.Select(p => Views.Product(s, p)).ToList() };
    }

    [McpServerTool(Name = "get_product", Title = "Ürün ayrıntısı", ReadOnly = true, Idempotent = true)]
    [Description("Ürünün hesap girdileri, iskontosu, BOM satırları (eşleşme durumu: Tam / Yaklaşık / Tahmini / Yok / Maliyetsiz) " +
                 "ve fiyat özeti. 'Yok' satırların fiyatı yoktur ve maliyete 0 girer.")]
    public ProductDetail GetProduct(
        [Description("Ürün adı ya da kimliği.")] string product,
        [Description("Bu adetle hesapla (boş = ürünün kendi adedi). Kademeli parça fiyatları adede bağlıdır.")] int? quantity = null)
    {
        var s = data.Read();
        return Views.ProductDetail(s, Find.Product(s, product), quantity);
    }

    [McpServerTool(Name = "calculate_price", Title = "Fiyat hesapla", ReadOnly = true, Idempotent = true)]
    [Description("Ürünün maliyet ve satış fiyatını uygulamadaki hesabın AYNISIYLA hesaplar (Excel ile birebir). Teklif hazırlamadan " +
                 "önce bunu çağırın: fiyatsız BOM satırları (unpriced_lines), eski fiyatlı parçalar ve kur uyarıları burada görünür. " +
                 "Tutarlar TRY; margin yüzde olarak (25 = %25).")]
    public PriceResult CalculatePrice(
        [Description("Ürün adı ya da kimliği.")] string product,
        [Description("Sipariş adedi (boş = ürünün kendi adedi). PCB sabit gideri ve kargolar bu adede bölünür.")] int? quantity = null,
        [Description("İskonto yüzdesi, KDV dahil fiyata (5 = %5). Boş = ürün ekranındaki iskonto.")] decimal? discount_percent = null)
    {
        var s = data.Read();
        var p = Find.Product(s, product);
        if (quantity is <= 0) throw new McpException("Adet 0'dan büyük olmalı.");
        var discount = discount_percent is { } d ? Percent(d) : (DiscountSetting?)null;
        var pricing = ProductPricingService.Price(p, s.Workspace.Catalog, s.Workspace.Assumptions, quantity, discount);
        return Views.Price(s, pricing);
    }

    // ------------------------------------------------------------------ teklifler

    [McpServerTool(Name = "list_quotes", Title = "Teklifleri listele", ReadOnly = true, Idempotent = true)]
    [Description("Teklifler, yeniden eskiye: numara, müşteri, tarih, durum (draft=Taslak, sent=Gönderildi, approved=Onaylandı, " +
                 "produced=Üretildi, cancelled=İptal) ve KDV dahil genel toplam.")]
    public object ListQuotes(
        [Description("Yalnızca bu durumdakiler: draft, sent, approved, produced, cancelled (Türkçesi de olur).")] string? status = null,
        [Description("Müşteri adında geçen metin.")] string? customer = null,
        int limit = 50,
        int offset = 0)
    {
        var s = data.Read();
        var wanted = string.IsNullOrWhiteSpace(status) ? (QuoteStatus?)null : Find.Status(status);
        var quotes = s.Quotes.Quotes
            .Where(q => wanted is null || q.Status == wanted)
            .Where(q => string.IsNullOrWhiteSpace(customer) || Find.Contains(q.Customer, customer.Trim()))
            .ToList();
        return Page(quotes, limit, offset, q => Views.Quote(s, q));
    }

    [McpServerTool(Name = "get_quote", Title = "Teklif ayrıntısı", ReadOnly = true, Idempotent = true)]
    [Description("Teklifin satırları (birim fiyat, iskonto, satır toplamı, maliyet, marj), sepet toplamları ve uyarıları. Taslakta " +
                 "fiyatlar canlıdır (ürün/kur değişince değişir); gönderilmiş teklifte dondurulmuştur. Onaylı teklifte üretim için " +
                 "stok eksikleri de gelir.")]
    public QuoteDetail GetQuote([Description("Teklif numarası (TKL-2026-0012 ya da 12) veya kimlik.")] string quote)
    {
        var s = data.Read();
        return Views.QuoteDetail(s, Find.Quote(s, quote));
    }

    // ------------------------------------------------------------------ stok ve ihtiyaç

    [McpServerTool(Name = "get_stock", Title = "Stok", ReadOnly = true, Idempotent = true)]
    [Description("Parça stokları: stok, rezerve (onaylı tekliflerin ihtiyacı), kullanılabilir = stok − rezerve, kritik seviye. " +
                 "Tek parça verilirse son stok hareketleri de gelir.")]
    public object GetStock(
        [Description("Tek parça (\"DEĞER|KILIF\", kimlik, Özdisan kodu). Boş = hepsi.")] string? part = null,
        [Description("true: yalnızca kullanılabilir stoğu kritik seviyenin altında olanlar.")] bool below_critical = false,
        [Description("true: yalnızca stoğu ya da rezervi olanlar.")] bool only_with_stock = false,
        int limit = 100,
        int offset = 0)
    {
        var s = data.Read();
        var status = s.Planner.StockStatus();

        object Row(Core.Bom.Part p)
        {
            var st = status.GetValueOrDefault(p.Id) ?? new ViewModels.Services.PartStockStatus(0, 0);
            return new
            {
                part = p.Key,
                id = p.Id,
                ozdisan_code = Views.N(p.OzdisanCode),
                stock = st.Stock,
                reserved = st.Reserved,
                available = st.Available,
                critical_level = p.CriticalLevel,
                below_critical = p.CriticalLevel is { } c && st.Available < c ? true : (bool?)null,
            };
        }

        if (!string.IsNullOrWhiteSpace(part))
        {
            var p = Find.Part(s, part);
            var movements = s.Inventory.MovementsOf(p.Id).Take(20).Select(m => new
            {
                date = m.Date,
                kind = StockMovement.DisplayName(m.Kind),
                quantity = m.Quantity,
                unit_price = m.UnitPrice,
                source = Views.N(m.Source),
                note = Views.N(m.Note),
            }).ToList();
            return new { stock = Row(p), movements };
        }

        var parts = s.Workspace.Parts
            .Where(p => !below_critical || (p.CriticalLevel is { } c && (status.GetValueOrDefault(p.Id)?.Available ?? 0) < c))
            .Where(p => !only_with_stock || status.GetValueOrDefault(p.Id) is { Stock: not 0 } or { Reserved: not 0 })
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Page(parts, limit, offset, Row);
    }

    [McpServerTool(Name = "get_requirements", Title = "Malzeme ihtiyacı", ReadOnly = true, Idempotent = true)]
    [Description("Satın alma listesi: brüt ihtiyaç, stok, rezerve, net ihtiyaç, alınacak (MOQ ve sipariş katına yuvarlanmış), " +
                 "birim fiyat ve tutar; eşleşmeyen BOM satırları ayrıca. Her satırda alınacağı tedarikçi ve sipariş kodu (maliyet " +
                 "tedarikçisi, yoksa Özdisan, yoksa ilk tedarikçi kodu; hiç kodu yoksa boş) ve diğer tedarikçi kodları. " +
                 "Kaynak: bir teklif, bir ürün + adet, ya da hiçbiri verilmezse tüm onaylı teklifler.")]
    public object GetRequirements(
        [Description("Teklif numarası.")] string? quote = null,
        [Description("Ürün adı (quantity ile).")] string? product = null,
        [Description("Kart adedi (product ile).")] int? quantity = null)
    {
        var s = data.Read();
        List<Demand> demands;
        string source;
        if (!string.IsNullOrWhiteSpace(quote))
        {
            var q = Find.Quote(s, quote);
            demands = Demand.FromQuote(q, s.Workspace.FindProduct).ToList();
            source = $"{q.Number} ({q.Customer})";
        }
        else if (!string.IsNullOrWhiteSpace(product))
        {
            var p = Find.Product(s, product);
            var boards = quantity ?? p.Inputs.Quantity;
            if (boards <= 0) throw new McpException("Adet 0'dan büyük olmalı.");
            demands = [new Demand(p, boards)];
            source = $"{p.Name} × {boards}";
        }
        else
        {
            var approved = s.Quotes.Quotes.Where(q => q.Status == QuoteStatus.Approved).ToList();
            demands = approved.SelectMany(q => Demand.FromQuote(q, s.Workspace.FindProduct)).ToList();
            source = approved.Count == 0 ? "onaylı teklif yok" : "onaylı teklifler: " + string.Join(", ", approved.Select(q => q.Number));
        }

        var result = s.Planner.Calculate(demands);
        return new
        {
            source,
            lines = result.Lines.Select(l =>
            {
                var code = l.Part.DefaultPurchaseCode;   // maliyet tedarikçisi → Özdisan → ilk tedarikçi kodu
                return new
                {
                    part = l.Part.Key,
                    supplier = code?.Supplier,
                    order_code = code?.Code,
                    other_codes = Views.N(PurchaseSuppliers.OtherCodes(l.Part, code)),
                    gross = l.Gross,
                    stock = l.Stock,
                    reserved = l.Reserved,
                    net = l.Net,
                    to_buy = l.ToBuy,
                    unit_price = Views.R(l.UnitPrice),
                    amount = Views.R(l.Amount),
                    used_in = l.UsedIn,
                };
            }).ToList(),
            unmatched = Views.NonEmpty(result.Unmatched.Select(u => $"{u.ProductName}: {u.Ref} · {u.Value} | {u.Footprint} × {u.Quantity}").ToList()),
            total_excl_vat = Views.R(result.TotalExclVat),
            total_incl_vat = Views.R(result.TotalInclVat),
            unpriced_purchases = result.UnpricedPurchaseCount,
            summary = $"{result.Lines.Count(l => l.ToBuy > 0)} parça alınacak, tutar {Views.Tl(result.TotalInclVat)} KDV dahil" +
                      (result.UnpricedPurchaseCount > 0 ? $" ({result.UnpricedPurchaseCount} parçanın fiyatı yok, tutara girmedi)" : "") + ".",
        };
    }

    // ------------------------------------------------------------------ varsayımlar

    [McpServerTool(Name = "get_assumptions", Title = "Genel varsayımlar", ReadOnly = true, Idempotent = true)]
    [Description("Tüm ürünlerin ortak ayarları: KDV, marj yöntemi, görünmeyen gider oranı, USD/TRY kuru ve tarihi, ücretsiz kargo " +
                 "eşiği, minimum marj uyarısı, fiyat yaşı eşiği, adet kademeleri, firma adı. Oranlar yüzde (20 = %20).")]
    public object GetAssumptions()
    {
        var s = data.Read();
        var a = s.Workspace.Assumptions;
        return new
        {
            vat_percent = Views.R(a.VatRate * 100),
            margin_method = a.MarginMethod == Core.Models.MarginMethod.OnCost
                ? "maliyet üzerinden (fiyat = maliyet × (1 + marj))"
                : "satış fiyatı üzerinden (fiyat = maliyet ÷ (1 − marj))",
            hidden_cost_percent = Views.R(a.HiddenCostRate * 100),
            usd_try = a.UsdTry,
            usd_try_date = a.UsdTryDate,
            usd_try_stale = s.Workspace.IsRateStale,
            free_shipping_threshold_incl_vat = a.FreeShippingThresholdInclVat,
            material_shipping_fee = a.MaterialShippingFee,
            minimum_margin_warning_percent = Views.R(a.MinimumMarginWarning * 100),
            price_age_warning_days = a.PriceAgeWarningDays,
            quantity_tiers = a.QuantityTiers.Values,
            company = Views.N(a.Company.Name),
            today = s.Workspace.Today,
            summary = $"KDV {TrFormat.Percent(a.VatRate)}, kur {TrFormat.Rate(a.UsdTry)} " +
                      $"({a.UsdTryDate?.ToString("dd.MM.yyyy") ?? "tarih bilinmiyor"}{(s.Workspace.IsRateStale ? ", GÜNCEL DEĞİL" : "")}).",
        };
    }

    // ------------------------------------------------------------------ yardımcılar

    internal static DiscountSetting Percent(decimal percent)
    {
        if (percent is < 0 or >= 100) throw new McpException("İskonto yüzdesi 0 ile 100 arasında olmalı (5 = %5).");
        return new DiscountSetting(DiscountMode.Percent, percent / 100m);
    }

    internal static object Page<T>(IReadOnlyList<T> items, int limit, int offset, Func<T, object> map)
    {
        limit = Math.Clamp(limit, 1, 500);
        offset = Math.Max(0, offset);
        var page = items.Skip(offset).Take(limit).Select(map).ToList();
        return new
        {
            total = items.Count,
            offset,
            items = page,
            more = offset + page.Count < items.Count ? $"{items.Count - offset - page.Count} kayıt daha var: offset={offset + page.Count}" : null,
        };
    }
}

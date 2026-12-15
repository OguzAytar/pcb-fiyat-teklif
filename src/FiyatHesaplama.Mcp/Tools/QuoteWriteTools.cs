using System.ComponentModel;
using System.Globalization;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Services;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace FiyatHesaplama.Mcp.Tools;

/// <summary>Teklif satırı girdisi.</summary>
public sealed record QuoteLineInput(
    [property: Description("Ürün adı ya da kimliği.")] string Product,
    [property: Description("Adet (kart).")] int Quantity,
    [property: Description("Satır iskontosu yüzdesi, KDV dahil birim fiyata (5 = %5).")] decimal? DiscountPercent = null,
    [property: Description("true: PDF'te ürünün altında adet–fiyat tablosu (toplama girmez).")] bool? IncludeTierTable = null,
    [property: Description("Satır notu (PDF'te görünür).")] string? Note = null);

/// <summary>Teklif yazan araçlar.</summary>
[McpServerToolType]
public sealed class QuoteWriteTools(McpData data)
{
    [McpServerTool(Name = "create_quote", Title = "Teklif oluştur", Destructive = false)]
    [Description("Taslak teklif oluşturur. Satırlar uygulamadaki hesapla fiyatlanır (her ürün kendi satır adediyle). Fiyatsız BOM " +
                 "satırı olan ürün varsa REDDEDER (fiyat olması gerekenden düşük çıkar); kullanıcı yine de isterse allow_unpriced: true. " +
                 "Taslakta fiyatlar canlıdır; müşteriye gönderilince change_quote_status ile 'sent' yapın, fiyatlar dondurulur.")]
    public WriteResult CreateQuote(
        [Description("Müşteri adı.")] string customer,
        [Description("Satırlar: [{\"product\": \"PLC 6-5 V01\", \"quantity\": 250, \"discount_percent\": 5}].")] QuoteLineInput[] lines,
        [Description("Teklif notu (PDF'te görünür).")] string? note = null,
        [Description("Geçerlilik tarihi, yyyy-MM-dd (boş = 30 gün).")] string? valid_until = null,
        [Description("Sepet geneli iskonto yüzdesi, ara toplama (KDV dahil).")] decimal? basket_discount_percent = null,
        [Description("true: fiyatsız BOM satırı olsa da oluştur (kullanıcı onayıyla).")] bool allow_unpriced = false,
        bool dry_run = false)
    {
        var args = new { customer, lines, note, valid_until, basket_discount_percent, allow_unpriced };
        return data.Write("create_quote", args, dry_run, s =>
        {
            if (string.IsNullOrWhiteSpace(customer)) throw new McpException("Müşteri adı gerekli.");
            if (lines is null || lines.Length == 0) throw new McpException("En az bir satır gerekli.");
            var quoteLines = lines.Select(l => Line(s, l)).ToList();

            var quote = s.Quotes.Create();
            s.Quotes.Update(quote.Id, q => q with
            {
                Customer = customer.Trim(),
                Note = note?.Trim() ?? "",
                ValidUntil = valid_until is null ? q.ValidUntil : Date(valid_until),
                BasketDiscount = basket_discount_percent is { } b ? ReadTools.Percent(b) : q.BasketDiscount,
                Lines = quoteLines,
            });
            var created = s.Quotes.Find(quote.Id)!;
            Check(s, created, allow_unpriced);

            var detail = Views.QuoteDetail(s, created);
            return ($"{created.Number} oluşturuldu: {created.Customer}, {created.Lines.Count} satır, " +
                    $"genel toplam {Views.Tl(detail.Totals.GrandTotalInclVat)} KDV dahil", detail);
        });
    }

    [McpServerTool(Name = "update_quote", Title = "Teklifi düzenle", Destructive = false)]
    [Description("Taslak teklifi düzenler (yalnızca draft). Verilen alanlar değişir. lines verilirse tüm satırlar onunla değişir; " +
                 "add_lines satır ekler; remove_line_ids satır siler (get_quote'taki line_id). Gönderilmiş teklif değişmez.")]
    public WriteResult UpdateQuote(
        [Description("Teklif numarası ya da kimliği.")] string quote,
        string? customer = null,
        string? note = null,
        [Description("yyyy-MM-dd.")] string? valid_until = null,
        [Description("Sepet iskontosu yüzdesi (0 = yok).")] decimal? basket_discount_percent = null,
        [Description("Tüm satırların yerine geçer.")] QuoteLineInput[]? lines = null,
        [Description("Eklenecek satırlar.")] QuoteLineInput[]? add_lines = null,
        [Description("Silinecek satır kimlikleri.")] string[]? remove_line_ids = null,
        bool allow_unpriced = false,
        bool dry_run = false)
    {
        var args = new { quote, customer, note, valid_until, basket_discount_percent, lines, add_lines, remove_line_ids, allow_unpriced };
        return data.Write("update_quote", args, dry_run, s =>
        {
            var q = Find.Quote(s, quote);
            if (!q.IsEditable)
                throw new McpException($"{q.Number} {QuoteWorkflow.DisplayName(q.Status)}: yalnızca taslak düzenlenebilir. " +
                                       "Değişiklik gerekiyorsa uygulamada 'Kopyala → yeni taslak' kullanın ya da create_quote ile yeni teklif açın.");

            var remove = (remove_line_ids ?? []).Select(id => Guid.TryParse(id, out var g)
                ? g : throw new McpException($"'{id}' bir satır kimliği değil.")).ToHashSet();
            var unknown = remove.Where(id => q.Lines.All(l => l.Id != id)).ToList();
            if (unknown.Count > 0) throw new McpException($"Teklifte olmayan satır: {string.Join(", ", unknown)}.");

            var newLines = lines is null ? q.Lines.Where(l => !remove.Contains(l.Id)).ToList() : lines.Select(l => Line(s, l)).ToList();
            newLines.AddRange((add_lines ?? []).Select(l => Line(s, l)));
            if (newLines.Count == 0) throw new McpException("Teklifte en az bir satır kalmalı.");

            s.Quotes.Update(q.Id, x => x with
            {
                Customer = customer?.Trim() ?? x.Customer,
                Note = note?.Trim() ?? x.Note,
                ValidUntil = valid_until is null ? x.ValidUntil : Date(valid_until),
                BasketDiscount = basket_discount_percent is { } b ? (b == 0 ? DiscountSetting.None : ReadTools.Percent(b)) : x.BasketDiscount,
                Lines = newLines,
            });
            var updated = s.Quotes.Find(q.Id)!;
            if (updated == q) return ($"{q.Number}: değişiklik yok.", Views.QuoteDetail(s, q));
            Check(s, updated, allow_unpriced);
            var detail = Views.QuoteDetail(s, updated);
            return ($"{updated.Number} güncellendi: {updated.Lines.Count} satır, genel toplam {Views.Tl(detail.Totals.GrandTotalInclVat)} KDV dahil", detail);
        });
    }

    [McpServerTool(Name = "change_quote_status", Title = "Teklif durumunu değiştir", Destructive = true)]
    [Description("Teklif durumunu ilerletir: draft → sent (fiyatlar DONDURULUR, sonra değiştirilemez) → approved (malzeme stoktan " +
                 "rezerve edilir) → produced (stok düşülür); cancelled her aşamadan (üretilmişse stok geri döner). Kullanıcının " +
                 "AÇIK onayı gerekir: confirm: true. Önce dry_run: true ile sonucu gösterin.")]
    public WriteResult ChangeQuoteStatus(
        [Description("Teklif numarası ya da kimliği.")] string quote,
        [Description("Yeni durum: sent, approved, produced, cancelled.")] string to,
        [Description("Kullanıcı bu geçişi onayladı.")] bool confirm = false,
        [Description("true: fiyatsız BOM satırı olsa da gönder (kullanıcı onayıyla).")] bool allow_unpriced = false,
        bool dry_run = false)
    {
        return data.Write("change_quote_status", new { quote, to, confirm, allow_unpriced }, dry_run, s =>
        {
            var q = Find.Quote(s, quote);
            var target = Find.Status(to);
            if (!QuoteWorkflow.CanTransition(q.Status, target))
            {
                var next = QuoteWorkflow.NextStep(q.Status);
                throw new McpException($"{q.Number} {QuoteWorkflow.DisplayName(q.Status)} durumunda; " +
                                       $"{QuoteWorkflow.DisplayName(target)} yapılamaz. Olası: " +
                                       (next is { } n ? $"{Views.Status(n)}, " : "") +
                                       (q.Status == QuoteStatus.Cancelled ? "yok (iptal edilen teklif açılamaz)." : "cancelled."));
            }

            var notes = new List<string>();
            if (q.Status == QuoteStatus.Draft && target == QuoteStatus.Sent)
            {
                var unpriced = s.Quotes.Price(q).Lines.Where(l => l.UnpricedBomLines > 0).ToList();
                if (unpriced.Count > 0 && !allow_unpriced)
                    throw new McpException("Fiyatsız BOM satırı olan ürünler var; gönderilince fiyat dondurulur ve düzeltilemez: " +
                                           string.Join("; ", unpriced.Select(l => $"{l.Values?.ProductName}: {l.UnpricedBomLines} satır")) +
                                           ". Önce fiyatları girin ya da kullanıcı onaylarsa allow_unpriced: true.");
                notes.Add("Fiyatlar ve varsayımlar bu anki değerleriyle donduruldu.");
            }
            if (target == QuoteStatus.Approved) notes.Add("Malzeme ihtiyacı stoktan rezerve edildi.");
            if (target == QuoteStatus.Produced)
            {
                var shortages = s.Quotes.ProductionShortages(q.Id);
                notes.Add("Üretim tüketimi stoktan düşüldü.");
                if (shortages.Count > 0)
                    notes.Add("Stok yetmeyen parçalar (stok eksiye düşer): " +
                              string.Join("; ", shortages.Take(20).Select(l => $"{l.Part.Key} {l.Net} eksik")));
            }
            if (target == QuoteStatus.Cancelled && q.Status == QuoteStatus.Produced) notes.Add("Üretim tüketimi ters kayıtla geri alındı.");

            if (!dry_run && !confirm)
                throw new McpException($"Kullanıcı onayı gerekli: '{q.Number} {QuoteWorkflow.DisplayName(q.Status)} → " +
                                       $"{QuoteWorkflow.DisplayName(target)}' yapılsın mı diye sorun; onaylarsa confirm: true ile çağırın.");

            var updated = s.Quotes.ChangeStatus(q.Id, target);
            var summary = $"{updated.Number}: {QuoteWorkflow.DisplayName(q.Status)} → {QuoteWorkflow.DisplayName(target)}" +
                          (notes.Count > 0 ? ". " + string.Join(" ", notes) : "");
            return (summary, Views.QuoteDetail(s, updated));
        });
    }

    [McpServerTool(Name = "export_quote_pdf", Title = "Teklif PDF'i", Destructive = false)]
    [Description("Müşteriye gidecek teklif PDF'ini üretir (maliyet ve kâr İÇERMEZ). Varsayılan yer: Belgeler\\Teklifler\\<numara> " +
                 "<müşteri>.pdf. Taslakta fiyatlar canlıdır; müşteriye gönderildiyse change_quote_status ile 'sent' yapılmalı.")]
    public object ExportQuotePdf(
        [Description("Teklif numarası ya da kimliği.")] string quote,
        [Description("PDF yolu (Belgeler, Masaüstü ya da İndirilenler altında). Boş = varsayılan.")] string? path = null,
        [Description("true: aynı adda dosya varsa üzerine yaz.")] bool overwrite = false)
    {
        var s = data.Read();
        var q = Find.Quote(s, quote);
        var fileName = DocumentExports.Safe(string.Join(" ", new[] { q.Number, q.Customer }.Where(x => !string.IsNullOrWhiteSpace(x)))) + ".pdf";
        var target = string.IsNullOrWhiteSpace(path)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Teklifler", fileName)
            : path;
        var full = data.CheckPath(target, "PDF");
        if (!full.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) full += ".pdf";
        if (File.Exists(full) && !overwrite)
            throw new McpException($"{full} zaten var. Üzerine yazmak için overwrite: true verin ya da başka yol seçin.");

        QuoteDocument document;
        try
        {
            document = QuoteDocument.FromQuote(s.Quotes.Price(q));
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException($"PDF oluşturulamadı: {ex.Message}");
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            data.Pdf.Write(document, s.Workspace.Assumptions.Company, full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpException($"PDF yazılamadı (dosya başka programda açık olabilir): {ex.Message}");
        }

        data.Record("export_quote_pdf", new { quote, path = full }, $"{q.Number} PDF'i oluşturuldu: {Path.GetFileName(full)}");
        return new
        {
            path = full,
            quote = q.Number,
            frozen = q.IsFrozen,
            note = q.IsEditable
                ? "Teklif hâlâ taslak: fiyatlar ürün/kur değişince değişir. Müşteriye gönderildiyse 'sent' yapın, fiyatlar sabitlensin."
                : null,
        };
    }

    // ------------------------------------------------------------------ yardımcılar

    private static QuoteLine Line(Session s, QuoteLineInput input)
    {
        if (input is null) throw new McpException("Boş satır.");
        var product = Find.Product(s, input.Product);
        if (input.Quantity <= 0) throw new McpException($"{product.Name}: adet 0'dan büyük olmalı.");
        return new QuoteLine
        {
            ProductId = product.Id,
            Quantity = input.Quantity,
            Discount = input.DiscountPercent is { } d && d != 0 ? ReadTools.Percent(d) : DiscountSetting.None,
            IncludeTierTable = input.IncludeTierTable ?? false,
            Note = input.Note?.Trim() ?? "",
        };
    }

    /// <summary>Hesaplanamayan satır her zaman, fiyatsız BOM satırı izin yoksa reddedilir (araç hata verince hiçbir şey yazılmaz).</summary>
    private static void Check(Session s, Quote quote, bool allowUnpriced)
    {
        var pricing = s.Quotes.Price(quote);
        var failed = pricing.Lines.Where(l => l.Error is not null).ToList();
        if (failed.Count > 0) throw new McpException("Hesaplanamayan satırlar var: " + string.Join(" ", failed.Select(l => l.Error)));

        var unpriced = pricing.Lines.Where(l => l.UnpricedBomLines > 0).ToList();
        if (unpriced.Count > 0 && !allowUnpriced)
            throw new McpException("Fiyatsız BOM satırı olan ürünler var; maliyete 0 girer ve teklif fiyatı olması gerekenden düşük çıkar: " +
                                   string.Join("; ", unpriced.Select(l => $"{l.Values?.ProductName}: {l.UnpricedBomLines} satır")) +
                                   ". `calculate_price` ile satırlara bakın, fiyatları `upsert_part` ile girin; kullanıcı yine de isterse allow_unpriced: true.");
    }

    private static DateOnly Date(string text) =>
        DateOnly.TryParseExact(text.Trim(), ["yyyy-MM-dd", "dd.MM.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new McpException($"'{text}' tarih değil; yyyy-MM-dd yazın.");
}

/// <summary>Stok hareketi yazan araç.</summary>
[McpServerToolType]
public sealed class StockWriteTools(McpData data)
{
    [McpServerTool(Name = "record_stock_movement", Title = "Stok hareketi", Destructive = false)]
    [Description("Stok hareketi ekler (hareketler silinmez; düzeltme yeni hareketle yapılır). kind: receipt (giriş/satın alma, adet " +
                 "pozitif), issue (çıkış, adet pozitif yazılır), count (sayım: quantity SAYILAN TOPLAM adettir, fark kadar düzeltme yazılır).")]
    public WriteResult RecordStockMovement(
        [Description("Parça: \"DEĞER|KILIF\", kimlik ya da Özdisan kodu.")] string part,
        [Description("receipt, issue ya da count.")] string kind,
        [Description("Adet (count'ta sayılan toplam).")] int quantity,
        [Description("Birim alış fiyatı, TRY KDV hariç (yalnızca receipt; bilgi amaçlı).")] decimal? unit_price = null,
        [Description("Kaynak: sipariş no, teklif no…")] string? source = null,
        string? note = null,
        bool dry_run = false)
    {
        return data.Write("record_stock_movement", new { part, kind, quantity, unit_price, source, note }, dry_run, s =>
        {
            var p = Find.Part(s, part);
            var stock = s.Inventory.StockOf(p.Id);
            var (movementKind, entered) = kind.Trim().ToLowerInvariant() switch
            {
                "receipt" or "giriş" or "giris" => (StockMovementKind.Receipt, quantity),
                "issue" or "çıkış" or "cikis" => (StockMovementKind.Issue, quantity),
                "count" or "sayım" or "sayim" => (StockMovementKind.CountAdjustment, quantity - stock),
                _ => throw new McpException("kind: receipt, issue ya da count olmalı."),
            };
            if (movementKind == StockMovementKind.CountAdjustment && quantity < 0) throw new McpException("Sayılan adet negatif olamaz.");
            if (movementKind == StockMovementKind.CountAdjustment && entered == 0)
                return ($"{p.Key}: stok zaten {stock}, düzeltme gerekmiyor.", new { part = p.Key, stock });

            var movement = StockMovement.Manual(s.Now, p.Id, movementKind, entered, unit_price, source ?? "", note ?? "");
            s.Inventory.Add([movement]);
            var after = s.Inventory.StockOf(p.Id);
            return ($"{p.Key}: {StockMovement.DisplayName(movementKind)} {movement.Quantity:+#;-#;0}, stok {stock} → {after}",
                new { part = p.Key, kind = StockMovement.DisplayName(movementKind), quantity = movement.Quantity, stock_before = stock, stock_after = after });
        });
    }
}

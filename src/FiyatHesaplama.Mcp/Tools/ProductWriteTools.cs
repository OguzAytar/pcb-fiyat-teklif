using System.ComponentModel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace FiyatHesaplama.Mcp.Tools;

/// <summary>Ürün (PCB kartı) ve BOM'a yazan araçlar. Ürün silme bilinçli olarak yok: arşivlenir.</summary>
[McpServerToolType]
public sealed class ProductWriteTools(McpData data)
{
    [McpServerTool(Name = "create_product", Title = "Ürün oluştur", Destructive = false)]
    [Description("Yeni ürün (PCB kartı) oluşturur. copy_from verilirse o ürünün girdileri ve BOM'u kopyalanır. Verilmeyen girdiler " +
                 "varsayılan kalır (marj %80, adet 20, diğerleri 0). BOM için sonra import_kicad_bom kullanın.")]
    public WriteResult CreateProduct(
        [Description("Ürün adı (benzersiz).")] string name,
        [Description("Kopyalanacak ürün (adı ya da kimliği).")] string? copy_from = null,
        [Description("Revizyon (ör. V01).")] string? revision = null,
        [Description("Sipariş adedi, kart.")] int? quantity = null,
        [Description("Kâr marjı yüzde (80 = %80).")] decimal? margin_percent = null,
        [Description("PCB birim fiyatı, USD/kart, KDV hariç.")] decimal? pcb_unit_price_usd = null,
        [Description("PCB sabit gider (stencil, kurulum), TRY/sipariş.")] decimal? pcb_fixed_cost = null,
        [Description("PCB kargo + gümrük, TRY/sipariş.")] decimal? pcb_shipping = null,
        [Description("Montaj / işçilik, TRY/kart.")] decimal? assembly_per_board = null,
        [Description("Test / programlama, TRY/kart.")] decimal? test_per_board = null,
        [Description("Eşleşmeyen malzemeler tahmini, TRY/kart.")] decimal? unmatched_estimate_per_board = null,
        [Description("Ambalaj + müşteriye kargo, TRY/kart.")] decimal? packaging_per_board = null,
        [Description("Malzeme kargosu elle, TRY/sipariş (verilirse ücretsiz kargo eşiği atlanır).")] decimal? material_shipping_manual = null,
        [Description("Ürün ekranındaki iskonto yüzdesi (5 = %5).")] decimal? discount_percent = null,
        bool dry_run = false)
    {
        var args = new
        {
            name,
            copy_from,
            revision,
            quantity,
            margin_percent,
            pcb_unit_price_usd,
            pcb_fixed_cost,
            pcb_shipping,
            assembly_per_board,
            test_per_board,
            unmatched_estimate_per_board,
            packaging_per_board,
            material_shipping_manual,
            discount_percent
        };
        return data.Write("create_product", args, dry_run, s =>
        {
            var trimmed = name?.Trim() ?? "";
            if (trimmed.Length == 0) throw new McpException("Ürün adı boş olamaz.");
            if (s.Workspace.Products.Any(p => Find.Same(p.Name, trimmed)))
                throw new McpException($"'{trimmed}' adında ürün zaten var. Başka ad verin ya da update_product kullanın.");

            Product created;
            if (!string.IsNullOrWhiteSpace(copy_from))
            {
                var source = Find.Product(s, copy_from);
                created = s.Workspace.DuplicateProduct(source.Id)!;
                s.Workspace.UpdateProduct(created.Id, p => p with { Inputs = p.Inputs with { Name = trimmed } });
            }
            else created = s.Workspace.AddProduct(trimmed);

            s.Workspace.UpdateProduct(created.Id, p => Apply(p, null, revision, quantity, margin_percent, pcb_unit_price_usd, pcb_fixed_cost,
                pcb_shipping, assembly_per_board, test_per_board, unmatched_estimate_per_board, packaging_per_board,
                material_shipping_manual, false, discount_percent));
            var product = s.Workspace.FindProduct(created.Id)!;
            return ($"{product.Name} oluşturuldu" + (copy_from is null ? "" : $" ({copy_from} kopyası, {product.Bom.Count} BOM satırı)"),
                Views.ProductDetail(s, product, null));
        });
    }

    [McpServerTool(Name = "update_product", Title = "Ürünü düzenle", Destructive = false)]
    [Description("Ürünün hesap girdilerini değiştirir; yalnızca verilen alanlar değişir. Değişiklik ürünü kullanan TASLAK tekliflerin " +
                 "fiyatını da değiştirir (gönderilmiş teklifler dondurulmuştur).")]
    public WriteResult UpdateProduct(
        [Description("Ürün adı ya da kimliği.")] string product,
        [Description("Yeni ad.")] string? name = null,
        string? revision = null,
        int? quantity = null,
        [Description("Kâr marjı yüzde (80 = %80).")] decimal? margin_percent = null,
        decimal? pcb_unit_price_usd = null,
        decimal? pcb_fixed_cost = null,
        decimal? pcb_shipping = null,
        decimal? assembly_per_board = null,
        decimal? test_per_board = null,
        decimal? unmatched_estimate_per_board = null,
        decimal? packaging_per_board = null,
        decimal? material_shipping_manual = null,
        [Description("true: elle malzeme kargosunu kaldır (eşik kuralı geri gelir).")] bool clear_material_shipping_manual = false,
        [Description("Ürün ekranındaki iskonto yüzdesi (0 = iskonto yok).")] decimal? discount_percent = null,
        bool dry_run = false)
    {
        var args = new
        {
            product,
            name,
            revision,
            quantity,
            margin_percent,
            pcb_unit_price_usd,
            pcb_fixed_cost,
            pcb_shipping,
            assembly_per_board,
            test_per_board,
            unmatched_estimate_per_board,
            packaging_per_board,
            material_shipping_manual,
            clear_material_shipping_manual,
            discount_percent
        };
        return data.Write("update_product", args, dry_run, s =>
        {
            var target = Find.Product(s, product);
            if (name is not null)
            {
                var trimmed = name.Trim();
                if (trimmed.Length == 0) throw new McpException("Ürün adı boş olamaz.");
                if (s.Workspace.Products.Any(p => p.Id != target.Id && Find.Same(p.Name, trimmed)))
                    throw new McpException($"'{trimmed}' adında başka bir ürün var.");
            }

            var before = s.Workspace.Price(target);
            s.Workspace.UpdateProduct(target.Id, p => Apply(p, name, revision, quantity, margin_percent, pcb_unit_price_usd, pcb_fixed_cost,
                pcb_shipping, assembly_per_board, test_per_board, unmatched_estimate_per_board, packaging_per_board,
                material_shipping_manual, clear_material_shipping_manual, discount_percent));
            var updated = s.Workspace.FindProduct(target.Id)!;
            if (updated == target) return ($"{target.Name}: değişiklik yok.", Views.ProductDetail(s, updated, null));

            var after = s.Workspace.Price(updated);
            var change = before.Cost is { } b && after.Cost is { } a
                ? $"; birim fiyat {Views.Tl(b.PriceInclVat)} → {Views.Tl(a.PriceInclVat)} KDV dahil"
                : "";
            return ($"{updated.Name} güncellendi{change}", Views.ProductDetail(s, updated, null));
        });
    }

    [McpServerTool(Name = "archive_product", Title = "Ürünü arşivle", Destructive = false)]
    [Description("Ürünü arşivler (listelerde gizlenir, silinmez; onu kullanan teklifler çalışır) ya da archived: false ile arşivden çıkarır. " +
                 "Ürün silme aracı bilinçli olarak yoktur.")]
    public WriteResult ArchiveProduct(
        [Description("Ürün adı ya da kimliği.")] string product,
        [Description("true: arşivle, false: arşivden çıkar.")] bool archived = true,
        bool dry_run = false)
    {
        return data.Write("archive_product", new { product, archived }, dry_run, s =>
        {
            var p = Find.Product(s, product);
            if (p.IsArchived == archived) return ($"{p.Name} zaten {(archived ? "arşivde" : "etkin")}.", Views.Product(s, p));
            s.Workspace.SetArchived(p.Id, archived);
            return ($"{p.Name} {(archived ? "arşivlendi" : "arşivden çıkarıldı")}", Views.Product(s, s.Workspace.FindProduct(p.Id)!));
        });
    }

    [McpServerTool(Name = "set_cost_free_lines", Title = "Maliyetsiz BOM satırları", Destructive = false)]
    [Description("BOM satırlarını maliyetsiz işaretler (test noktası, montaj deliği, fiducial…): maliyete, fiyatsız uyarılarına, " +
                 "malzeme ihtiyacına ve stoğa girmezler. refs ya da suggested: true (uygulamanın önerdiği satırlar) verin.")]
    public WriteResult SetCostFreeLines(
        [Description("Ürün adı ya da kimliği.")] string product,
        [Description("Referanslar, ör. [\"TP1\", \"TP2\", \"H1\"]. Satırın referanslarından biri eşleşirse satır değişir.")] string[]? refs = null,
        [Description("true: test noktası / montaj deliği gibi görünen tüm satırlar.")] bool suggested = false,
        [Description("true: maliyetsiz yap, false: maliyetli yap.")] bool cost_free = true,
        bool dry_run = false)
    {
        return data.Write("set_cost_free_lines", new { product, refs, suggested, cost_free }, dry_run, s =>
        {
            var p = Find.Product(s, product);
            var wanted = (refs ?? []).Select(r => r.Trim()).Where(r => r.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ids = p.Bom.Where(l => BomComparer.SplitRefs(l.Ref).Any(wanted.Contains)).Select(l => l.Id).ToHashSet();
            if (suggested) ids.UnionWith(CostFreeLines.Suggestions(p.Bom).Select(l => l.Id));
            if (ids.Count == 0)
                throw new McpException(suggested ? $"{p.Name}: maliyetsiz önerilecek satır yok." : $"{p.Name}: verilen referanslarla eşleşen BOM satırı yok.");

            var changed = p.Bom.Where(l => ids.Contains(l.Id) && l.IsCostFree != cost_free).ToList();
            s.Workspace.UpdateProduct(p.Id, x => x with
            {
                Bom = x.Bom.Select(l => ids.Contains(l.Id) ? l with { IsCostFree = cost_free } : l).ToList(),
            });
            var list = string.Join(", ", changed.Select(l => l.Ref));
            return (changed.Count == 0
                    ? $"{p.Name}: satırlar zaten {(cost_free ? "maliyetsiz" : "maliyetli")}."
                    : $"{p.Name}: {changed.Count} satır {(cost_free ? "maliyetsiz" : "maliyetli")} yapıldı ({list})",
                Views.Price(s, s.Workspace.Price(s.Workspace.FindProduct(p.Id)!)));
        });
    }

    [McpServerTool(Name = "import_kicad_bom", Title = "KiCad BOM içe aktar", Destructive = false)]
    [Description("KiCad BOM CSV dosyasını ürüne aktarır. VARSAYILAN ÖNİZLEMEDİR (dry_run: true): eklenen/çıkan/değişen satırları, " +
                 "kart başına malzeme farkını, eksik ve fiyatsız parçaları gösterir. Kullanıcı onaylarsa dry_run: false ile uygulayın. " +
                 "mode: update (ürünün BOM'u değişir) ya da new_revision (yeni revizyon olarak ayrı ürün; eski arşivlenebilir). " +
                 "Satır notları ve alternatif onayları korunur. Dosya Belgeler, Masaüstü ya da İndirilenler altında olmalı.")]
    public WriteResult ImportKiCadBom(
        [Description("Ürün adı ya da kimliği.")] string product,
        [Description("CSV dosyasının tam yolu.")] string csv_path,
        [Description("update ya da new_revision.")] string mode = "update",
        [Description("Revizyon adı (new_revision'da boşsa bir sonraki: V03 → V04; update'te verilirse ürünün revizyonu olur).")] string? revision = null,
        [Description("new_revision'da eski ürün arşivlensin mi.")] bool archive_old = true,
        [Description("Test noktası / montaj deliği gibi görünen satırlar maliyetsiz işaretlensin mi.")] bool mark_cost_free = true,
        [Description("Veritabanında hiç kaydı olmayan parçalar için fiyatsız kayıt açılsın mı (fiyat sonra upsert_part ile).")] bool create_missing_parts = false,
        [Description("Varsayılan true: yalnızca önizle.")] bool dry_run = true)
    {
        var args = new { product, csv_path, mode, revision, archive_old, mark_cost_free, create_missing_parts };
        return data.Write("import_kicad_bom", args, dry_run, s =>
        {
            var p = Find.Product(s, product);
            var path = data.CheckPath(csv_path, "BOM dosyası");
            if (!File.Exists(path)) throw new McpException($"Dosya yok: {path}");

            KiCadBomParseResult parsed;
            try
            {
                parsed = KiCadBomCsvParser.Parse(File.ReadAllText(path));
            }
            catch (IOException ex)
            {
                throw new McpException($"Dosya okunamadı: {ex.Message}");
            }
            if (parsed.Lines.Count == 0) throw new McpException("BOM okunamadı: " + string.Join(" ", parsed.Warnings));

            var comparison = BomComparer.Compare(p.Bom, parsed.Lines, s.Workspace.Catalog, p.Inputs.Quantity, s.Workspace.Assumptions.VatRate);
            var bom = BomSubstitutes.CarryOver(p.Bom, BomComparer.CarryNotes(p.Bom, parsed.Lines));

            Product target;
            string action;
            switch (mode.Trim().ToLowerInvariant())
            {
                case "update":
                    s.Workspace.UpdateProduct(p.Id, x => x with
                    {
                        Bom = bom,
                        Revision = string.IsNullOrWhiteSpace(revision) ? x.Revision : revision.Trim(),
                    });
                    target = s.Workspace.FindProduct(p.Id)!;
                    action = $"{p.Name} BOM'u güncellendi";
                    break;
                case "new_revision":
                    var next = string.IsNullOrWhiteSpace(revision) ? RevisionName.Next(p.Revision) : revision.Trim();
                    if (Find.Same(next, p.Revision)) throw new McpException($"Yeni revizyon mevcutla aynı ({next}).");
                    target = s.Workspace.AddRevision(p.Id, next, bom)!;
                    if (s.Workspace.Products.Any(x => x.Id != target.Id && Find.Same(x.Name, target.Name)))
                        throw new McpException($"'{target.Name}' adında ürün zaten var; başka revizyon adı verin.");
                    if (archive_old) s.Workspace.SetArchived(p.Id, true);
                    action = $"{target.Name} yeni revizyon olarak oluşturuldu" + (archive_old ? $", {p.Name} arşivlendi" : "");
                    break;
                default:
                    throw new McpException("mode 'update' ya da 'new_revision' olmalı.");
            }

            var summary = BomImportSummary.From(s.Workspace.Price(target).Bom);
            var markedRefs = new List<string>();
            if (mark_cost_free && summary.CostFreeSuggestions.Count > 0)
            {
                var ids = summary.CostFreeSuggestions.Select(l => l.Id).ToHashSet();
                markedRefs.AddRange(summary.CostFreeSuggestions.Select(l => l.Ref));
                s.Workspace.UpdateProduct(target.Id, x => x with
                {
                    Bom = x.Bom.Select(l => ids.Contains(l.Id) ? l with { IsCostFree = true } : l).ToList(),
                });
                target = s.Workspace.FindProduct(target.Id)!;
                summary = BomImportSummary.From(s.Workspace.Price(target).Bom);
            }

            var created = new List<string>();
            if (create_missing_parts)
            {
                var note = $"KiCad BOM'dan eklendi ({target.Name})";
                foreach (var missing in summary.Missing)
                {
                    s.Workspace.SavePart(missing.ToNewPart(note));
                    created.Add(missing.Key);
                }
                summary = BomImportSummary.From(s.Workspace.Price(target).Bom);
            }

            var details = new
            {
                product = target.Name,
                file = Path.GetFileName(path),
                added = comparison.Count(BomChangeKind.Added),
                removed = comparison.Count(BomChangeKind.Removed),
                changed = comparison.Count(BomChangeKind.Changed),
                quantity_changed = comparison.Count(BomChangeKind.QuantityChanged),
                unchanged = comparison.UnchangedCount,
                material_per_board_old = Views.R(comparison.OldMaterialPerBoard),
                material_per_board_new = Views.R(comparison.NewMaterialPerBoard),
                material_per_board_difference = Views.R(comparison.Difference),
                changes = comparison.Rows.Take(100).Select(r => new
                {
                    kind = r.Kind.ToString(),
                    r.Ref,
                    old = r.Old is { } o ? $"{o.Value} | {o.Package} × {o.Quantity}" : null,
                    @new = r.New is { } n ? $"{n.Value} | {n.Package} × {n.Quantity}" : null,
                }).ToList(),
                parse_warnings = Views.NonEmpty(parsed.Warnings),
                after_import = new
                {
                    lines = summary.LineCount,
                    priced = summary.PricedLineCount,
                    cost_free = summary.CostFreeLineCount,
                    unpriced = summary.UnpricedLineCount,
                    marked_cost_free = Views.NonEmpty(markedRefs),
                    missing_parts = Views.NonEmpty(summary.Missing.Select(m => m.Display).ToList()),
                    created_parts = Views.NonEmpty(created),
                    parts_without_price = Views.NonEmpty(summary.UnpricedRecords.Select(x => x.Key).ToList()),
                },
                pricing = Views.Price(s, s.Workspace.Price(target)),
            };
            var text = $"{action}: +{details.added} / −{details.removed} / ~{details.changed + details.quantity_changed} satır, " +
                       $"kart başına malzeme {Views.Tl(comparison.OldMaterialPerBoard)} → {Views.Tl(comparison.NewMaterialPerBoard)}; " +
                       $"{summary.UnpricedLineCount} fiyatsız satır";
            return (text, details);
        });
    }

    private static Product Apply(Product p, string? name, string? revision, int? quantity, decimal? marginPercent, decimal? pcbUsd,
        decimal? pcbFixed, decimal? pcbShipping, decimal? assembly, decimal? test, decimal? unmatched, decimal? packaging,
        decimal? manualShipping, bool clearManualShipping, decimal? discountPercent)
    {
        static decimal NonNegative(decimal v, string field) =>
            v >= 0 ? v : throw new McpException($"{field} negatif olamaz.");

        var i = p.Inputs;
        if (name is not null) i = i with { Name = name.Trim() };
        if (quantity is { } q) i = q > 0 ? i with { Quantity = q } : throw new McpException("Adet 0'dan büyük olmalı.");
        if (marginPercent is { } m) i = i with { Margin = m / 100m };
        if (pcbUsd is { } a) i = i with { PcbUnitPriceUsd = NonNegative(a, "PCB birim fiyatı") };
        if (pcbFixed is { } b) i = i with { PcbFixedCost = NonNegative(b, "PCB sabit gider") };
        if (pcbShipping is { } c) i = i with { PcbShipping = NonNegative(c, "PCB kargo") };
        if (assembly is { } d) i = i with { AssemblyPerBoard = NonNegative(d, "Montaj") };
        if (test is { } e) i = i with { TestPerBoard = NonNegative(e, "Test") };
        if (unmatched is { } f) i = i with { UnmatchedEstimatePerBoard = NonNegative(f, "Eşleşmeyen malzeme tahmini") };
        if (packaging is { } g) i = i with { PackagingPerBoard = NonNegative(g, "Ambalaj") };
        if (clearManualShipping) i = i with { MaterialShippingManual = null };
        if (manualShipping is { } h) i = i with { MaterialShippingManual = NonNegative(h, "Malzeme kargosu") };

        var result = p with { Inputs = i };
        if (revision is not null) result = result with { Revision = revision.Trim() };
        if (discountPercent is { } dp) result = result with { Discount = dp == 0 ? DiscountSetting.None : ReadTools.Percent(dp) };
        return result;
    }
}

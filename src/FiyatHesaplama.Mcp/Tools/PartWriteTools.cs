using System.ComponentModel;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Parts;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace FiyatHesaplama.Mcp.Tools;

/// <summary>Parça Veritabanı'na yazan araçlar.</summary>
[McpServerToolType]
public sealed class PartWriteTools(McpData data)
{
    [McpServerTool(Name = "upsert_part", Title = "Parça ekle / düzenle", Destructive = false)]
    [Description("Parça kaydı ekler ya da düzenler. 'part' verilirse o kayıt düzenlenir; verilmezse value + package anahtarının ana " +
                 "kaydı düzenlenir, yoksa yeni kayıt açılır. Yalnızca verilen alanlar değişir. Fiyat TRY/adet KDV hariç; fiyat " +
                 "değişince fiyat tarihi bugün olur. Fiyat uydurmayın: bilinmiyorsa kullanıcıya sorun.")]
    public WriteResult UpsertPart(
        [Description("Değer (BOM'daki Value, ör. \"10K\", \"STM32F103C8T6\"). Yeni kayıtta zorunlu.")] string? value = null,
        [Description("Kılıf (ör. R_0805, SOT-23). KiCad ayak izinden türetilir: \"Resistor_SMD:R_0805_2012Metric\" → R_0805.")] string? package = null,
        [Description("Düzenlenecek kayıt: \"DEĞER|KILIF\", kimlik ya da kod. Verilirse value/package yeni değer olur (anahtar değişir).")] string? part = null,
        [Description("Birim fiyat, TRY/adet, KDV hariç.")] decimal? unit_price = null,
        [Description("true: birim fiyatı ve kademeleri sil (parça fiyatsız olur).")] bool clear_price = false,
        [Description("Kademeli fiyatlar: \"1:0,85; 10:0,40; 100:0,25\" (adet:fiyat). Boş metin kademeleri siler.")] string? price_breaks = null,
        [Description("Özdisan stok kodu.")] string? ozdisan_code = null,
        [Description("Diğer tedarikçi kodları: \"LCSC: C25804; Mouser: 71-CRCW0805-10K\".")] string? supplier_codes = null,
        string? manufacturer = null,
        [Description("Üretici parça numarası (ör. MAX3485ESA+).")] string? manufacturer_part_number = null,
        string? description = null,
        [Description("Eşleşme türü: exact (Tam), approximate (Yaklaşık), estimated (Tahmini), none (belirtilmemiş).")] string? match_type = null,
        [Description("Minimum sipariş adedi (en az 1).")] int? minimum_order_quantity = null,
        [Description("Sipariş katı / paket adedi (en az 1).")] int? order_multiple = null,
        [Description("Kritik stok seviyesi; 0 ya da negatif = takip yok.")] int? critical_level = null,
        [Description("Raf / konum.")] string? location = null,
        string? note = null,
        string? tolerance = null,
        [Description("Güç / gerilim değeri (ör. 1/8W, 50V).")] string? rating = null,
        [Description("Eş değerler (aynı parçanın BOM'lardaki başka adları): \"ARTI; OK; MENU\". Boş metin hepsini siler.")] string? value_aliases = null,
        [Description("true: bu kılıftaki, başka kayda uymayan her BOM satırı bu kayda bağlanır (değeri işlev adı olan butonlar için).")] bool? match_any_value = null,
        [Description("true: yalnızca önizle, yazma.")] bool dry_run = false)
    {
        var args = new
        {
            value,
            package,
            part,
            unit_price,
            clear_price,
            price_breaks,
            ozdisan_code,
            supplier_codes,
            manufacturer,
            manufacturer_part_number,
            description,
            match_type,
            minimum_order_quantity,
            order_multiple,
            critical_level,
            location,
            note,
            tolerance,
            rating,
            value_aliases,
            match_any_value
        };

        return data.Write("upsert_part", args, dry_run, s =>
        {
            Part? existing;
            if (!string.IsNullOrWhiteSpace(part)) existing = Find.Part(s, part);
            else
            {
                if (string.IsNullOrWhiteSpace(value)) throw new McpException("Yeni parça için 'value' gerekli (ya da düzenlemek için 'part').");
                var key = PartKey.Create(value, package ?? "");
                existing = s.Workspace.Catalog.FindExact(key) is { } primary ? s.Workspace.FindPart(primary.Id) : null;
            }

            var p = existing ?? new Part { Value = value!.Trim(), Package = (package ?? "").Trim() };
            if (existing is not null && value is not null) p = p with { Value = value.Trim() };
            if (existing is not null && package is not null) p = p with { Package = package.Trim() };
            if (p.Value.Length == 0) throw new McpException("Değer boş olamaz.");

            if (clear_price) p = p with { UnitPrice = null, PriceBreaks = [] };
            if (unit_price is { } price)
            {
                if (price < 0) throw new McpException("Fiyat negatif olamaz.");
                p = p with { UnitPrice = price };
            }
            if (price_breaks is not null)
            {
                if (!PriceBreakText.TryParse(price_breaks, out var breaks, out var error))
                    throw new McpException($"Kademeli fiyat okunamadı: {error} Biçim: \"1:0,85; 10:0,40\".");
                p = p with { PriceBreaks = breaks };
            }
            if (supplier_codes is not null)
            {
                if (!SupplierCodeList.TryParse(supplier_codes, out var codes, out var error))
                    throw new McpException($"Tedarikçi kodları okunamadı: {error} Biçim: \"LCSC: C25804; Mouser: …\".");
                p = p with { SupplierCodes = codes };
            }
            if (ozdisan_code is not null) p = p with { OzdisanCode = ozdisan_code.Trim() };
            if (manufacturer is not null) p = p with { Manufacturer = manufacturer.Trim() };
            if (manufacturer_part_number is not null) p = p with { ManufacturerPartNumber = manufacturer_part_number.Trim() };
            if (description is not null) p = p with { Description = description.Trim() };
            if (match_type is not null) p = p with { MatchType = MatchType(match_type) };
            if (minimum_order_quantity is { } moq)
                p = moq >= 1 ? p with { MinimumOrderQuantity = moq } : throw new McpException("Minimum sipariş adedi en az 1 olmalı.");
            if (order_multiple is { } multiple)
                p = multiple >= 1 ? p with { OrderMultiple = multiple } : throw new McpException("Sipariş katı en az 1 olmalı.");
            if (critical_level is { } critical) p = p with { CriticalLevel = critical > 0 ? critical : null };
            if (location is not null) p = p with { Location = location.Trim() };
            if (note is not null) p = p with { Note = note.Trim() };
            if (tolerance is not null) p = p with { Tolerance = tolerance.Trim() };
            if (rating is not null) p = p with { Rating = rating.Trim() };
            if (value_aliases is not null) p = p with { ValueAliases = ValueAliasList.Parse(value_aliases).Without(p.Value) };
            if (match_any_value is { } any) p = p with { MatchAnyValue = any };

            if (existing is not null && existing == p) return ($"{p.Key}: değişiklik yok.", Views.PartDetail(s, existing));

            s.Workspace.SavePart(p);
            var saved = s.Workspace.FindPart(p.Id)!;
            var priceText = saved.HasPrice
                ? saved.PriceBreaks.Count > 0 ? $"kademeli fiyat {PriceBreakText.Format(saved.PriceBreaks)}" : $"fiyat {TrFormat.UnitPrice(saved.UnitPrice!.Value)} TL"
                : "fiyatsız";
            var summary = existing is null
                ? $"{saved.Key} eklendi ({priceText})" + (saved.IsPrimary ? "" : "; aynı anahtarda ana kayıt olduğu için alternatif olarak")
                : $"{saved.Key} güncellendi ({priceText})" + PriceChange(existing, saved);
            return (summary, Views.PartDetail(s, saved));
        });
    }

    [McpServerTool(Name = "set_supplier_price", Title = "Tedarikçi fiyatı gir", Destructive = false)]
    [Description("Parçaya bir tedarikçinin fiyatını girer (TRY ya da USD; tarih bugün olur). use_for_cost: true ise maliyet bu " +
                 "tedarikçinin fiyatından hesaplanır (USD ise güncel kurla TL'ye çevrilir). remove: true tedarikçi fiyatını siler.")]
    public WriteResult SetSupplierPrice(
        [Description("Parça: \"DEĞER|KILIF\", kimlik ya da kod.")] string part,
        [Description("Tedarikçi adı (ör. Özdisan, LCSC, Mouser, Digikey).")] string supplier,
        [Description("Birim fiyat, KDV hariç (remove ile gerekmez).")] decimal? price = null,
        [Description("TRY ya da USD.")] string currency = "TRY",
        [Description("true: maliyette bu tedarikçi kullanılsın; false: kullanılmasın; boş: değişmesin.")] bool? use_for_cost = null,
        [Description("true: bu tedarikçinin fiyatını sil.")] bool remove = false,
        bool dry_run = false)
    {
        return data.Write("set_supplier_price", new { part, supplier, price, currency, use_for_cost, remove }, dry_run, s =>
        {
            var p = Find.Part(s, part);
            var name = supplier?.Trim() ?? "";
            if (!SupplierPriceList.IsValidSupplierName(name)) throw new McpException($"'{supplier}' geçerli bir tedarikçi adı değil.");

            if (remove)
            {
                if (p.SupplierPrices.Find(name) is null) throw new McpException($"{p.Key}: '{name}' fiyatı yok.");
                p = p with
                {
                    SupplierPrices = p.SupplierPrices.Without(name),
                    CostSupplier = SupplierPriceList.SameSupplier(p.CostSupplier ?? "", name) ? null : p.CostSupplier,
                };
            }
            else
            {
                if (price is not { } value || value < 0) throw new McpException("Fiyat gerekli ve negatif olamaz.");
                var cur = currency.Trim().ToUpperInvariant() switch
                {
                    "TRY" or "TL" => PriceCurrency.TRY,
                    "USD" or "$" => PriceCurrency.USD,
                    _ => throw new McpException("Para birimi TRY ya da USD olmalı."),
                };
                p = p with { SupplierPrices = p.SupplierPrices.With(new SupplierPrice(name, value, cur, null)) };
                if (use_for_cost == true) p = p with { CostSupplier = name };
            }
            if (use_for_cost == false && SupplierPriceList.SameSupplier(p.CostSupplier ?? "", name)) p = p with { CostSupplier = null };

            s.Workspace.SavePart(p);
            var saved = s.Workspace.FindPart(p.Id)!;
            var cost = s.Workspace.Catalog.FindById(saved.Id)?.UnitPrice;
            var summary = remove
                ? $"{saved.Key}: {name} fiyatı silindi"
                : $"{saved.Key}: {name} fiyatı {price} {currency.ToUpperInvariant()}" +
                  (saved.CostSupplier is not null && SupplierPriceList.SameSupplier(saved.CostSupplier, name) ? ", maliyette kullanılıyor" : "");
            if (cost is { } c) summary += $" (maliyetteki birim fiyat {TrFormat.UnitPrice(c)} TL)";
            return (summary, Views.PartDetail(s, saved));
        });
    }

    [McpServerTool(Name = "delete_part", Title = "Parça sil", Destructive = true)]
    [Description("Parça kaydını siler. Bir BOM satırında kullanılıyorsa ya da stok geçmişi varsa REDDEDER. Silmeden önce " +
                 "kullanıcının açık onayını alın ve confirm: true verin. Önce dry_run: true ile neyin silineceğini gösterin.")]
    public WriteResult DeletePart(
        [Description("Parça: \"DEĞER|KILIF\", kimlik ya da kod.")] string part,
        [Description("Kullanıcı silmeyi onayladı.")] bool confirm = false,
        bool dry_run = false)
    {
        return data.Write("delete_part", new { part, confirm }, dry_run, s =>
        {
            var p = Find.Part(s, part);
            var usage = s.Workspace.UsageOf(p);
            if (usage > 0 && s.Workspace.Catalog.IsPrimaryOfKey(p))
                throw new McpException($"{p.Key} {usage} BOM satırında kullanılıyor; silinemez. Satırlar fiyatsız kalırdı. " +
                                       "Kullanıldığı ürünler için `get_part`'a bakın.");
            if (s.Inventory.PartsWithHistory.Contains(p.Id))
                throw new McpException($"{p.Key} için stok hareketleri var (stok: {s.Inventory.StockOf(p.Id)}); silinemez.");
            if (!dry_run && !confirm)
                throw new McpException($"Silmek için kullanıcı onayı gerekli: kullanıcıya '{p.Key}' silinsin mi diye sorun, onaylarsa confirm: true ile çağırın.");

            s.Workspace.DeletePart(p.Id);
            return ($"{p.Key} silindi", new { id = p.Id, key = p.Key });
        });
    }

    internal static PartMatchType MatchType(string text) => text.Trim().ToLowerInvariant() switch
    {
        "exact" or "tam" => PartMatchType.Exact,
        "approximate" or "yaklaşık" or "yaklasik" => PartMatchType.Approximate,
        "estimated" or "tahmini" => PartMatchType.Estimated,
        "none" or "yok" or "" => PartMatchType.None,
        _ => throw new McpException($"'{text}' bir eşleşme türü değil: exact, approximate, estimated, none."),
    };

    private static string PriceChange(Part before, Part after)
    {
        if (before.UnitPrice == after.UnitPrice || after.PriceBreaks.Count > 0) return "";
        var from = before.UnitPrice is { } b ? TrFormat.UnitPrice(b) : "yok";
        return $"; eski fiyat {from}";
    }
}

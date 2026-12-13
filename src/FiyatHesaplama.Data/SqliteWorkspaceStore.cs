using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using Microsoft.Data.Sqlite;
using static FiyatHesaplama.Data.DbConvert;

namespace FiyatHesaplama.Data;

/// <summary>Ürün, BOM, parça ve varsayımların SQLite deposu.</summary>
public sealed class SqliteWorkspaceStore(SqliteDatabase database) : IWorkspaceStore
{
    public WorkspaceData Load()
    {
        using var c = database.Open();
        return new WorkspaceData(LoadAssumptions(c), LoadProducts(c), LoadParts(c));
    }

    public void SaveAssumptions(Assumptions a) => database.InTransaction((c, tx) => WriteAssumptions(c, tx, a));

    public void SaveProduct(Product product) => database.InTransaction((c, tx) => WriteProduct(c, tx, product));

    public void DeleteProduct(Guid productId) =>
        database.InTransaction((c, tx) => Exec(c, tx, "DELETE FROM products WHERE id = $id", ("$id", productId.ToString())));

    public void SavePart(Part part) => database.InTransaction((c, tx) => WritePart(c, tx, part));

    public void DeletePart(Guid partId) =>
        database.InTransaction((c, tx) => Exec(c, tx, "DELETE FROM part_alternatives WHERE part_id = $id OR alternative_id = $id; DELETE FROM parts WHERE id = $id",
            ("$id", partId.ToString())));

    public void ReplaceAll(WorkspaceData data) => database.InTransaction((c, tx) =>
    {
        Exec(c, tx, "DELETE FROM products; DELETE FROM parts; DELETE FROM part_alternatives;");   // BOM ve kademeler CASCADE ile silinir
        WriteAssumptions(c, tx, data.Assumptions);
        foreach (var product in data.Products) WriteProduct(c, tx, product);
        foreach (var part in data.Parts) WritePart(c, tx, part);
    });

    // ---------------------------------------------------------------- okuma

    private static Assumptions LoadAssumptions(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM settings WHERE id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return Assumptions.Default;
        var d = Assumptions.Default;   // NULL sütun = varsayılan (migration 4 öncesi kayıt)

        return new Assumptions
        {
            VatRate = ReadDecimal(r, "vat_rate"),
            MarginMethod = ReadEnum<MarginMethod>(r, "margin_method"),
            HiddenCostRate = ReadDecimal(r, "hidden_cost_rate"),
            UsdTry = ReadDecimal(r, "usd_try"),
            FreeShippingThresholdInclVat = ReadDecimal(r, "free_shipping_threshold"),
            MaterialShippingFee = ReadDecimal(r, "material_shipping_fee"),
            MinimumMarginWarning = ReadDecimal(r, "minimum_margin_warning"),
            UsdTryDate = ReadNullableDate(r, "usd_try_date"),
            RateKind = ReadNullableString(r, "rate_kind") is { } kind ? Enum.Parse<ExchangeRateKind>(kind) : d.RateKind,
            PriceAgeWarningDays = ReadNullableInt(r, "price_age_days") ?? d.PriceAgeWarningDays,
            RateAgeWarningDays = ReadNullableInt(r, "rate_age_days") ?? d.RateAgeWarningDays,
            ShowQuantityTable = (ReadNullableInt(r, "show_quantity_table") ?? 0) != 0,
            QuantityTiers = QuantityTiers.TryParse(ReadNullableString(r, "quantity_tiers"), out var tiers, out _) ? tiers : d.QuantityTiers,
            BackupKeepCount = ReadNullableInt(r, "backup_keep") ?? d.BackupKeepCount,
            Company = new CompanyProfile(
                ReadNullableString(r, "company_name") ?? "", ReadNullableString(r, "company_address") ?? "",
                ReadNullableString(r, "company_contact") ?? "", ReadNullableString(r, "company_tax") ?? "",
                ReadNullableString(r, "quote_footer") ?? ""),
        };
    }

    private static List<Product> LoadProducts(SqliteConnection c)
    {
        var bomByProduct = LoadBomLines(c);
        var products = new List<Product>();

        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM products ORDER BY sort_order, name";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = ReadGuid(r, "id");
            products.Add(new Product
            {
                Id = id,
                SortOrder = ReadInt(r, "sort_order"),
                Revision = ReadString(r, "revision"),
                IsArchived = ReadInt(r, "is_archived") != 0,
                Inputs = new ProductInputs
                {
                    Name = ReadString(r, "name"),
                    Margin = ReadDecimal(r, "margin"),
                    Quantity = ReadInt(r, "quantity"),
                    PcbUnitPriceUsd = ReadDecimal(r, "pcb_unit_price_usd"),
                    PcbFixedCost = ReadDecimal(r, "pcb_fixed_cost"),
                    PcbShipping = ReadDecimal(r, "pcb_shipping"),
                    AssemblyPerBoard = ReadDecimal(r, "assembly_per_board"),
                    TestPerBoard = ReadDecimal(r, "test_per_board"),
                    UnmatchedEstimatePerBoard = ReadDecimal(r, "unmatched_estimate"),
                    PackagingPerBoard = ReadDecimal(r, "packaging_per_board"),
                    MaterialShippingManual = ReadNullableDecimal(r, "material_shipping_manual"),
                },
                Discount = new DiscountSetting(ReadEnum<DiscountMode>(r, "discount_mode"), ReadDecimal(r, "discount_value")),
                Bom = bomByProduct.GetValueOrDefault(id) ?? [],
            });
        }
        return products;
    }

    private static Dictionary<Guid, List<BomLine>> LoadBomLines(SqliteConnection c)
    {
        var result = new Dictionary<Guid, List<BomLine>>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM bom_lines ORDER BY product_id, sort_order";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var productId = ReadGuid(r, "product_id");
            if (!result.TryGetValue(productId, out var lines)) result[productId] = lines = [];
            lines.Add(new BomLine
            {
                Id = ReadGuid(r, "id"),
                Number = ReadString(r, "number"),
                Ref = ReadString(r, "ref"),
                Value = ReadString(r, "value"),
                Footprint = ReadString(r, "footprint"),
                QuantityPerBoard = ReadInt(r, "quantity_per_board"),
                Note = ReadString(r, "note"),
                SubstitutePartId = ReadNullableGuid(r, "substitute_part_id"),
                IsCostFree = ReadInt(r, "is_cost_free") != 0,
            });
        }
        return result;
    }

    private static List<Part> LoadParts(SqliteConnection c)
    {
        var links = new Dictionary<Guid, List<Guid>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT part_id, alternative_id FROM part_alternatives";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var partId = ReadGuid(r, "part_id");
                if (!links.TryGetValue(partId, out var list)) links[partId] = list = [];
                list.Add(ReadGuid(r, "alternative_id"));
            }
        }

        var breaks = new Dictionary<Guid, List<PriceBreak>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM part_price_breaks ORDER BY part_id, min_quantity";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var partId = ReadGuid(r, "part_id");
                if (!breaks.TryGetValue(partId, out var list)) breaks[partId] = list = [];
                list.Add(new PriceBreak(ReadInt(r, "min_quantity"), ReadDecimal(r, "unit_price")));
            }
        }

        var parts = new List<Part>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM parts ORDER BY value, package";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = ReadGuid(r, "id");
                parts.Add(new Part
                {
                    Id = id,
                    Value = ReadString(r, "value"),
                    Package = ReadString(r, "package"),
                    OzdisanCode = ReadString(r, "ozdisan_code"),
                    Manufacturer = ReadString(r, "manufacturer"),
                    Description = ReadString(r, "description"),
                    UnitPrice = ReadNullableDecimal(r, "unit_price"),
                    PriceDate = ReadNullableDate(r, "price_date"),
                    MatchType = ReadEnum<PartMatchType>(r, "match_type"),
                    MinimumOrderQuantity = ReadInt(r, "moq"),
                    OrderMultiple = ReadInt(r, "order_multiple"),
                    CriticalLevel = ReadNullableInt(r, "critical_level"),
                    Location = ReadString(r, "location"),
                    Note = ReadString(r, "note"),
                    PriceBreaks = breaks.GetValueOrDefault(id) ?? [],
                    ManufacturerPartNumber = ReadString(r, "mpn"),
                    Tolerance = ReadString(r, "tolerance"),
                    Rating = ReadString(r, "rating"),
                    IsPrimary = ReadInt(r, "is_primary") != 0,
                    SupplierCodes = SupplierCodeList.ParseOrEmpty(ReadString(r, "supplier_codes")),
                    SupplierPrices = SupplierPriceList.FromStorage(ReadString(r, "supplier_prices")),
                    CostSupplier = ReadNullableString(r, "cost_supplier") is { Length: > 0 } cost ? cost : null,
                    ValueAliases = ValueAliasList.Parse(ReadString(r, "value_aliases")),
                    MatchAnyValue = ReadInt(r, "match_any_value") != 0,
                    LinkedAlternativeIds = (IReadOnlyList<Guid>?)links.GetValueOrDefault(id) ?? [],
                });
            }
        }
        return parts;
    }

    // ---------------------------------------------------------------- yazma

    private static void WriteAssumptions(SqliteConnection c, SqliteTransaction tx, Assumptions a) => Exec(c, tx,
        """
        INSERT INTO settings (id, vat_rate, margin_method, hidden_cost_rate, usd_try,
                              free_shipping_threshold, material_shipping_fee, minimum_margin_warning,
                              usd_try_date, rate_kind, price_age_days, rate_age_days, show_quantity_table,
                              quantity_tiers, backup_keep, company_name, company_address, company_contact,
                              company_tax, quote_footer)
        VALUES (1, $vat, $method, $hidden, $usd, $threshold, $fee, $minMargin,
                $usdDate, $rateKind, $priceAge, $rateAge, $showTable, $tiers, $backupKeep,
                $coName, $coAddress, $coContact, $coTax, $footer)
        ON CONFLICT(id) DO UPDATE SET
            vat_rate = excluded.vat_rate, margin_method = excluded.margin_method,
            hidden_cost_rate = excluded.hidden_cost_rate, usd_try = excluded.usd_try,
            free_shipping_threshold = excluded.free_shipping_threshold,
            material_shipping_fee = excluded.material_shipping_fee,
            minimum_margin_warning = excluded.minimum_margin_warning,
            usd_try_date = excluded.usd_try_date, rate_kind = excluded.rate_kind,
            price_age_days = excluded.price_age_days, rate_age_days = excluded.rate_age_days,
            show_quantity_table = excluded.show_quantity_table, quantity_tiers = excluded.quantity_tiers,
            backup_keep = excluded.backup_keep, company_name = excluded.company_name,
            company_address = excluded.company_address, company_contact = excluded.company_contact,
            company_tax = excluded.company_tax, quote_footer = excluded.quote_footer
        """,
        ("$vat", Decimal(a.VatRate)), ("$method", a.MarginMethod.ToString()), ("$hidden", Decimal(a.HiddenCostRate)),
        ("$usd", Decimal(a.UsdTry)), ("$threshold", Decimal(a.FreeShippingThresholdInclVat)),
        ("$fee", Decimal(a.MaterialShippingFee)), ("$minMargin", Decimal(a.MinimumMarginWarning)),
        ("$usdDate", NullableDate(a.UsdTryDate)), ("$rateKind", a.RateKind.ToString()),
        ("$priceAge", a.PriceAgeWarningDays), ("$rateAge", a.RateAgeWarningDays),
        ("$showTable", a.ShowQuantityTable ? 1 : 0), ("$tiers", a.QuantityTiers.ToString()),
        ("$backupKeep", a.BackupKeepCount),
        ("$coName", a.Company.Name), ("$coAddress", a.Company.Address), ("$coContact", a.Company.Contact),
        ("$coTax", a.Company.TaxInfo), ("$footer", a.Company.QuoteFooter));

    private static void WriteProduct(SqliteConnection c, SqliteTransaction tx, Product p)
    {
        var i = p.Inputs;
        Exec(c, tx,
            """
            INSERT OR REPLACE INTO products (id, sort_order, name, revision, margin, quantity, pcb_unit_price_usd,
                pcb_fixed_cost, pcb_shipping, assembly_per_board, test_per_board, unmatched_estimate,
                packaging_per_board, material_shipping_manual, discount_mode, discount_value, is_archived)
            VALUES ($id, $sort, $name, $rev, $margin, $qty, $pcbUsd, $pcbFixed, $pcbShip, $assembly, $test,
                $unmatched, $packaging, $manualShip, $discMode, $discValue, $archived)
            """,
            ("$id", p.Id.ToString()), ("$sort", p.SortOrder), ("$name", i.Name), ("$rev", p.Revision),
            ("$margin", Decimal(i.Margin)), ("$qty", i.Quantity), ("$pcbUsd", Decimal(i.PcbUnitPriceUsd)),
            ("$pcbFixed", Decimal(i.PcbFixedCost)), ("$pcbShip", Decimal(i.PcbShipping)),
            ("$assembly", Decimal(i.AssemblyPerBoard)), ("$test", Decimal(i.TestPerBoard)),
            ("$unmatched", Decimal(i.UnmatchedEstimatePerBoard)), ("$packaging", Decimal(i.PackagingPerBoard)),
            ("$manualShip", NullableDecimal(i.MaterialShippingManual)),
            ("$discMode", p.Discount.Mode.ToString()), ("$discValue", Decimal(p.Discount.Value)),
            ("$archived", p.IsArchived ? 1 : 0));

        // BOM her kayıtta bütün olarak yeniden yazılır (sıra = liste sırası). Küçük listeler için en basit ve güvenli yol.
        Exec(c, tx, "DELETE FROM bom_lines WHERE product_id = $id", ("$id", p.Id.ToString()));
        for (var n = 0; n < p.Bom.Count; n++)
        {
            var l = p.Bom[n];
            Exec(c, tx,
                """
                INSERT INTO bom_lines (id, product_id, sort_order, number, ref, value, footprint, quantity_per_board, note, substitute_part_id, is_cost_free)
                VALUES ($id, $product, $sort, $number, $ref, $value, $footprint, $qty, $note, $substitute, $costFree)
                """,
                ("$id", l.Id.ToString()), ("$product", p.Id.ToString()), ("$sort", n), ("$number", l.Number),
                ("$ref", l.Ref), ("$value", l.Value), ("$footprint", l.Footprint),
                ("$qty", l.QuantityPerBoard), ("$note", l.Note), ("$substitute", l.SubstitutePartId?.ToString()),
                ("$costFree", l.IsCostFree ? 1 : 0));
        }
    }

    private static void WritePart(SqliteConnection c, SqliteTransaction tx, Part p)
    {
        Exec(c, tx,
            """
            INSERT OR REPLACE INTO parts (id, value, package, ozdisan_code, manufacturer, description,
                unit_price, match_type, moq, order_multiple, note, critical_level, location, price_date,
                mpn, tolerance, rating, is_primary, supplier_codes, supplier_prices, cost_supplier, value_aliases, match_any_value)
            VALUES ($id, $value, $package, $code, $manufacturer, $description, $price, $match, $moq, $multiple, $note,
                $critical, $location, $priceDate, $mpn, $tolerance, $rating, $primary, $supplierCodes, $supplierPrices, $costSupplier, $aliases, $anyValue)
            """,
            ("$id", p.Id.ToString()), ("$value", p.Value), ("$package", p.Package), ("$code", p.OzdisanCode),
            ("$manufacturer", p.Manufacturer), ("$description", p.Description),
            ("$price", NullableDecimal(p.UnitPrice)), ("$match", p.MatchType.ToString()),
            ("$moq", p.MinimumOrderQuantity), ("$multiple", p.OrderMultiple), ("$note", p.Note),
            ("$critical", p.CriticalLevel), ("$location", p.Location), ("$priceDate", NullableDate(p.PriceDate)),
            ("$mpn", p.ManufacturerPartNumber), ("$tolerance", p.Tolerance), ("$rating", p.Rating), ("$primary", p.IsPrimary ? 1 : 0),
            ("$supplierCodes", p.SupplierCodes.ToString()), ("$supplierPrices", p.SupplierPrices.ToStorage()),
            ("$costSupplier", (object?)p.CostSupplier ?? DBNull.Value),
            ("$aliases", p.ValueAliases.ToString()), ("$anyValue", p.MatchAnyValue ? 1 : 0));

        // Elle bağlar bu parçanın tarafında tutulur; karşı taraftakiler (alternative_id = bu) karşı parçanındır.
        Exec(c, tx, "DELETE FROM part_alternatives WHERE part_id = $id", ("$id", p.Id.ToString()));
        foreach (var alt in p.LinkedAlternativeIds.Distinct())
            Exec(c, tx, "INSERT INTO part_alternatives (part_id, alternative_id) VALUES ($id, $alt)",
                ("$id", p.Id.ToString()), ("$alt", alt.ToString()));

        Exec(c, tx, "DELETE FROM part_price_breaks WHERE part_id = $id", ("$id", p.Id.ToString()));
        foreach (var b in p.PriceBreaks)
            Exec(c, tx, "INSERT INTO part_price_breaks (part_id, min_quantity, unit_price) VALUES ($id, $min, $price)",
                ("$id", p.Id.ToString()), ("$min", b.MinQuantity), ("$price", Decimal(b.UnitPrice)));
    }
}

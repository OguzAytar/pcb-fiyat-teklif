using System.Globalization;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using Microsoft.Data.Sqlite;
using static FiyatHesaplama.Data.DbConvert;

namespace FiyatHesaplama.Data;

/// <summary>Tekliflerin SQLite deposu. Teklif, satırları ve snapshot'ı her kayıtta bütün olarak yazılır.</summary>
public sealed class SqliteQuoteStore(SqliteDatabase database) : IQuoteStore
{
    private const string DateFormat = "yyyy-MM-dd";

    public IReadOnlyList<Quote> LoadQuotes()
    {
        using var c = database.Open();
        var lines = LoadLines(c);
        var tiers = LoadTiers(c);
        var substitutions = LoadSubstitutions(c);
        var quotes = new List<Quote>();

        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM quotes ORDER BY date DESC, number DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = ReadGuid(r, "id");
            var quoteLines = (lines.GetValueOrDefault(id) ?? [])
                .Select(l => substitutions.TryGetValue(l.Line.Id, out var subs) ? l with { Line = l.Line with { Substitutions = subs } } : l)
                .ToList();
            quotes.Add(new Quote
            {
                Id = id,
                Number = ReadString(r, "number"),
                Customer = ReadString(r, "customer"),
                Date = ReadDate(r, "date")!.Value,
                ValidUntil = ReadDate(r, "valid_until"),
                Note = ReadString(r, "note"),
                Status = ReadEnum<QuoteStatus>(r, "status"),
                BasketDiscount = new DiscountSetting(
                    ReadEnum<DiscountMode>(r, "basket_discount_mode"), ReadDecimal(r, "basket_discount_value")),
                Lines = quoteLines.Select(l => l.Line).ToList(),
                Snapshot = ReadSnapshot(r, quoteLines, tiers),
            });
        }
        return quotes;
    }

    public void SaveQuote(Quote q) => database.InTransaction((c, tx) =>
    {
        var s = q.Snapshot;
        var a = s?.Assumptions;
        Exec(c, tx,
            """
            INSERT OR REPLACE INTO quotes (id, number, customer, date, valid_until, note, status,
                basket_discount_mode, basket_discount_value, snapshot_at, snap_vat_rate, snap_margin_method,
                snap_hidden_cost_rate, snap_usd_try, snap_free_shipping, snap_shipping_fee, snap_minimum_margin)
            VALUES ($id, $number, $customer, $date, $validUntil, $note, $status, $bdMode, $bdValue, $snapAt,
                $vat, $method, $hidden, $usd, $threshold, $fee, $minMargin)
            """,
            ("$id", q.Id.ToString()), ("$number", q.Number), ("$customer", q.Customer),
            ("$date", q.Date.ToString(DateFormat, CultureInfo.InvariantCulture)),
            ("$validUntil", q.ValidUntil?.ToString(DateFormat, CultureInfo.InvariantCulture)),
            ("$note", q.Note), ("$status", q.Status.ToString()),
            ("$bdMode", q.BasketDiscount.Mode.ToString()), ("$bdValue", Decimal(q.BasketDiscount.Value)),
            ("$snapAt", s?.TakenAt.ToString("O", CultureInfo.InvariantCulture)),
            ("$vat", NullableDecimal(a?.VatRate)), ("$method", a?.MarginMethod.ToString()),
            ("$hidden", NullableDecimal(a?.HiddenCostRate)), ("$usd", NullableDecimal(a?.UsdTry)),
            ("$threshold", NullableDecimal(a?.FreeShippingThresholdInclVat)),
            ("$fee", NullableDecimal(a?.MaterialShippingFee)), ("$minMargin", NullableDecimal(a?.MinimumMarginWarning)));

        Exec(c, tx, "DELETE FROM quote_lines WHERE quote_id = $id", ("$id", q.Id.ToString()));
        Exec(c, tx, "DELETE FROM quote_tier_prices WHERE quote_id = $id", ("$id", q.Id.ToString()));
        Exec(c, tx, "DELETE FROM quote_line_substitutions WHERE quote_id = $id", ("$id", q.Id.ToString()));
        for (var n = 0; n < q.Lines.Count; n++)
        {
            var l = q.Lines[n];
            var v = s?.Lines.GetValueOrDefault(l.Id);
            Exec(c, tx,
                """
                INSERT INTO quote_lines (id, quote_id, sort_order, product_id, quantity, discount_mode, discount_value,
                    note, snap_product_name, snap_unit_cost, snap_unit_price_excl_vat, snap_unit_price_incl_vat,
                    snap_discounted_price, include_tiers)
                VALUES ($id, $quote, $sort, $product, $qty, $dMode, $dValue, $note, $name, $cost, $excl, $incl, $disc, $tiers)
                """,
                ("$id", l.Id.ToString()), ("$quote", q.Id.ToString()), ("$sort", n),
                ("$product", l.ProductId.ToString()), ("$qty", l.Quantity),
                ("$dMode", l.Discount.Mode.ToString()), ("$dValue", Decimal(l.Discount.Value)), ("$note", l.Note),
                ("$name", v?.ProductName), ("$cost", NullableDecimal(v?.UnitCost)),
                ("$excl", NullableDecimal(v?.UnitPriceExclVat)), ("$incl", NullableDecimal(v?.UnitPriceInclVat)),
                ("$disc", NullableDecimal(v?.DiscountedUnitPrice)), ("$tiers", l.IncludeTierTable ? 1 : 0));

            foreach (var (partId, substituteId) in l.Substitutions)
                Exec(c, tx,
                    "INSERT INTO quote_line_substitutions (quote_id, line_id, part_id, substitute_part_id) VALUES ($quote, $line, $part, $sub)",
                    ("$quote", q.Id.ToString()), ("$line", l.Id.ToString()), ("$part", partId.ToString()),
                    ("$sub", substituteId.ToString()));

            foreach (var tier in s?.TiersOf(l.Id) ?? [])
                Exec(c, tx,
                    "INSERT INTO quote_tier_prices (quote_id, line_id, quantity, unit_price_incl_vat) VALUES ($quote, $line, $qty, $price)",
                    ("$quote", q.Id.ToString()), ("$line", l.Id.ToString()), ("$qty", tier.Quantity),
                    ("$price", Decimal(tier.UnitPriceInclVat)));
        }
    });

    public void DeleteQuote(Guid quoteId) => database.InTransaction((c, tx) =>
        Exec(c, tx, "DELETE FROM quotes WHERE id = $id", ("$id", quoteId.ToString())));   // satırlar CASCADE

    // ---------------------------------------------------------------- okuma

    private sealed record StoredLine(QuoteLine Line, QuoteLineValues? Values);

    private static Dictionary<Guid, List<StoredLine>> LoadLines(SqliteConnection c)
    {
        var result = new Dictionary<Guid, List<StoredLine>>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM quote_lines ORDER BY quote_id, sort_order";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var quoteId = ReadGuid(r, "quote_id");
            if (!result.TryGetValue(quoteId, out var list)) result[quoteId] = list = [];

            var line = new QuoteLine
            {
                Id = ReadGuid(r, "id"),
                ProductId = ReadGuid(r, "product_id"),
                Quantity = ReadInt(r, "quantity"),
                Discount = new DiscountSetting(ReadEnum<DiscountMode>(r, "discount_mode"), ReadDecimal(r, "discount_value")),
                Note = ReadString(r, "note"),
                IncludeTierTable = ReadInt(r, "include_tiers") != 0,
            };

            QuoteLineValues? values = null;
            if (ReadNullableDecimal(r, "snap_unit_cost") is { } cost)
            {
                values = new QuoteLineValues(
                    ReadString(r, "snap_product_name"), line.Quantity, cost,
                    ReadNullableDecimal(r, "snap_unit_price_excl_vat")!.Value,
                    ReadNullableDecimal(r, "snap_unit_price_incl_vat")!.Value,
                    ReadNullableDecimal(r, "snap_discounted_price")!.Value);
            }
            list.Add(new StoredLine(line, values));
        }
        return result;
    }

    private static QuoteSnapshot? ReadSnapshot(
        SqliteDataReader r, List<StoredLine> lines, Dictionary<Guid, IReadOnlyList<TierPrice>> tiers)
    {
        var ordinal = r.GetOrdinal("snapshot_at");
        if (r.IsDBNull(ordinal)) return null;

        var assumptions = new Assumptions
        {
            VatRate = ReadDecimal(r, "snap_vat_rate"),
            MarginMethod = ReadEnum<MarginMethod>(r, "snap_margin_method"),
            HiddenCostRate = ReadDecimal(r, "snap_hidden_cost_rate"),
            UsdTry = ReadDecimal(r, "snap_usd_try"),
            FreeShippingThresholdInclVat = ReadDecimal(r, "snap_free_shipping"),
            MaterialShippingFee = ReadDecimal(r, "snap_shipping_fee"),
            MinimumMarginWarning = ReadDecimal(r, "snap_minimum_margin"),
        };

        var values = lines.Where(l => l.Values is not null).ToDictionary(l => l.Line.Id, l => l.Values!);
        var takenAt = DateTime.Parse(r.GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var lineTiers = lines.Where(l => tiers.ContainsKey(l.Line.Id)).ToDictionary(l => l.Line.Id, l => tiers[l.Line.Id]);
        return new QuoteSnapshot(takenAt, assumptions, values, lineTiers);
    }

    /// <summary>Teklif satırlarının onaylı alternatifleri: satır kimliği → (parça → yerine geçen).</summary>
    private static Dictionary<Guid, IReadOnlyDictionary<Guid, Guid>> LoadSubstitutions(SqliteConnection c)
    {
        var result = new Dictionary<Guid, Dictionary<Guid, Guid>>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT line_id, part_id, substitute_part_id FROM quote_line_substitutions";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var lineId = ReadGuid(r, "line_id");
            if (!result.TryGetValue(lineId, out var map)) result[lineId] = map = [];
            map[ReadGuid(r, "part_id")] = ReadGuid(r, "substitute_part_id");
        }
        return result.ToDictionary(p => p.Key, p => (IReadOnlyDictionary<Guid, Guid>)p.Value);
    }

    /// <summary>Donmuş kademe fiyatları, satır kimliğine göre (adet sırasıyla).</summary>
    private static Dictionary<Guid, IReadOnlyList<TierPrice>> LoadTiers(SqliteConnection c)
    {
        var result = new Dictionary<Guid, List<TierPrice>>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT line_id, quantity, unit_price_incl_vat FROM quote_tier_prices ORDER BY line_id, quantity";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var lineId = ReadGuid(r, "line_id");
            if (!result.TryGetValue(lineId, out var list)) result[lineId] = list = [];
            list.Add(new TierPrice(ReadInt(r, "quantity"), ReadDecimal(r, "unit_price_incl_vat")));
        }
        return result.ToDictionary(p => p.Key, p => (IReadOnlyList<TierPrice>)p.Value);
    }

    private static DateOnly? ReadDate(SqliteDataReader r, string column)
    {
        var ordinal = r.GetOrdinal(column);
        return r.IsDBNull(ordinal)
            ? null
            : DateOnly.ParseExact(r.GetString(ordinal), DateFormat, CultureInfo.InvariantCulture);
    }
}

using System.Globalization;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Inventory;
using FiyatHesaplama.Core.Models;
using Microsoft.Data.Sqlite;
using static FiyatHesaplama.Data.DbConvert;

namespace FiyatHesaplama.Data;

/// <summary>Stok hareketleri (yalnızca ekleme) ve Özdisan sepet biçimi ayarı.</summary>
public sealed class SqliteStockStore(SqliteDatabase database) : IStockStore
{
    public IReadOnlyList<StockMovement> LoadMovements()
    {
        using var c = database.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM stock_movements ORDER BY date, rowid";
        using var r = cmd.ExecuteReader();
        var result = new List<StockMovement>();
        while (r.Read())
        {
            result.Add(new StockMovement(
                ReadGuid(r, "id"),
                DateTime.Parse(ReadString(r, "date"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ReadGuid(r, "part_id"),
                ReadEnum<StockMovementKind>(r, "kind"),
                ReadInt(r, "quantity"),
                ReadNullableDecimal(r, "unit_price"),
                ReadString(r, "source"),
                ReadString(r, "note"),
                ReadNullableGuid(r, "quote_id"),
                ReadNullableGuid(r, "reversal_of")));
        }
        return result;
    }

    public void ReassignMovements(IReadOnlyCollection<Guid> fromPartIds, Guid toPartId) => database.InTransaction((c, tx) =>
    {
        foreach (var from in fromPartIds)
            Exec(c, tx, "UPDATE stock_movements SET part_id = $to WHERE part_id = $from",
                ("$to", toPartId.ToString()), ("$from", from.ToString()));
    });

    public void AddMovements(IReadOnlyList<StockMovement> movements) => database.InTransaction((c, tx) =>
    {
        foreach (var m in movements)
        {
            Exec(c, tx,
                """
                INSERT INTO stock_movements (id, date, part_id, kind, quantity, unit_price, source, note, quote_id, reversal_of)
                VALUES ($id, $date, $part, $kind, $qty, $price, $source, $note, $quote, $reversal)
                """,
                ("$id", m.Id.ToString()), ("$date", m.Date.ToString("O", CultureInfo.InvariantCulture)),
                ("$part", m.PartId.ToString()), ("$kind", m.Kind.ToString()), ("$qty", m.Quantity),
                ("$price", NullableDecimal(m.UnitPrice)), ("$source", m.Source), ("$note", m.Note),
                ("$quote", m.QuoteId?.ToString()), ("$reversal", m.ReversalOf?.ToString()));
        }
    });

    public CartExportFormat LoadCartFormat()
    {
        using var c = database.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT cart_code_header, cart_quantity_header, cart_separator FROM settings WHERE id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read() || r.IsDBNull(0)) return CartExportFormat.Default;
        return new CartExportFormat(r.GetString(0), r.GetString(1), r.GetString(2));
    }

    public void SaveCartFormat(CartExportFormat format) => database.InTransaction((c, tx) =>
    {
        // Ayar satırı henüz yoksa (varsayımlar hiç kaydedilmemiş) varsayılanlarla oluşturulur.
        var a = Assumptions.Default;
        Exec(c, tx,
            """
            INSERT OR IGNORE INTO settings (id, vat_rate, margin_method, hidden_cost_rate, usd_try,
                free_shipping_threshold, material_shipping_fee, minimum_margin_warning)
            VALUES (1, $vat, $method, $hidden, $usd, $threshold, $fee, $minMargin)
            """,
            ("$vat", Decimal(a.VatRate)), ("$method", a.MarginMethod.ToString()), ("$hidden", Decimal(a.HiddenCostRate)),
            ("$usd", Decimal(a.UsdTry)), ("$threshold", Decimal(a.FreeShippingThresholdInclVat)),
            ("$fee", Decimal(a.MaterialShippingFee)), ("$minMargin", Decimal(a.MinimumMarginWarning)));
        Exec(c, tx,
            "UPDATE settings SET cart_code_header = $code, cart_quantity_header = $qty, cart_separator = $sep WHERE id = 1",
            ("$code", format.CodeHeader), ("$qty", format.QuantityHeader), ("$sep", format.Separator));
    });
}

using System.Globalization;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Rates;
using static FiyatHesaplama.Data.DbConvert;

namespace FiyatHesaplama.Data;

/// <summary>Kur geçmişi (bölüm 18): her onaylanan güncelleme bir satır, yalnızca ekleme.</summary>
public sealed class SqliteExchangeRateStore(SqliteDatabase database) : IExchangeRateStore
{
    public IReadOnlyList<ExchangeRateRecord> LoadHistory()
    {
        using var c = database.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM exchange_rates ORDER BY recorded_at DESC";
        using var r = cmd.ExecuteReader();
        var result = new List<ExchangeRateRecord>();
        while (r.Read())
        {
            result.Add(new ExchangeRateRecord(
                ReadGuid(r, "id"),
                ReadNullableDate(r, "date")!.Value,
                ReadDecimal(r, "rate"),
                ReadEnum<ExchangeRateKind>(r, "kind"),
                ReadString(r, "source"),
                DateTimeOffset.Parse(ReadString(r, "recorded_at"), CultureInfo.InvariantCulture)));
        }
        return result;
    }

    public void Add(ExchangeRateRecord record) => database.InTransaction((c, tx) => Exec(c, tx,
        "INSERT INTO exchange_rates (id, date, rate, kind, source, recorded_at) VALUES ($id, $date, $rate, $kind, $source, $at)",
        ("$id", record.Id.ToString()), ("$date", NullableDate(record.Date)), ("$rate", Decimal(record.Rate)),
        ("$kind", record.Kind.ToString()), ("$source", record.Source),
        ("$at", record.RecordedAt.ToString("O", CultureInfo.InvariantCulture))));
}

using System.Globalization;
using Microsoft.Data.Sqlite;

namespace FiyatHesaplama.Data;

/// <summary>
/// Değer dönüşümleri tek yerde. Decimal'ler her zaman InvariantCulture ile TEXT olarak yazılır/okunur;
/// uygulama tr-TR ile çalışsa bile "51.097" asla 51097'ye dönüşmez.
/// </summary>
internal static class DbConvert
{
    public static string Decimal(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static object NullableDecimal(decimal? value) => value is { } v ? Decimal(v) : DBNull.Value;

    public static decimal ReadDecimal(SqliteDataReader reader, string column) =>
        decimal.Parse(reader.GetString(reader.GetOrdinal(column)), NumberStyles.Number, CultureInfo.InvariantCulture);

    public static decimal? ReadNullableDecimal(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? null
            : decimal.Parse(reader.GetString(ordinal), NumberStyles.Number, CultureInfo.InvariantCulture);
    }

    public static string ReadString(SqliteDataReader reader, string column) => reader.GetString(reader.GetOrdinal(column));

    public static int ReadInt(SqliteDataReader reader, string column) => reader.GetInt32(reader.GetOrdinal(column));

    public static int? ReadNullableInt(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }


    /// <summary>Tarih: "yyyy-MM-dd" (SQLite date() ile aynı biçim).</summary>
    public static object NullableDate(DateOnly? value) =>
        value is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value;

    public static DateOnly? ReadNullableDate(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? null
            : DateOnly.ParseExact(reader.GetString(ordinal), "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static string? ReadNullableString(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    public static Guid ReadGuid(SqliteDataReader reader, string column) => Guid.Parse(ReadString(reader, column));

    public static Guid? ReadNullableGuid(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : Guid.Parse(reader.GetString(ordinal));
    }

    public static TEnum ReadEnum<TEnum>(SqliteDataReader reader, string column) where TEnum : struct, Enum =>
        Enum.Parse<TEnum>(ReadString(reader, column));

    /// <summary>Parametreleri adlarıyla ekleyen küçük yardımcı: <c>cmd.With(("$id", id), ...)</c>.</summary>
    public static SqliteCommand With(this SqliteCommand cmd, params (string Name, object? Value)[] parameters)
    {
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    /// <summary>Tek bir komutu işlem içinde çalıştırır.</summary>
    public static void Exec(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object?)[] parameters)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.With(parameters).ExecuteNonQuery();
    }
}

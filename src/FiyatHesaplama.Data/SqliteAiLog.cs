using System.Globalization;
using FiyatHesaplama.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace FiyatHesaplama.Data;

/// <summary>Yapay zeka işlem geçmişi (<c>ai_log</c>). Yalnızca eklenir.</summary>
public sealed class SqliteAiLog(SqliteDatabase database) : IAiLog
{
    public void Add(AiLogEntry entry) => database.InTransaction((c, tx) =>
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO ai_log (at, tool, arguments_json, summary, ok) VALUES ($at, $tool, $args, $summary, $ok)";
        cmd.Parameters.AddWithValue("$at", entry.At.ToString("s", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$tool", entry.Tool);
        cmd.Parameters.AddWithValue("$args", entry.Arguments);
        cmd.Parameters.AddWithValue("$summary", entry.Summary);
        cmd.Parameters.AddWithValue("$ok", entry.Ok ? 1 : 0);
        cmd.ExecuteNonQuery();
    });

    public IReadOnlyList<AiLogEntry> Recent(int limit) =>
        Query("SELECT id, at, tool, arguments_json, summary, ok FROM ai_log ORDER BY id DESC LIMIT $n", ("$n", limit));

    public IReadOnlyList<AiLogEntry> Since(long afterId) =>
        Query("SELECT id, at, tool, arguments_json, summary, ok FROM ai_log WHERE id > $id ORDER BY id", ("$id", afterId));

    public long LastId()
    {
        using var c = database.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(id), 0) FROM ai_log";
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private List<AiLogEntry> Query(string sql, (string Name, object Value) parameter)
    {
        using var c = database.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue(parameter.Name, parameter.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<AiLogEntry>();
        while (r.Read())
            list.Add(new AiLogEntry(r.GetInt64(0), DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture),
                r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5) != 0));
        return list;
    }
}

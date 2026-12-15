using System.Globalization;
using Microsoft.Data.Sqlite;

namespace FiyatHesaplama.Data;

/// <summary>SQLite bağlantı fabrikası. Her işlem kendi kısa ömürlü bağlantısını açar (havuzlama sürücüdedir).</summary>
/// <remarks>
/// Aynı dosyaya birden çok süreç yazabilir (masaüstü uygulaması ve MCP sunucusu). Her yazma işlemi, aynı işlem içinde
/// kendi yazıcısının sayacını artırır (<c>sync_state</c>); diğer süreç bu sayaçlara bakarak dışarıdan değişiklik olduğunu anlar.
/// </remarks>
public sealed class SqliteDatabase
{
    /// <summary>Masaüstü uygulaması.</summary>
    public const string DesktopWriter = "wpf";

    /// <summary>Yapay zeka (MCP sunucusu).</summary>
    public const string AiWriter = "mcp";

    private readonly string _connectionString;

    /// <param name="path">Veritabanı dosyası. Klasör yoksa oluşturulur.</param>
    /// <param name="writer">Bu süreçten yapılan yazmaların sahibi (<see cref="DesktopWriter"/>, <see cref="AiWriter"/>).</param>
    public SqliteDatabase(string path, string writer = DesktopWriter)
    {
        Path = path;
        Writer = writer;
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 10,   // diğer süreç yazarken kilidi bekle (saniye)
        }.ToString();
    }

    public string Path { get; }

    public string Writer { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Şemayı en son sürüme getirir. Uygulama açılışında bir kez çağrılır.</summary>
    public void Migrate()
    {
        using var connection = Open();
        SchemaMigrator.Migrate(connection);
    }

    /// <summary>
    /// Bu süreç dışındaki yazıcıların sayaçlarının toplamı. Değeri değiştiyse veritabanını başka biri değiştirmiştir.
    /// Şema eskiyse (tablo yoksa) 0.
    /// </summary>
    public long ExternalRevision()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(SUM(revision), 0) FROM sync_state WHERE writer <> $w";
        cmd.Parameters.AddWithValue("$w", Writer);
        try
        {
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return 0;
        }
    }

    /// <summary>İşi tek bir işlem (transaction) içinde çalıştırır; hata olursa hiçbir şey yazılmaz.</summary>
    internal void InTransaction(Action<SqliteConnection, SqliteTransaction> work)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        work(c, tx);
        BumpRevision(c, tx);
        tx.Commit();
    }

    private void BumpRevision(SqliteConnection c, SqliteTransaction tx)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_state (writer, revision, changed_at) VALUES ($w, 1, $t)
            ON CONFLICT (writer) DO UPDATE SET revision = revision + 1, changed_at = $t;
            """;
        cmd.Parameters.AddWithValue("$w", Writer);
        cmd.Parameters.AddWithValue("$t", DateTime.Now.ToString("s", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}

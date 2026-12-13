using Microsoft.Data.Sqlite;

namespace FiyatHesaplama.Data;

/// <summary>SQLite bağlantı fabrikası. Her işlem kendi kısa ömürlü bağlantısını açar (havuzlama sürücüdedir).</summary>
public sealed class SqliteDatabase
{
    private readonly string _connectionString;

    /// <param name="path">Veritabanı dosyası. Klasör yoksa oluşturulur.</param>
    public SqliteDatabase(string path)
    {
        Path = path;
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = true,
        }.ToString();
    }

    public string Path { get; }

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

    /// <summary>İşi tek bir işlem (transaction) içinde çalıştırır; hata olursa hiçbir şey yazılmaz.</summary>
    internal void InTransaction(Action<SqliteConnection, SqliteTransaction> work)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        work(c, tx);
        tx.Commit();
    }
}

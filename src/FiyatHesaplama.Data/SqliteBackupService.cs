using System.Globalization;
using FiyatHesaplama.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace FiyatHesaplama.Data;

/// <summary>
/// Otomatik yedekleme (prompt.md bölüm 20). Kopya SQLite'ın çevrimiçi yedekleme API'siyle alınır
/// (<see cref="SqliteConnection.BackupDatabase(SqliteConnection)"/>): açık bağlantı ve yarım yazma olsa da tutarlıdır.
/// Dosya doğrudan kopyalanmaz; WAL/kilit durumunda bozuk kopya oluşabilir.
/// </summary>
public sealed class SqliteBackupService : IBackupService
{
    private const string Prefix = "FiyatHesaplama_";
    private const string StampFormat = "yyyyMMdd_HHmmss";

    private readonly SqliteDatabase _database;
    private readonly TimeProvider _clock;

    /// <param name="folder">Varsayılan: veritabanının yanındaki "Yedekler" klasörü.</param>
    public SqliteBackupService(SqliteDatabase database, TimeProvider clock, string? folder = null)
    {
        _database = database;
        _clock = clock;
        Folder = folder ?? Path.Combine(Path.GetDirectoryName(database.Path) ?? ".", "Yedekler");
    }

    public string Folder { get; }

    public BackupInfo Create() => Guard(() =>
    {
        Directory.CreateDirectory(Folder);
        var stamp = _clock.GetLocalNow().ToString(StampFormat, CultureInfo.InvariantCulture);
        var path = Path.Combine(Folder, $"{Prefix}{stamp}.db");
        for (var n = 2; File.Exists(path); n++)                       // aynı saniyede ikinci yedek
            path = Path.Combine(Folder, $"{Prefix}{stamp}_{n}.db");

        using (var source = _database.Open())
        using (var target = OpenFile(path))
            source.BackupDatabase(target);

        return Describe(path)!;
    });

    public IReadOnlyList<BackupInfo> List()
    {
        if (!Directory.Exists(Folder)) return [];
        return Directory.EnumerateFiles(Folder, $"{Prefix}*.db")
            .Select(Describe)
            .OfType<BackupInfo>()
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.FileName, StringComparer.Ordinal)
            .ToList();
    }

    public int Prune(int keep)
    {
        var stale = List().Skip(Math.Max(1, keep)).ToList();   // en az 1 yedek her zaman kalır
        foreach (var b in stale) File.Delete(b.Path);
        return stale.Count;
    }

    public void Restore(string backupPath) => Guard(() =>
    {
        using (var source = OpenFile(backupPath))
        {
            var version = UserVersion(source);
            if (version > SchemaMigrator.LatestVersion)
                throw new InvalidOperationException(
                    $"Bu yedek uygulamanın daha yeni bir sürümüyle alınmış (şema {version}). Geri yüklenemez.");
            if (version == 0)
                throw new InvalidOperationException("Dosya bir FiyatHesaplama yedeği değil ya da boş.");

            using var live = _database.Open();
            source.BackupDatabase(live);                               // canlı dosyanın içeriği yedekle değişir
        }
        _database.Migrate();                                           // eski şemalı yedek → güncel sürüm
    });

    /// <summary>SQLite hataları üst katmana sürücüden bağımsız <see cref="IOException"/> olarak çıkar.</summary>
    private static T Guard<T>(Func<T> work)
    {
        try
        {
            return work();
        }
        catch (SqliteException ex)
        {
            throw new IOException($"Veritabanı hatası: {ex.Message}", ex);
        }
    }

    private static void Guard(Action work) => Guard(() => { work(); return true; });

    private static SqliteConnection OpenFile(string path)
    {
        // Havuzsuz: dosya işlem bitince serbest kalsın (Prune / Explorer silebilsin).
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static int UserVersion(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Tarih dosya adından okunur (dosya kopyalansa da değişmez); okunamazsa dosya tarihi.</summary>
    private static BackupInfo? Describe(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        var stamp = Path.GetFileNameWithoutExtension(path)[Prefix.Length..];
        if (stamp.Length > StampFormat.Length) stamp = stamp[..StampFormat.Length];
        var created = DateTime.TryParseExact(stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : file.LastWriteTime;
        return new BackupInfo(path, created, file.Length);
    }
}

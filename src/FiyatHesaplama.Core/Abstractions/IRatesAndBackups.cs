using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Rates;

namespace FiyatHesaplama.Core.Abstractions;

/// <summary>Güncel USD/TRY kuru kaynağı (bölüm 18). Uygulama: FiyatHesaplama.Interop (TCMB).</summary>
public interface IExchangeRateSource
{
    /// <exception cref="ExchangeRateException">İnternet yok, dosya okunamadı vb.; mesaj kullanıcıya gösterilir.</exception>
    Task<FetchedRate> FetchUsdTryAsync(ExchangeRateKind kind, CancellationToken cancellationToken = default);
}

/// <summary>Kur geçmişi (yalnızca ekleme).</summary>
public interface IExchangeRateStore
{
    /// <summary>Yeniden eskiye.</summary>
    IReadOnlyList<ExchangeRateRecord> LoadHistory();

    void Add(ExchangeRateRecord record);
}

/// <param name="Path">Yedek dosyasının tam yolu.</param>
public sealed record BackupInfo(string Path, DateTime CreatedAt, long SizeBytes)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Veri dosyası yedekleme (bölüm 20). Uygulama: FiyatHesaplama.Data (SQLite online backup).</summary>
public interface IBackupService
{
    string Folder { get; }

    /// <summary>Açık bağlantı varken güvenli kopya alır: Yedekler/FiyatHesaplama_yyyyMMdd_HHmmss.db.</summary>
    BackupInfo Create();

    /// <summary>Yeniden eskiye.</summary>
    IReadOnlyList<BackupInfo> List();

    /// <summary>En yeni <paramref name="keep"/> yedek dışındakileri siler; silinen sayısını döner.</summary>
    int Prune(int keep);

    /// <summary>
    /// Yedeği canlı veritabanına geri yükler ve şemayı güncel sürüme getirir.
    /// Çağıran önce bekleyen kayıtları yazmalı ve mevcut veriyi yedeklemelidir.
    /// </summary>
    /// <exception cref="InvalidOperationException">Yedek bu uygulamadan yeni bir sürüme ait ya da okunamıyor.</exception>
    void Restore(string backupPath);
}

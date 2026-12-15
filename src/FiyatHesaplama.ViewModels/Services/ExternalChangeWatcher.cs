using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.ViewModels.Services;

/// <summary>Veritabanının bu süreç dışında değişip değişmediği (uygulama: SQLite <c>sync_state</c> sayaçları).</summary>
public interface IExternalChangeSource
{
    /// <summary>Diğer yazıcıların toplam sayacı; değiştiyse dışarıdan yazılmıştır.</summary>
    long ExternalRevision();
}

/// <summary>
/// Masaüstü uygulaması açıkken yapay zeka (MCP sunucusu) aynı veritabanına yazabilir. Bu sınıf periyodik olarak
/// dış sayaca bakar; değiştiyse bekleyen kayıtları yazar, tüm veriyi yeniden okur ve ne değiştiğini bildirir.
/// </summary>
/// <remarks>
/// Aynı kayda iki taraf birkaç saniye içinde yazarsa son yazan kazanır (kabul edilen risk); <c>ai_log</c> iz bırakır.
/// Sayaç kontrolü arka plan iş parçacığında, yeniden yükleme arayüz iş parçacığında yapılır.
/// </remarks>
public sealed class ExternalChangeWatcher : IDisposable
{
    private readonly IExternalChangeSource _source;
    private readonly IAiLog _log;
    private readonly Workspace _workspace;
    private readonly InventoryBook _inventory;
    private readonly QuoteBook _quotes;
    private readonly IPersistenceScheduler _persistence;
    private readonly IUiDispatcher _dispatcher;
    private Timer? _timer;
    private long _knownRevision;
    private long _lastLogId;
    private int _reloadQueued;

    public ExternalChangeWatcher(IExternalChangeSource source, IAiLog log, Workspace workspace, InventoryBook inventory,
        QuoteBook quotes, IPersistenceScheduler persistence, IUiDispatcher dispatcher)
    {
        _source = source;
        _log = log;
        _workspace = workspace;
        _inventory = inventory;
        _quotes = quotes;
        _persistence = persistence;
        _dispatcher = dispatcher;
    }

    /// <summary>Yeniden yüklemeden sonra (arayüz iş parçacığında): kullanıcıya gösterilecek kısa açıklama.</summary>
    public event EventHandler<string>? Reloaded;

    /// <summary>Şu anki durumu bilinen kabul eder (veri yüklendikten hemen sonra çağrılır).</summary>
    public void Baseline()
    {
        _knownRevision = _source.ExternalRevision();
        _lastLogId = _log.LastId();
    }

    public void Start(TimeSpan interval)
    {
        Baseline();
        _timer = new Timer(_ => Check(), null, interval, interval);
    }

    /// <summary>Dış sayaç değiştiyse yeniden yüklemeyi arayüz iş parçacığına sıralar. Değişiklik varsa true.</summary>
    public bool Check()
    {
        long revision;
        try
        {
            revision = _source.ExternalRevision();
        }
        catch (Exception)
        {
            return false;   // dosya geçici olarak kilitli: sonraki turda yeniden denenir
        }

        if (revision == Interlocked.Read(ref _knownRevision)) return false;
        if (Interlocked.Exchange(ref _reloadQueued, 1) == 1) return true;
        _dispatcher.Post(() => Reload(revision));
        return true;
    }

    private void Reload(long revision)
    {
        try
        {
            _persistence.Flush();       // kendi bekleyen değişikliklerimiz kaybolmasın
            Interlocked.Exchange(ref _knownRevision, revision);
            _workspace.Load();
            _inventory.Load();
            _quotes.Load();             // teklifler ürünlere ve stoğa bakar: en son

            var entries = _log.Since(_lastLogId);
            if (entries.Count > 0) _lastLogId = entries[^1].Id;
            Reloaded?.Invoke(this, Describe(entries));
        }
        finally
        {
            Interlocked.Exchange(ref _reloadQueued, 0);
        }
    }

    /// <summary>"Yapay zeka değişiklik yaptı, ekran yenilendi: TKL-2026-0012 oluşturuldu · …".</summary>
    public static string Describe(IReadOnlyList<AiLogEntry> entries)
    {
        var done = entries.Where(e => e.Ok).ToList();
        if (done.Count == 0) return "Veriler başka bir programda değişti; ekran yenilendi.";
        var shown = string.Join(" · ", done.TakeLast(3).Select(e => e.Summary));
        var more = done.Count > 3 ? $" (+{done.Count - 3} işlem daha)" : "";
        return $"Yapay zeka değişiklik yaptı, ekran yenilendi: {shown}{more}";
    }

    public void Dispose() => _timer?.Dispose();
}

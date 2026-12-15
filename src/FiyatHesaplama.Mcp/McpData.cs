using System.Text.Json;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.ViewModels.Services;
using ModelContextProtocol;

namespace FiyatHesaplama.Mcp;

/// <summary>
/// Kayıtları biriktirir; yalnızca <see cref="Commit"/> çağrılınca sırayla yazar. Araç hata verirse ya da önizleme
/// (<c>dry_run</c>) yapılıyorsa hiçbir şey yazılmaz. Aynı anahtarla gelen işlerden sonuncusu kalır (masaüstüyle aynı kural).
/// </summary>
public sealed class BufferedPersistence : IPersistenceScheduler
{
    private readonly Dictionary<string, Action> _pending = [];
    private readonly List<string> _order = [];

    public event EventHandler<Exception>? Failed;

    public int PendingCount => _order.Count;

    public void Schedule(string key, Action write)
    {
        if (!_pending.ContainsKey(key)) _order.Add(key);
        _pending[key] = write;
    }

    /// <summary>Çalışma alanı içeride bekleyenleri ister (ör. içe aktarma öncesi): tampon olduğu için bir şey yapmaz.</summary>
    public void Flush() { }

    /// <summary>Biriken işleri yazar. İlk hatada durur ve hatayı fırlatır.</summary>
    public void Commit()
    {
        foreach (var key in _order)
        {
            try
            {
                _pending[key]();
            }
            catch (Exception ex)
            {
                Failed?.Invoke(this, ex);
                throw;
            }
        }
        _pending.Clear();
        _order.Clear();
    }
}

/// <summary>
/// Tek bir araç çağrısının verisi: veritabanından taze yüklenmiş çalışma alanı, stok ve teklifler.
/// Durum tutulmaz: masaüstü uygulaması arada değişiklik yapmış olsa bile her çağrı güncel veriyle çalışır.
/// </summary>
public sealed class Session
{
    internal Session(McpData data)
    {
        Persistence = new BufferedPersistence();
        Clock = data.Clock;
        Workspace = new Workspace(data.WorkspaceStore, Persistence, data.Clock);
        Inventory = new InventoryBook(data.StockStore, Persistence);
        Quotes = new QuoteBook(data.QuoteStore, Persistence, Workspace, Inventory, data.Clock);
        Planner = new MaterialPlanner(Workspace, Quotes, Inventory);
        Workspace.Load();
        Inventory.Load();
        Quotes.Load();
    }

    public BufferedPersistence Persistence { get; }
    public TimeProvider Clock { get; }
    public Workspace Workspace { get; }
    public InventoryBook Inventory { get; }
    public QuoteBook Quotes { get; }
    public MaterialPlanner Planner { get; }

    public DateTime Now => Clock.GetLocalNow().DateTime;
}

/// <summary>Yazma aracının yanıtı: önizleme mi, ne yapıldı (ya da yapılacaktı), ayrıntı.</summary>
/// <param name="DryRun">true: hiçbir şey yazılmadı; <paramref name="Summary"/> yapılacak olanı anlatır.</param>
public sealed record WriteResult(bool DryRun, string Summary, object? Details);

/// <summary>
/// Araçların ortak bağımlılıkları ve yazma akışı: taze oturum aç → işi yap → (önizleme değilse) ilk yazmadan önce
/// yedek al → kayıtları yaz → yapay zeka geçmişine (<c>ai_log</c>) işle.
/// </summary>
public sealed class McpData
{
    private readonly IBackupService? _backups;
    private readonly IAiLog _log;
    private readonly object _writeLock = new();
    private bool _backedUp;

    /// <param name="allowedFolders">Dosya okuma/yazmaya izin verilen klasörler (alt klasörleri dahil).</param>
    public McpData(IWorkspaceStore workspaceStore, IQuoteStore quoteStore, IStockStore stockStore, IAiLog log,
        IQuotePdfWriter pdf, IBackupService? backups, TimeProvider clock, IReadOnlyList<string> allowedFolders)
    {
        WorkspaceStore = workspaceStore;
        QuoteStore = quoteStore;
        StockStore = stockStore;
        _log = log;
        Pdf = pdf;
        _backups = backups;
        Clock = clock;
        AllowedFolders = allowedFolders.Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f))).ToList();
    }

    public IWorkspaceStore WorkspaceStore { get; }
    public IQuoteStore QuoteStore { get; }
    public IStockStore StockStore { get; }
    public IQuotePdfWriter Pdf { get; }
    public TimeProvider Clock { get; }
    public IReadOnlyList<string> AllowedFolders { get; }

    /// <summary>Kullanıcı klasörleri: Belgeler, Masaüstü, İndirilenler.</summary>
    public static IReadOnlyList<string> UserFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(home, "Downloads"),
        }.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Okuma için taze oturum.</summary>
    public Session Read() => new(this);

    /// <summary>Yazma aracı akışı. <paramref name="work"/> yanıtı ve tek satırlık özeti döner; hata için <see cref="McpException"/> fırlatır.</summary>
    public WriteResult Write(string tool, object arguments, bool dryRun, Func<Session, (string Summary, object? Details)> work)
    {
        lock (_writeLock)
        {
            var session = new Session(this);
            (string Summary, object? Details) outcome;
            try
            {
                outcome = work(session);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                throw new McpException(ex.Message, ex);
            }

            if (dryRun) return new WriteResult(true, "Önizleme (hiçbir şey yazılmadı): " + outcome.Summary, outcome.Details);

            if (session.Persistence.PendingCount > 0)
            {
                EnsureBackup();
                try
                {
                    session.Persistence.Commit();
                }
                catch (Exception ex)
                {
                    TryLog(tool, arguments, $"Yazılamadı: {ex.Message}", ok: false);
                    throw new McpException($"Veritabanına yazılamadı: {ex.Message}", ex);
                }
            }
            TryLog(tool, arguments, outcome.Summary, ok: true);
            return new WriteResult(false, outcome.Summary, outcome.Details);
        }
    }

    /// <summary>Veritabanını değiştirmeyen ama iz bırakması gereken işlem (PDF üretimi).</summary>
    public void Record(string tool, object arguments, string summary) => TryLog(tool, arguments, summary, ok: true);

    /// <summary>Oturum başına bir kez: yapay zekanın ilk yazmasından önce yedek (geri dönüş noktası).</summary>
    private void EnsureBackup()
    {
        if (_backedUp || _backups is null) return;
        try
        {
            _backups.Create();
            _backedUp = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpException($"Yazmadan önce yedek alınamadı, değişiklik yapılmadı: {ex.Message}", ex);
        }
    }

    private void TryLog(string tool, object arguments, string summary, bool ok)
    {
        try
        {
            _log.Add(new AiLogEntry(0, Clock.GetLocalNow().DateTime, tool,
                JsonSerializer.Serialize(arguments, Json.Options), summary, ok));
        }
        catch (Exception)
        {
            // Geçmiş yazılamadı diye işlem geri alınmaz; asıl değişiklik zaten yazıldı.
        }
    }

    /// <summary>Yolun izinli klasörlerden birinin altında olduğunu doğrular; tam yolu döner.</summary>
    public string CheckPath(string path, string purpose)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new McpException($"{purpose}: dosya yolu boş.");
        string full;
        try
        {
            full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new McpException($"{purpose}: geçersiz dosya yolu ({ex.Message}).");
        }

        var allowed = AllowedFolders.Any(f =>
            full.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
            throw new McpException($"{purpose}: bu klasöre erişim izni yok ({full}). İzinli klasörler: " +
                                   string.Join(", ", AllowedFolders) + ".");
        return full;
    }
}

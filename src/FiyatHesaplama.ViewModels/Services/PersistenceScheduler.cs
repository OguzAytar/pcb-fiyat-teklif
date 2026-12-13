namespace FiyatHesaplama.ViewModels.Services;

/// <summary>Kayıt işlemlerini zamanlar. Aynı anahtarla gelen işlerden yalnızca sonuncusu çalışır.</summary>
public interface IPersistenceScheduler
{
    /// <param name="key">Ör. "product:{id}". Aynı anahtarla bekleyen eski iş varsa yenisiyle değiştirilir.</param>
    void Schedule(string key, Action write);

    /// <summary>Bekleyen tüm işleri hemen ve sırayla çalıştırır (uygulama kapanırken, içe aktarmadan önce).</summary>
    void Flush();

    /// <summary>Bir kayıt işlemi hata verdiğinde (arka plan iş parçacığından) tetiklenir.</summary>
    event EventHandler<Exception>? Failed;
}

/// <summary>
/// Gecikmeli (debounce) kayıt: kullanıcı yazarken her tuşta değil, <see cref="Delay"/> kadar duraksadığında yazar.
/// İşler arka planda, geliş sırasıyla çalışır. Yazılan veriler değişmez record'lar olduğu için iş parçacığı güvenlidir.
/// </summary>
public sealed class DebouncedPersistence : IPersistenceScheduler, IDisposable
{
    private readonly object _lock = new();
    private readonly object _writeLock = new();
    private readonly Dictionary<string, Action> _pending = [];
    private readonly List<string> _order = [];
    private readonly Timer _timer;

    public DebouncedPersistence(TimeSpan? delay = null)
    {
        Delay = delay ?? TimeSpan.FromMilliseconds(500);
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public TimeSpan Delay { get; }

    public event EventHandler<Exception>? Failed;

    public void Schedule(string key, Action write)
    {
        lock (_lock)
        {
            if (!_pending.ContainsKey(key)) _order.Add(key);
            _pending[key] = write;
            _timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Flush()
    {
        List<Action> work;
        lock (_lock)
        {
            work = _order.Select(k => _pending[k]).ToList();
            _pending.Clear();
            _order.Clear();
        }

        // Zamanlayıcı ile elle Flush aynı anda çalışırsa yazmalar sırayla yapılsın.
        lock (_writeLock)
        {
            foreach (var write in work)
            {
                try { write(); }
                catch (Exception ex) { Failed?.Invoke(this, ex); }
            }
        }
    }

    public void Dispose()
    {
        Flush();
        _timer.Dispose();
    }
}

/// <summary>Testler ve içe aktarma gibi anında yazılması gereken durumlar için.</summary>
public sealed class ImmediatePersistence : IPersistenceScheduler
{
    public event EventHandler<Exception>? Failed;

    public void Schedule(string key, Action write)
    {
        try { write(); }
        catch (Exception ex) { Failed?.Invoke(this, ex); }
    }

    public void Flush() { }
}

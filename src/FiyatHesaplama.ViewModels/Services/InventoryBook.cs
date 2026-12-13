using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Inventory;

namespace FiyatHesaplama.ViewModels.Services;

/// <summary>
/// Stok hareketlerinin bellekteki tek kaynağı. Hareketler yalnızca eklenir (bölüm 12);
/// stok seviyeleri her eklemede yeniden hesaplanır.
/// Rezervasyon burada DEĞİL, <see cref="MaterialPlanner"/>'dadır: rezerve, onaylı tekliflerden formülle hesaplanır.
/// </summary>
public sealed class InventoryBook(IStockStore store, IPersistenceScheduler persistence)
{
    private readonly List<StockMovement> _movements = [];
    private CartExportFormat _cartFormat = CartExportFormat.Default;

    public IReadOnlyList<StockMovement> Movements => _movements;

    /// <summary>Parça kimliği → stok.</summary>
    public IReadOnlyDictionary<Guid, int> OnHand { get; private set; } = new Dictionary<Guid, int>();

    public event EventHandler? Changed;

    public void Load()
    {
        _movements.Clear();
        _movements.AddRange(store.LoadMovements());
        _cartFormat = store.LoadCartFormat();
        Recalculate();
    }

    public int StockOf(Guid partId) => OnHand.GetValueOrDefault(partId);

    /// <summary>Parçanın hareket geçmişi, yeniden eskiye.</summary>
    public IReadOnlyList<StockMovement> MovementsOf(Guid partId) =>
        _movements.Where(m => m.PartId == partId).OrderByDescending(m => m.Date).ToList();

    /// <summary>Stok geçmişi olan parçalar (içe aktarmada silinmezler).</summary>
    public ISet<Guid> PartsWithHistory => _movements.Select(m => m.PartId).ToHashSet();

    public void Add(IReadOnlyList<StockMovement> movements)
    {
        if (movements.Count == 0) return;
        _movements.AddRange(movements);
        var batch = movements.ToList();
        persistence.Schedule($"stock:{batch[0].Id}", () => store.AddMovements(batch));   // her parti kendi anahtarıyla: biri diğerini ezmez
        Recalculate();
    }

    public CartExportFormat CartFormat
    {
        get => _cartFormat;
        set
        {
            if (value == _cartFormat) return;
            _cartFormat = value;
            persistence.Schedule("cart-format", () => store.SaveCartFormat(value));
        }
    }

    private void Recalculate()
    {
        OnHand = StockLedger.OnHand(_movements);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

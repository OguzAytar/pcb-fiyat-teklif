using FiyatHesaplama.Core.Inventory;

namespace FiyatHesaplama.ViewModels.Services;

/// <summary>Bir parçanın stok durumu (Stok ekranı ve parça listesi).</summary>
public sealed record PartStockStatus(int Stock, int Reserved)
{
    public int Available => Stock - Reserved;
}

/// <summary>
/// Ürünler (Workspace), teklifler (QuoteBook) ve stok (InventoryBook) bilgisini birleştirip
/// rezervasyon ve malzeme ihtiyacını hesaplar. Durum tutmaz: her çağrıda güncel veriyle hesaplar.
/// Üç kaynaktan biri değişince <see cref="Changed"/> tetiklenir.
/// </summary>
public sealed class MaterialPlanner
{
    private readonly Workspace _workspace;
    private readonly QuoteBook _quotes;
    private readonly InventoryBook _inventory;

    public MaterialPlanner(Workspace workspace, QuoteBook quotes, InventoryBook inventory)
    {
        _workspace = workspace;
        _quotes = quotes;
        _inventory = inventory;

        // QuoteBook, Workspace değişikliklerini de "Prices" olarak yayınlar; ayrıca Workspace'e abone olmaya gerek yok.
        _quotes.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _inventory.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    /// <summary>Onaylı tekliflerin rezervasyonları: teklif → (parça → adet).</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, int>> Reservations() =>
        MaterialRequirementService.Reservations(_quotes.Quotes, _workspace.FindProduct, _workspace.Catalog);

    /// <summary>Parça → Stok / Rezerve / Kullanılabilir.</summary>
    public IReadOnlyDictionary<Guid, PartStockStatus> StockStatus()
    {
        var reserved = MaterialRequirementService.TotalReserved(Reservations());
        return _workspace.Parts.ToDictionary(
            p => p.Id,
            p => new PartStockStatus(_inventory.StockOf(p.Id), reserved.GetValueOrDefault(p.Id)));
    }

    public RequirementResult Calculate(IReadOnlyList<Demand> demands) =>
        MaterialRequirementService.Calculate(demands, _workspace.Catalog, _inventory.OnHand, Reservations(), _workspace.Assumptions);
}

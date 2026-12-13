using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Bellekte depo: yapılan kayıtları sayar, böylece testler "kaydedildi mi" sorusunu yanıtlayabilir.</summary>
public sealed class InMemoryStore(WorkspaceData? initial = null) : IWorkspaceStore
{
    public WorkspaceData Data { get; private set; } = initial ?? WorkspaceData.Empty;
    public List<string> Log { get; } = [];

    public WorkspaceData Load() => Data;

    public void SaveAssumptions(Assumptions assumptions)
    {
        Log.Add("assumptions");
        Data = Data with { Assumptions = assumptions };
    }

    public void SaveProduct(Product product)
    {
        Log.Add($"product:{product.Name}");
        Data = Data with { Products = [.. Data.Products.Where(p => p.Id != product.Id), product] };
    }

    public void DeleteProduct(Guid productId)
    {
        Log.Add("delete-product");
        Data = Data with { Products = [.. Data.Products.Where(p => p.Id != productId)] };
    }

    public void SavePart(Part part)
    {
        Log.Add($"part:{part.Key}");
        Data = Data with { Parts = [.. Data.Parts.Where(p => p.Id != part.Id), part] };
    }

    public void DeletePart(Guid partId)
    {
        Log.Add("delete-part");
        Data = Data with { Parts = [.. Data.Parts.Where(p => p.Id != partId)] };
    }

    public void ReplaceAll(WorkspaceData data)
    {
        Log.Add("replace-all");
        Data = data;
    }
}

public sealed class FakeDialogs(bool confirm = true) : IDialogService
{
    public List<string> Shown { get; } = [];

    public bool Confirm(string title, string message)
    {
        Shown.Add($"confirm:{title}");
        return confirm;
    }

    public void ShowError(string title, string message) => Shown.Add($"error:{title}");

    public void ShowInfo(string title, string message) => Shown.Add($"info:{title}");
}

public static class TestWorkspace
{
    /// <summary>
    /// P10 benzeri tek ürün (BOM: 2 × "10K|R_0805" @ 0,5) ve anında kayıt yapan çalışma alanı.
    /// </summary>
    public static (Workspace Workspace, InMemoryStore Store, Product Product, Part Part) Create()
    {
        var part = new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m };
        var product = new Product
        {
            Inputs = ReferenceData.P10,
            Bom = [new BomLine { Number = "1", Ref = "R1,R2", Value = "10k", Footprint = "R_0805_2012Metric", QuantityPerBoard = 2 }],
        };
        var store = new InMemoryStore(new WorkspaceData(Assumptions.Default, [product], [part]));
        var workspace = new Workspace(store, new ImmediatePersistence());
        workspace.Load();
        return (workspace, store, product, part);
    }
}

/// <summary>Bellekte teklif deposu.</summary>
public sealed class InMemoryQuoteStore : FiyatHesaplama.Core.Abstractions.IQuoteStore
{
    public Dictionary<Guid, FiyatHesaplama.Core.Quotes.Quote> Saved { get; } = [];

    public IReadOnlyList<FiyatHesaplama.Core.Quotes.Quote> LoadQuotes() => [.. Saved.Values];

    public void SaveQuote(FiyatHesaplama.Core.Quotes.Quote quote) => Saved[quote.Id] = quote;

    public void DeleteQuote(Guid quoteId) => Saved.Remove(quoteId);
}

/// <summary>Sabit saat: teklif tarihi ve numarası testte belirli olsun.</summary>
public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>Bellekte stok deposu.</summary>
public sealed class InMemoryStockStore : FiyatHesaplama.Core.Abstractions.IStockStore
{
    public List<FiyatHesaplama.Core.Inventory.StockMovement> Saved { get; } = [];
    public FiyatHesaplama.Core.Inventory.CartExportFormat Format { get; set; } = FiyatHesaplama.Core.Inventory.CartExportFormat.Default;

    public IReadOnlyList<FiyatHesaplama.Core.Inventory.StockMovement> LoadMovements() => [.. Saved];

    public void AddMovements(IReadOnlyList<FiyatHesaplama.Core.Inventory.StockMovement> movements) => Saved.AddRange(movements);

    public FiyatHesaplama.Core.Inventory.CartExportFormat LoadCartFormat() => Format;

    public void SaveCartFormat(FiyatHesaplama.Core.Inventory.CartExportFormat format) => Format = format;
}

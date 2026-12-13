using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Rates;

namespace FiyatHesaplama.ViewModels.Services;

[Flags]
public enum WorkspaceChangeKind
{
    Assumptions = 1,

    /// <summary>Tek bir ürünün girdileri, iskontosu veya BOM'u değişti (ProductId dolu).</summary>
    Product = 2,

    /// <summary>Ürün eklendi, silindi veya sırası değişti.</summary>
    ProductList = 4,

    /// <summary>Parça veritabanı değişti: katalog ve kullanım sayıları yeniden hesaplandı.</summary>
    Parts = 8,

    All = Assumptions | Product | ProductList | Parts,
}

/// <param name="Source">Değişikliği yapan nesne. Bir editör kendi yaptığı değişikliğe tepki vermemek için kullanır.</param>
public sealed record WorkspaceChangedEventArgs(WorkspaceChangeKind Kind, Guid? ProductId = null, object? Source = null);

/// <summary>
/// Uygulamanın bellekteki tek doğruluk kaynağı: varsayımlar, ürünler ve parça kataloğu.
/// <list type="bullet">
/// <item>Tüm ekranlar veriyi buradan okur, değişikliği buraya yazar; <see cref="Changed"/> ile birbirlerinden haberdar olur.</item>
/// <item>Veri değişmez record'lardır; güncelleme "eskisini al → with ile yenisini üret → yerine koy" şeklindedir.</item>
/// <item>Her değişiklik <see cref="IPersistenceScheduler"/> üzerinden gecikmeli olarak depoya yazılır.</item>
/// </list>
/// Arayüz iş parçacığından kullanılmak üzere tasarlanmıştır (olaylar çağıran iş parçacığında tetiklenir).
/// </summary>
/// <param name="clock">Fiyat tarihi ve yaş uyarıları için "bugün" (testlerde sabit saat).</param>
public sealed class Workspace(IWorkspaceStore store, IPersistenceScheduler persistence, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private readonly List<Product> _products = [];
    private List<Part> _parts = [];

    public Assumptions Assumptions { get; private set; } = Assumptions.Default;

    /// <summary>Sıralı ürün listesi.</summary>
    public IReadOnlyList<Product> Products => _products;

    /// <summary>Arşivlenmemiş ürünler: seçim listeleri, karşılaştırma ve kur etkisi bunları kullanır (bölüm 19).</summary>
    public IReadOnlyList<Product> ActiveProducts => _products.Where(p => !p.IsArchived).ToList();

    public IReadOnlyList<Part> Parts => _parts;

    public PartCatalog Catalog { get; private set; } = new([]);

    /// <summary>Ana kayıt kimliği → ona bağlanan BOM satırı sayısı (eş değer ve kılıf eşleşmeleri dahil).</summary>
    public IReadOnlyDictionary<Guid, int> PartUsage { get; private set; } = new Dictionary<Guid, int>();

    public event EventHandler<WorkspaceChangedEventArgs>? Changed;

    // ------------------------------------------------------------------ yükleme

    public void Load() => Apply(store.Load());

    /// <summary>Tüm veriyi değiştirir ve hemen kaydeder (Excel'den içe aktarma).</summary>
    public void ReplaceAll(WorkspaceData data)
    {
        persistence.Flush();      // bekleyen eski yazmalar yeni verinin üzerine yazmasın
        store.ReplaceAll(data);
        Apply(data);
    }

    private void Apply(WorkspaceData data)
    {
        // Önce kopyala, sonra temizle: data kendi listelerimizden kurulmuş olabilir (ör. ReplaceAll(new(…, Products, …))).
        var products = data.Products.OrderBy(p => p.SortOrder).ToList();
        Assumptions = data.Assumptions;
        _products.Clear();
        _products.AddRange(products);
        _parts = [.. data.Parts];
        RebuildDerived();
        Raise(WorkspaceChangeKind.All);
    }

    // ------------------------------------------------------------------ fiyatlama

    /// <summary>Bir ürünü güncel katalog ve varsayımlarla fiyatlar (tüm ekranlar bunu kullanır).</summary>
    public ProductPricing Price(Product product, int? quantityOverride = null) =>
        ProductPricingService.Price(product, Catalog, Assumptions, quantityOverride);

    // ------------------------------------------------------------------ fiyat ve kur yaşı (bölüm 18)

    public DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().Date);

    /// <summary>Şu an (yerel saat; rapor tarihi gibi).</summary>
    public DateTime Now => _clock.GetLocalNow().DateTime;

    public bool IsPriceStale(Part part) => PriceAge.IsStale(part, Today, Assumptions.PriceAgeWarningDays);

    /// <summary>Ürünün BOM'unda fiyatı eşikten eski parçalar.</summary>
    public IReadOnlyList<Part> StalePartsOf(Product product) =>
        PriceAge.StaleParts(product, Catalog, Today, Assumptions.PriceAgeWarningDays);

    /// <summary>Kurun tarihi eşikten eski ya da bilinmiyor.</summary>
    public bool IsRateStale => ExchangeRates.IsStale(Assumptions.UsdTryDate, Today, Assumptions.RateAgeWarningDays);

    // ------------------------------------------------------------------ varsayımlar

    public void UpdateAssumptions(Assumptions assumptions, object? source = null)
    {
        if (assumptions == Assumptions) return;
        var rateChanged = assumptions.UsdTry != Assumptions.UsdTry;
        Assumptions = assumptions;
        if (rateChanged) RebuildDerived();   // USD fiyatlı parçaların TL maliyeti kurla değişir
        persistence.Schedule("assumptions", () => store.SaveAssumptions(assumptions));
        Raise(WorkspaceChangeKind.Assumptions, source: source);
    }

    // ------------------------------------------------------------------ ürünler

    public Product? FindProduct(Guid id) => _products.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Ürünün bir kısmını günceller. <paramref name="update"/> her zaman EN GÜNCEL kaydı alır;
    /// böylece ürün ekranı girdileri, BOM ekranı satırları değiştirse de birbirinin değişikliğini ezmez.
    /// </summary>
    public void UpdateProduct(Guid id, Func<Product, Product> update, object? source = null)
    {
        var index = _products.FindIndex(p => p.Id == id);
        if (index < 0) return;

        var previous = _products[index];
        var updated = update(previous);
        if (updated == previous) return;
        _products[index] = updated;

        persistence.Schedule($"product:{id}", () => store.SaveProduct(updated));
        if (!ReferenceEquals(updated.Bom, previous.Bom)) RebuildUsage();   // kullanım sayıları yalnızca BOM'a bağlı
        Raise(WorkspaceChangeKind.Product, id, source);
    }

    public Product AddProduct(string name)
    {
        var product = Product.CreateNew(name, NextSortOrder());
        _products.Add(product);
        persistence.Schedule($"product:{product.Id}", () => store.SaveProduct(product));
        Raise(WorkspaceChangeKind.ProductList, product.Id);
        return product;
    }

    public Product? DuplicateProduct(Guid id)
    {
        var original = FindProduct(id);
        if (original is null) return null;

        var copy = original.Duplicate($"{original.Name} (kopya)", NextSortOrder());
        _products.Add(copy);
        persistence.Schedule($"product:{copy.Id}", () => store.SaveProduct(copy));
        RebuildUsage();
        Raise(WorkspaceChangeKind.ProductList, copy.Id);
        return copy;
    }

    /// <summary>"Yeni revizyon olarak kaydet" (bölüm 19): ürünün kopyası yeni BOM ve revizyon adıyla eklenir.</summary>
    public Product? AddRevision(Guid sourceId, string revision, IReadOnlyList<BomLine> bom)
    {
        var source = FindProduct(sourceId);
        if (source is null) return null;

        var copy = source.NewRevision(revision, bom, NextSortOrder());
        _products.Add(copy);
        persistence.Schedule($"product:{copy.Id}", () => store.SaveProduct(copy));
        RebuildUsage();
        Raise(WorkspaceChangeKind.ProductList, copy.Id);
        return copy;
    }

    /// <summary>
    /// Ürünü arşivler ya da arşivden çıkarır. Liste üyeliği değiştiği için ProductList olayı yayınlanır;
    /// ürün silinmediğinden onu kullanan teklifler etkilenmez.
    /// </summary>
    public void SetArchived(Guid id, bool archived)
    {
        var index = _products.FindIndex(p => p.Id == id);
        if (index < 0 || _products[index].IsArchived == archived) return;

        var updated = _products[index] with { IsArchived = archived };
        _products[index] = updated;
        persistence.Schedule($"product:{id}", () => store.SaveProduct(updated));
        Raise(WorkspaceChangeKind.ProductList, id);
    }

    public void DeleteProduct(Guid id)
    {
        if (_products.RemoveAll(p => p.Id == id) == 0) return;
        persistence.Schedule($"product:{id}", () => store.DeleteProduct(id));
        RebuildUsage();
        Raise(WorkspaceChangeKind.ProductList, id);
    }

    private int NextSortOrder() => _products.Count == 0 ? 0 : _products.Max(p => p.SortOrder) + 1;

    // ------------------------------------------------------------------ parçalar

    public Part? FindPart(Guid id) => _parts.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Parçayı ekler veya günceller; katalog yeniden kurulur ve tüm ürünler yeniden fiyatlanır.
    /// Fiyat tarihi burada damgalanır: fiyat değiştiyse bugün, değişmediyse eski tarih (bölüm 18).
    /// </summary>
    public void SavePart(Part part, object? source = null)
    {
        var index = _parts.FindIndex(p => p.Id == part.Id);
        var previous = index >= 0 ? _parts[index] : null;
        part = PriceAge.Stamp(part, previous, Today);

        // Bir anahtarın tek "ana" kaydı olur. Yeni kayıt ya da anahtarı değişen kayıt mevcut anayı ele geçirmez
        // (alternatif olarak girer); alternatif bir kaydın açıkça "ana" yapılması ise eski anayı alternatife çevirir.
        var demoted = new List<Part>();
        var rivals = _parts.Where(p => p.Id != part.Id && p.IsPrimary && SameKey(p, part)).ToList();
        if (part.IsPrimary && rivals.Count > 0)
        {
            if (previous is { IsPrimary: false } && SameKey(previous, part)) demoted.AddRange(rivals.Select(p => p with { IsPrimary = false }));
            else if (previous is null || !SameKey(previous, part)) part = part with { IsPrimary = false };
        }

        if (index >= 0 && _parts[index] == part && demoted.Count == 0) return;
        if (index >= 0) _parts[index] = part; else _parts.Add(part);
        foreach (var d in demoted) Store(d);

        persistence.Schedule($"part:{part.Id}", () => store.SavePart(part));
        RebuildDerived();
        Raise(WorkspaceChangeKind.Parts, source: source);
    }

    public void DeletePart(Guid id)
    {
        if (_parts.RemoveAll(p => p.Id == id) == 0) return;
        foreach (var other in _parts.Where(p => p.LinkedAlternativeIds.Contains(id)).ToList())
            Store(other with { LinkedAlternativeIds = other.LinkedAlternativeIds.Where(x => x != id).ToList() });
        persistence.Schedule($"part:{id}", () => store.DeletePart(id));
        RebuildDerived();
        Raise(WorkspaceChangeKind.Parts);
    }

    /// <summary>
    /// Aynı fiziksel parçanın kayıtlarını <paramref name="targetId"/> kaydında birleştirir (<see cref="PartMerge.Merge"/>):
    /// kaynaklar silinir, değerleri eş değer olur; diğer parçaların elle bağları ve ürünlerin alternatif onayları hedefe
    /// çevrilir. Stok ve teklif onayları çağıranın işidir (PartMergeService). Fiyat tarihi korunur.
    /// </summary>
    /// <returns>Birleşik kayıt; hedef ya da kaynak yoksa null.</returns>
    public Part? MergeParts(Guid targetId, IReadOnlyCollection<Guid> sourceIds)
    {
        if (FindPart(targetId) is not { } target) return null;
        var sources = sourceIds.Where(id => id != targetId).Select(FindPart).OfType<Part>().ToList();
        if (sources.Count == 0) return null;

        var merged = PartMerge.Merge(target, sources);
        var ids = sources.Select(s => s.Id).ToHashSet();
        _parts.RemoveAll(p => ids.Contains(p.Id));
        foreach (var id in ids) persistence.Schedule($"part:{id}", () => store.DeletePart(id));
        Store(merged);
        foreach (var other in _parts.ToList())
            if (other.Id != merged.Id && PartMerge.RemapLinks(other, ids, merged.Id) is { } relinked) Store(relinked);

        for (var i = 0; i < _products.Count; i++)
            if (PartMerge.RemapProduct(_products[i], ids, merged.Id) is { } product)
            {
                _products[i] = product;
                persistence.Schedule($"product:{product.Id}", () => store.SaveProduct(product));
            }

        RebuildDerived();
        Raise(WorkspaceChangeKind.Parts | WorkspaceChangeKind.ProductList);
        return merged;
    }

    /// <summary>Bir eş değeri ana kayıttan ayırıp kendi kaydına çevirir (<see cref="PartMerge.Split"/>). Yeni kaydı döner.</summary>
    public Part? SplitAlias(Guid partId, string alias)
    {
        if (FindPart(partId) is not { } main) return null;
        var (updated, separated) = PartMerge.Split(main, alias);
        Store(updated);
        _parts.Add(separated);
        persistence.Schedule($"part:{separated.Id}", () => store.SavePart(separated));
        RebuildDerived();
        Raise(WorkspaceChangeKind.Parts);
        return separated;
    }

    public int UsageOf(Part part) => PartUsage.GetValueOrDefault(Catalog.Find(part.Key)?.Id ?? part.Id);

    // ------------------------------------------------------------------ alternatifler

    /// <summary>Kaydı kendi Değer + Kılıf anahtarının ana kaydı yapar; maliyet artık bundan hesaplanır.</summary>
    public void SetPrimary(Guid partId)
    {
        if (FindPart(partId) is { IsPrimary: false } part) SavePart(part with { IsPrimary = true });
        else if (FindPart(partId) is { } p && !Catalog.IsPrimaryOfKey(p))
        {
            // Eski veride birden çok "ana" olabilir: diğerlerini alternatife çevir.
            foreach (var rival in _parts.Where(x => x.Id != p.Id && x.IsPrimary && SameKey(x, p)).ToList()) Store(rival with { IsPrimary = false });
            RebuildDerived();
            Raise(WorkspaceChangeKind.Parts);
        }
    }

    /// <summary>İki parçayı elle alternatif olarak bağlar (iki yönlü; bağ yalnızca <paramref name="a"/> tarafında saklanır).</summary>
    public void LinkAlternatives(Guid a, Guid b)
    {
        if (a == b || FindPart(a) is not { } part || FindPart(b) is null) return;
        if (part.LinkedAlternativeIds.Contains(b) || FindPart(b)!.LinkedAlternativeIds.Contains(a)) return;
        Store(part with { LinkedAlternativeIds = [.. part.LinkedAlternativeIds, b] });
        RebuildDerived();
        Raise(WorkspaceChangeKind.Parts);
    }

    /// <summary>Elle bağı kaldırır (hangi tarafta saklandığına bakmadan).</summary>
    public void UnlinkAlternatives(Guid a, Guid b)
    {
        var changed = false;
        foreach (var (owner, other) in new[] { (a, b), (b, a) })
            if (FindPart(owner) is { } part && part.LinkedAlternativeIds.Contains(other))
            {
                Store(part with { LinkedAlternativeIds = part.LinkedAlternativeIds.Where(x => x != other).ToList() });
                changed = true;
            }
        if (!changed) return;
        RebuildDerived();
        Raise(WorkspaceChangeKind.Parts);
    }

    /// <summary>
    /// Ürün düzeyinde alternatif onayı: BOM satırı artık bu parçayı kullanır (maliyet, ihtiyaç, stok).
    /// <paramref name="partId"/> null ise onay kaldırılır, ana kayda dönülür.
    /// </summary>
    public void SetSubstitute(Guid productId, Guid bomLineId, Guid? partId, object? source = null) =>
        UpdateProduct(productId, p => p with
        {
            Bom = p.Bom.Select(l => l.Id == bomLineId ? l with { SubstitutePartId = partId } : l).ToList(),
        }, source);

    private static bool SameKey(Part a, Part b) => string.Equals(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);

    /// <summary>Bellekteki kaydı değiştirir ve kaydetmeyi planlar (katalog ve olay çağıranın işi).</summary>
    private void Store(Part part)
    {
        var index = _parts.FindIndex(p => p.Id == part.Id);
        if (index < 0) return;
        _parts[index] = part;
        persistence.Schedule($"part:{part.Id}", () => store.SavePart(part));
    }

    // ------------------------------------------------------------------ yardımcılar

    private void RebuildDerived()
    {
        // Hesaplar etkin fiyatı kullanır: seçili tedarikçinin fiyatı güncel kurla TL'ye çevrilir (ham kayıt değişmez).
        Catalog = new PartCatalog(_parts.Select(p => SupplierPricing.Effective(p, Assumptions.UsdTry)));
        RebuildUsage();
    }

    private void RebuildUsage() => PartUsage = Core.Bom.PartUsage.CountByPart(_products, Catalog);

    private void Raise(WorkspaceChangeKind kind, Guid? productId = null, object? source = null) =>
        Changed?.Invoke(this, new WorkspaceChangedEventArgs(kind, productId, source));
}

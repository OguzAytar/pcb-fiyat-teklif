using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Pricing;

namespace FiyatHesaplama.Core.Domain;

/// <summary>
/// Ürün başına iskonto ayarı: kullanıcının sabitlediği alan ve değeri (bölüm 6).
/// Diğer iki alan her zaman bundan hesaplanır, bu yüzden yalnızca bu ikili saklanır.
/// </summary>
public sealed record DiscountSetting(DiscountMode Mode, decimal Value)
{
    public static DiscountSetting None { get; } = new(DiscountMode.Percent, 0m);
}

/// <summary>
/// Bir PCB ürünü: hesap girdileri, iskonto ayarı ve BOM'u. Değişmezdir;
/// düzenleme <c>with</c> ile yeni bir kopya üretir (Workspace tek doğruluk kaynağıdır).
/// </summary>
public sealed record Product
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Listede görünme sırası.</summary>
    public int SortOrder { get; init; }

    /// <summary>Revizyon (ör. "V03"). Bölüm 19'da BOM karşılaştırmasında kullanılacak.</summary>
    public string Revision { get; init; } = "";

    public ProductInputs Inputs { get; init; } = new();

    public DiscountSetting Discount { get; init; } = DiscountSetting.None;

    public IReadOnlyList<BomLine> Bom { get; init; } = [];

    /// <summary>
    /// Arşivlenmiş (ör. yerine yeni revizyon gelmiş) ürün: listelerde ve seçimlerde gizlenir, silinmez.
    /// Onu kullanan teklifler çalışmaya devam eder; arşivden her zaman çıkarılabilir (bölüm 19).
    /// </summary>
    public bool IsArchived { get; init; }

    public string Name => Inputs.Name;

    /// <summary>Yeni kimliklerle derin kopya ("Kopyala" komutu). BOM satırları da yeni Id alır.</summary>
    public Product Duplicate(string newName, int sortOrder) => this with
    {
        Id = Guid.NewGuid(),
        SortOrder = sortOrder,
        Inputs = Inputs with { Name = newName },
        Bom = Bom.Select(l => l with { Id = Guid.NewGuid() }).ToList(),
        IsArchived = false,                                  // kopya her zaman etkin başlar
    };

    /// <summary>
    /// "Yeni revizyon olarak kaydet" (bölüm 19): girdiler ve iskonto aynı, BOM ve revizyon yeni, kimlikler yeni.
    /// Ad eski revizyonla bitiyorsa revizyon kısmı değiştirilir ("Kart V03" → "Kart V04"), değilse sona eklenir.
    /// </summary>
    public Product NewRevision(string revision, IReadOnlyList<BomLine> bom, int sortOrder)
    {
        revision = revision.Trim();
        var baseName = Revision.Length > 0 && Name.EndsWith(Revision, StringComparison.OrdinalIgnoreCase)
            ? Name[..^Revision.Length].TrimEnd()
            : Name;
        var copy = Duplicate($"{baseName} {revision}".Trim(), sortOrder);
        return copy with { Revision = revision, Bom = bom.Select(l => l with { Id = Guid.NewGuid() }).ToList() };
    }

    /// <summary>Yeni ürün için varsayılan girdiler (sade, hesaplanabilir başlangıç).</summary>
    public static Product CreateNew(string name, int sortOrder) => new()
    {
        SortOrder = sortOrder,
        Inputs = new ProductInputs { Name = name, Margin = 0.80m, Quantity = 20 },
    };
}

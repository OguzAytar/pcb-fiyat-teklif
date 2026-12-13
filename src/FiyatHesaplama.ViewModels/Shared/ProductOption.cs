namespace FiyatHesaplama.ViewModels.Shared;

/// <summary>Ürün seçim kutularındaki bir seçenek (BOM sayfası, teklif satırı ekleme).</summary>
public sealed record ProductOption(Guid Id, string Name)
{
    public override string ToString() => Name;
}

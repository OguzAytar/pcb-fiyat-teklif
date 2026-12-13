using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.ViewModels.Shared;

namespace FiyatHesaplama.ViewModels.Quotes;

/// <summary>
/// Teklif satırındaki ürünün alternatifi olan bir parçası: hangi referanslarda geçtiği, bu teklif için kaç adet
/// gerektiği ve seçenekler. Açılır listeden farklı bir kayıt seçmek editörden onay ister (<see cref="Chosen"/>);
/// onay verilmezse editör satırları yeniden kurar, seçim eski hâline döner.
/// </summary>
public sealed partial class QuoteSubstitutionRow : ObservableObject
{
    private readonly bool _ready;

    public QuoteSubstitutionRow(Guid basePartId, string refs, int needed, IReadOnlyList<SubstituteChoice> choices)
    {
        BasePartId = basePartId;
        Refs = refs;
        Needed = needed;
        Choices = choices;
        _selected = choices.FirstOrDefault(c => c.IsCurrent);
        _ready = true;
    }

    /// <summary>Ürünün kullandığı parça (teklif onayı bunun yerine geçer).</summary>
    public Guid BasePartId { get; }

    public string Refs { get; }

    /// <summary>Bu teklif satırı için gereken adet = Kartta adet × satır adedi.</summary>
    public int Needed { get; }

    public IReadOnlyList<SubstituteChoice> Choices { get; }

    public SubstituteChoice? Current => Choices.FirstOrDefault(c => c.IsCurrent);

    public string BaseTitle => Choices.FirstOrDefault(c => c.IsBase)?.Title ?? "";

    /// <summary>Teklifte ürününkinden farklı bir parça kullanılıyor.</summary>
    public bool IsSubstituted => Current is { IsBase: false };

    /// <summary>Kullanılan parçanın kullanılabilir stoğu ihtiyaca yetmiyor.</summary>
    public bool IsShort => Current?.Available is { } a && a < Needed;

    [ObservableProperty] private SubstituteChoice? _selected;

    /// <summary>Kullanıcı farklı bir seçenek seçti (onay editörde sorulur).</summary>
    public event EventHandler<SubstituteChoice>? Chosen;

    partial void OnSelectedChanged(SubstituteChoice? value)
    {
        if (_ready && value is { IsCurrent: false }) Chosen?.Invoke(this, value);
    }
}

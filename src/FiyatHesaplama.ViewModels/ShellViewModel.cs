using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using FiyatHesaplama.ViewModels.Bom;
using FiyatHesaplama.ViewModels.Comparison;
using FiyatHesaplama.ViewModels.Import;
using FiyatHesaplama.ViewModels.Inventory;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Parts;
using FiyatHesaplama.ViewModels.Products;
using FiyatHesaplama.ViewModels.Quotes;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Settings;

namespace FiyatHesaplama.ViewModels;

/// <summary>
/// Ana pencere: sayfa listesi (sekmeler), sayfalar arası gezinme ve kayıt hatası bildirimi.
/// Yeni bir sayfa eklemek = ViewModel'ini yazmak, DI'ya kaydetmek, buradaki listeye eklemek ve View'da DataTemplate tanımlamak.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IRecipient<NavigateMessage>
{
    public ShellViewModel(
        ProductsPageViewModel products,
        ComparisonPageViewModel comparison,
        QuotesPageViewModel quotes,
        RequirementsPageViewModel requirements,
        StockPageViewModel stock,
        BomPageViewModel bom,
        PartsPageViewModel parts,
        AssumptionsPageViewModel assumptions,
        ImportPageViewModel import,
        IPersistenceScheduler persistence,
        IUiDispatcher dispatcher,
        IMessenger messenger)
    {
        Pages = [products, comparison, quotes, requirements, stock, bom, parts, assumptions, import];
        _selectedPage = products;

        messenger.RegisterAll(this);
        persistence.Failed += (_, ex) => dispatcher.Post(() => SaveError = $"Kaydedilemedi: {ex.Message}");
    }

    public IReadOnlyList<PageViewModel> Pages { get; }

    [ObservableProperty]
    private PageViewModel _selectedPage;

    /// <summary>Son kayıt hatası (durum çubuğunda kırmızı). Bir sonraki başarılı işlemde silinmez; kullanıcı kapatır.</summary>
    [ObservableProperty]
    private string? _saveError;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void DismissSaveError() => SaveError = null;

    public void Receive(NavigateMessage message)
    {
        if (Pages.FirstOrDefault(p => p.GetType() == message.PageType) is { } page) SelectedPage = page;
    }
}

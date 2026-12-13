namespace FiyatHesaplama.ViewModels.Services;

/// <summary>
/// Sekmeler arasında ortak "seçili ürün". Ürünler sekmesinde seçilen ürün BOM sekmesinde de seçili gelir.
/// </summary>
public sealed class ProductSelection
{
    private Guid? _productId;

    public Guid? ProductId
    {
        get => _productId;
        set
        {
            if (_productId == value) return;
            _productId = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;
}

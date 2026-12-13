namespace FiyatHesaplama.ViewModels;

/// <summary>
/// Sayfalar arası mesajlar (CommunityToolkit WeakReferenceMessenger). Sayfalar birbirini tanımaz;
/// örneğin BOM sayfası "parça ekle" ister, Parça sayfası ve Shell kendi işini yapar.
/// </summary>
/// <param name="PageType">Gidilecek sayfanın ViewModel türü.</param>
public sealed record NavigateMessage(Type PageType);

/// <summary>BOM'daki fiyatsız bir satır için parça veritabanına yeni kayıt ekleme isteği (bölüm 7).</summary>
public sealed record AddPartRequestedMessage(string Value, string Package);

/// <summary>Var olan bir parça kaydını açma isteği (ör. eşleşmiş ama fiyatı boş).</summary>
public sealed record OpenPartRequestedMessage(Guid PartId);

/// <summary>
/// Bir ürünün BOM'unu açma isteği (ör. ürün ekranındaki "fiyatsız BOM satırı" uyarısından).
/// BOM sayfası ürünü seçer; <paramref name="OnlyUnpriced"/> ise yalnızca fiyatsız satırları gösterir.
/// </summary>
public sealed record OpenBomRequestedMessage(Guid ProductId, bool OnlyUnpriced);

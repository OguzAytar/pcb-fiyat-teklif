using FiyatHesaplama.Core.Inventory;

namespace FiyatHesaplama.Core.Abstractions;

/// <summary>
/// Stok hareketleri deposu. Yalnızca ekleme yapılır: hareketler değiştirilmez ve silinmez (bölüm 12).
/// </summary>
public interface IStockStore
{
    IReadOnlyList<StockMovement> LoadMovements();

    /// <summary>Hareketleri tek işlemde ekler (ör. "satın alındı" ile birden çok giriş).</summary>
    void AddMovements(IReadOnlyList<StockMovement> movements);

    /// <summary>
    /// Parça birleştirme: kaynak parçaların tüm hareketleri hedef parçaya taşınır (geçmiş tek kayıtta toplanır, toplam
    /// değişmez). Hareketlerin kendisi değişmez; yalnızca parça kimliği.
    /// </summary>
    void ReassignMovements(IReadOnlyCollection<Guid> fromPartIds, Guid toPartId);

    CartExportFormat LoadCartFormat();

    void SaveCartFormat(CartExportFormat format);
}

/// <summary>Sayım dosyası okuyucu (Excel). Uygulama: FiyatHesaplama.Interop.</summary>
public interface IStockCountReader
{
    /// <summary>İlk sayfadan "Özdisan kodu + sayılan adet" satırlarını okur; okunamayan satırlar uyarı olur.</summary>
    (IReadOnlyList<CountedItem> Items, IReadOnlyList<string> Warnings) Read(string path);
}

/// <summary>Malzeme ihtiyacı çıktıları (Excel). Uygulama: FiyatHesaplama.Interop.</summary>
public interface IRequirementExporter
{
    /// <summary>Tedarikçi sepeti Excel olarak: ilk sayfa sepet, hiçbir tedarikçide kodu olmayanlar ikinci sayfada.</summary>
    void ExportCart(string path, SupplierCart cart, CartExportFormat format);

    /// <summary>Tüm ihtiyaç listesi (iç kullanım): satırlar (alınacağı tedarikçi ve koduyla), toplamlar ve eşleşmeyen BOM satırları.</summary>
    void ExportList(string path, RequirementResult result, string sourceDescription, PurchaseSuppliers suppliers);
}

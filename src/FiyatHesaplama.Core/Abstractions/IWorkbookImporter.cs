namespace FiyatHesaplama.Core.Abstractions;

/// <summary>
/// Excel'in bir ürün için kendi hesapladığı değerler (önbellekteki sonuçlar).
/// İçe aktarmadan sonra uygulamanın sonuçlarıyla karşılaştırmak için kullanılır.
/// </summary>
public sealed record ExcelReferenceValues(string ProductName, decimal? BomPricedTotal, decimal? TotalCost, decimal? PriceInclVat);

public sealed record WorkbookImportResult(
    WorkspaceData Data,
    IReadOnlyList<ExcelReferenceValues> ExcelValues,
    IReadOnlyList<string> Warnings);

/// <summary>"PCB Fiyat Hesaplama" Excel çalışma kitabını içe aktarır. Uygulama: FiyatHesaplama.Interop.</summary>
public interface IWorkbookImporter
{
    /// <exception cref="WorkbookImportException">Dosya okunamıyor veya beklenen sayfalar yoksa.</exception>
    WorkbookImportResult Import(string path);
}

public sealed class WorkbookImportException(string message, Exception? inner = null) : Exception(message, inner);

namespace FiyatHesaplama.Core.Models;

/// <summary>
/// Teklif PDF'inin başlığında ve altında görünen satıcı bilgileri. Hesaba girmez; yalnızca belge içindir.
/// Boş alanlar PDF'te hiç gösterilmez.
/// </summary>
/// <param name="Address">Çok satırlı olabilir.</param>
/// <param name="Contact">Telefon, e-posta, web: tek ya da çok satır.</param>
/// <param name="TaxInfo">Vergi dairesi / numarası.</param>
/// <param name="QuoteFooter">Her teklifin altına yazılan sabit not (ör. ödeme ve teslim koşulları).</param>
public sealed record CompanyProfile(
    string Name = "",
    string Address = "",
    string Contact = "",
    string TaxInfo = "",
    string QuoteFooter = "")
{
    public static CompanyProfile Empty { get; } = new();
}

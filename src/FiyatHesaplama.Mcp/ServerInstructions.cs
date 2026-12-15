namespace FiyatHesaplama.Mcp;

/// <summary>MCP <c>initialize</c> yanıtındaki sunucu talimatı: istemci yapay zekasına iş akışını ve alan kurallarını anlatır.</summary>
public static class ServerInstructions
{
    public const string Text = """
        PCB Fiyat ve Teklif: PCB kartlarının (ürünlerin) maliyet/satış fiyatı hesabı, parça veritabanı, BOM, teklif ve stok.
        Kullanıcının masaüstü uygulamasıyla aynı veritabanı kullanılır; yazdıklarınız uygulamada birkaç saniye içinde görünür.

        Kurallar:
        - Tüm fiyatlar TRY, KDV hariç ve adet başınadır (aksi yazmıyorsa). Yüzdeler 5 = %5 biçimindedir.
        - Fiyat UYDURMAYIN. Bir parçanın fiyatı bilinmiyorsa kullanıcıya sorun.
        - BOM satırı parça kaydına Değer + Kılıf ile bağlanır ("10K|R_0805"). Kayıt yoksa ya da fiyatı yoksa satır "Yok" olur ve
          maliyete 0 girer: teklif fiyatı olması gerekenden düşük çıkar.
        - Test noktası, montaj deliği, fiducial gibi satırlar "maliyetsiz" işaretlenir; parça kaydı gerekmez.

        İş akışı:
        - Teklif hazırlamadan önce calculate_price ile fiyatsız satırları (unpriced_lines) ve uyarıları kontrol edin; varsa
          kullanıcıya söyleyin.
        - Kur güncel değilse (usd_try_stale) kullanıcıya söyleyin; kur bu sunucudan güncellenmez, uygulamadan güncellenir.
        - Yazma araçlarında önce dry_run: true ile önizleyin, sonucu kullanıcıya gösterin, onaylarsa dry_run olmadan çağırın.
        - change_quote_status ve delete_part için kullanıcının açık onayını alın (confirm: true). Gönderilen teklifin fiyatı
          dondurulur ve sonradan değiştirilemez.
        - İlk yazmadan önce veritabanı otomatik yedeklenir; her yazma uygulamanın "Yapay zeka geçmişi" listesine düşer.
        """;
}

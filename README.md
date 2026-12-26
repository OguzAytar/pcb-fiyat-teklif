# PCB Fiyat ve Teklif

Elektronik kart (PCB + dizgi) üretimi yapan küçük atölyeler için maliyet, satış fiyatı ve teklif hazırlama uygulaması. Windows masaüstü (WPF, .NET 10).

Excel'de tutulan "PCB Fiyat Hesaplama" çalışma kitabının yerini alır; aynı formüllerle birebir aynı sonucu verir ve Excel dosyasını doğrudan içe aktarabilir.

## İndir

[Releases](https://github.com/OguzAytar/pcb-fiyat-teklif/releases) sayfasından:

- **`PcbFiyatTeklif-Setup-<sürüm>.exe`**: kurulum paketi (önerilen). Yönetici izni istemez; .NET kurulu olması gerekmez.
- **`PcbFiyatTeklif-<sürüm>-portable.zip`**: kurulumsuz sürüm. Zip'i bir klasöre açıp `PcbFiyatTeklif.exe`'yi çalıştırın. Exe'nin yanındaki `questpdf_fonts_lato.br` dosyası PDF üretimi için gereklidir, silmeyin.

Gereksinim: Windows 10/11, 64 bit.

## Neler yapar

- **Ürün maliyeti ve fiyatı**: PCB (USD → TRY), sabit giderler, kargo, montaj, test, malzeme (BOM) maliyetlerinden kâr marjıyla satış fiyatı. KDV hariç ve dahil; nihai birim fiyat ve sipariş toplamının güncel kurla dolar karşılığı.
- **İskonto**: yüzde, tutar ya da hedef fiyat. Hangi alana yazarsanız o sabitlenir.
- **Marj analizi**: efektif marj, başabaş ve taban fiyat; adet–fiyat tablosu; A/B senaryo karşılaştırma (marj, kur, adet).
- **BOM ve parça veritabanı**: KiCad CSV içe aktarma, kılıf/değer eşleştirme, satıra yazarken parça veritabanından öneri, eşleşmeyen satır uyarıları, revizyon karşılaştırma. Maliyetsiz satırlar (test noktası, montaj deliği, fiducial).
- **Tedarikçi fiyatları**: her parçaya tedarikçi başına tarihli fiyat (TRY ya da USD); maliyette hangisinin kullanılacağı seçilir. Aynı parçanın farklı adlı kayıtları eş değer olarak birleştirilip gerekirse yeniden ayrılabilir.
- **Alternatif parçalar**: aynı değer ve kılıfta birden çok marka (ana kayıt + alternatifler), elle bağlanan muadiller (ör. MAX3485ESA+ ↔ ST3485EB). Ürüne kalıcı ya da yalnızca bir teklife özel onay; teklif onayı müşteri fiyatını değiştirmez, stok ve satın almayı etkiler.
- **Teklifler**: çok ürünlü sepet, satır ve sepet iskontosu, durum akışı (Taslak → Gönderildi → Onaylandı → Üretildi), gönderilince fiyatların dondurulması.
- **Stok ve malzeme ihtiyacı**: siparişler için eksik malzeme listesi, stokta bulunan alternatifler, tedarikçi sepet dosyası (Özdisan ya da parçalara yazılan LCSC, Mouser… kodlarıyla).
- **Belgeler**: müşteriye PDF teklif (maliyet ve kâr içermez), iç kullanım için Excel raporu.
- **Tablolar**: Excel gibi sütun filtresi, Ctrl+F ile arama, değerine göre sıralama, gruplama; sütun genişliği, sırası ve gizliliği kalıcı.
- **Güvenlik**: otomatik yedekler, kur ve parça fiyatı yaşı uyarıları, eski ürün revizyonlarını arşivleme.

## Yapay zeka bağlantısı (MCP)

Claude ve MCP destekleyen diğer yapay zekalar sohbetten uygulamayı kullanabilir: parça arama ve fiyat girme, ürün
fiyatı hesaplama, KiCad BOM içe aktarma, teklif hazırlama ve PDF'ini üretme, stok ve malzeme ihtiyacı. Örnek:
*"PLC 6-5'ten 250 adet için ABC Otomasyon'a %5 iskontolu teklif hazırla, PDF'ini oluştur."*

- Kurulumla `PcbFiyatTeklif.Mcp.exe` gelir. Uygulamadaki **Yapay zeka** sekmesinden **Claude Desktop** ya da **VS Code**
  tek tıkla bağlanır (istemcinin ayar dosyası önce yedeklenir, diğer sunuculara dokunulmaz). **Claude Code** için aynı
  sekmede kopyalanabilir komut vardır: `claude mcp add --scope user pcb-fiyat -- "<kurulum klasörü>\PcbFiyatTeklif.Mcp.exe"`.
- Hesaplar uygulamadakiyle aynıdır. Yapay zekanın yaptığı değişiklik açık uygulamada birkaç saniye içinde görünür.
- Güvenlik: değişiklik yapan araçlar önce önizleme (`dry_run`) sunar; teklif durumunu değiştirmek ve parça silmek
  ayrıca onay (`confirm`) ister. İlk yazmadan önce veritabanı yedeklenir, her işlem **Yapay zeka geçmişi** listesine
  düşer. Fiyatsız parçası olan ürünle teklif, açık izin olmadan oluşturulmaz. Dosyalar yalnızca Belgeler, Masaüstü ve
  İndirilenler altında okunur/yazılır. Sunucu ağ dinlemez (yalnızca bu bilgisayardaki istemciler).
- Yapay zekaya alan kurallarını öğreten skill: [`skills/pcb-fiyat/SKILL.md`](skills/pcb-fiyat/SKILL.md) (Claude'a skill olarak
  eklenebilir ya da diğer yapay zekalara sistem talimatı olarak verilebilir).

## Verileriniz

Tüm veriler bilgisayarınızda, `%LOCALAPPDATA%\FiyatHesaplama` klasöründe tutulur (`fiyat.db` ve `Yedekler`). Uygulamayı güncellemek ya da kaldırmak bu klasörü silmez.

## Geliştirme

```powershell
dotnet build
dotnet test tests/FiyatHesaplama.Tests
```

Excel ile birebir karşılaştırma testleri için çalışma kitabının yolunu verin (verilmezse bu testler atlanır):

```powershell
$env:FIYAT_EXCEL = "C:\yol\PCB_Fiyat_Hesaplama.xlsx"; dotnet test tests/FiyatHesaplama.Tests
```

Sürüm paketi (kurulum + taşınabilir zip; [Inno Setup 6](https://jrsoftware.org/isinfo.php) gerekir):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.3.0
```

Proje yapısı: `Core` (hesap ve alan modeli, UI bağımsız) → `Data` (SQLite) ve `Interop` (Excel, PDF, CSV) → `ViewModels` (UI bağımsız) → `Composition` (ortak servis kayıtları) → `Wpf` (arayüz) ve `Mcp` (yapay zeka sunucusu, stdio). MCP planı: [`docs/MCP-PLAN.md`](docs/MCP-PLAN.md). Deneme için veritabanı yolu `FIYAT_DB` ortam değişkeniyle değiştirilebilir. Ayrıntılı şartname: [`prompt.md`](prompt.md).

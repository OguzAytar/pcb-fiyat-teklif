# PCB Fiyat ve Teklif

Elektronik kart (PCB + dizgi) üretimi yapan küçük atölyeler için maliyet, satış fiyatı ve teklif hazırlama uygulaması. Windows masaüstü (WPF, .NET 10).

Excel'de tutulan "PCB Fiyat Hesaplama" çalışma kitabının yerini alır; aynı formüllerle birebir aynı sonucu verir ve Excel dosyasını doğrudan içe aktarabilir.

## İndir

[Releases](https://github.com/OguzAytar/pcb-fiyat-teklif/releases) sayfasından:

- **`PcbFiyatTeklif-Setup-<sürüm>.exe`**: kurulum paketi (önerilen). Yönetici izni istemez; .NET kurulu olması gerekmez.
- **`PcbFiyatTeklif-<sürüm>-portable.zip`**: kurulumsuz sürüm. Zip'i bir klasöre açıp `PcbFiyatTeklif.exe`'yi çalıştırın. Exe'nin yanındaki `questpdf_fonts_lato.br` dosyası PDF üretimi için gereklidir, silmeyin.

Gereksinim: Windows 10/11, 64 bit.

## Neler yapar

- **Ürün maliyeti ve fiyatı**: PCB (USD → TRY), sabit giderler, kargo, montaj, test, malzeme (BOM) maliyetlerinden kâr marjıyla satış fiyatı. KDV hariç ve dahil.
- **İskonto**: yüzde, tutar ya da hedef fiyat. Hangi alana yazarsanız o sabitlenir.
- **Marj analizi**: efektif marj, başabaş ve taban fiyat; adet–fiyat tablosu; A/B senaryo karşılaştırma (marj, kur, adet).
- **BOM ve parça veritabanı**: KiCad CSV içe aktarma, kılıf/değer eşleştirme, eşleşmeyen satır uyarıları, revizyon karşılaştırma.
- **Alternatif parçalar**: aynı değer ve kılıfta birden çok marka (ana kayıt + alternatifler), elle bağlanan muadiller (ör. MAX3485ESA+ ↔ ST3485EB). Ürüne kalıcı ya da yalnızca bir teklife özel onay; teklif onayı müşteri fiyatını değiştirmez, stok ve satın almayı etkiler.
- **Teklifler**: çok ürünlü sepet, satır ve sepet iskontosu, durum akışı (Taslak → Gönderildi → Onaylandı → Üretildi), gönderilince fiyatların dondurulması.
- **Stok ve malzeme ihtiyacı**: siparişler için eksik malzeme listesi, stokta bulunan alternatifler, tedarikçi sepet dosyası (Özdisan ya da parçalara yazılan LCSC, Mouser… kodlarıyla).
- **Belgeler**: müşteriye PDF teklif (maliyet ve kâr içermez), iç kullanım için Excel raporu.
- **Güvenlik**: otomatik yedekler, kur ve parça fiyatı yaşı uyarıları, eski ürün revizyonlarını arşivleme.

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
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.1.0
```

Proje yapısı: `Core` (hesap ve alan modeli, UI bağımsız) → `Data` (SQLite) ve `Interop` (Excel, PDF, CSV) → `ViewModels` (UI bağımsız) → `Wpf` (arayüz). Ayrıntılı şartname: [`prompt.md`](prompt.md).

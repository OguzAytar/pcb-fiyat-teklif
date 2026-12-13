Görev: Aşağıda anlattığım Excel tabanlı "PCB Fiyat Hesaplama" aracını, C# ile yazılmış basit bir Windows masaüstü uygulamasına dönüştür. Tam çalışan, derlenebilir bir proje üret (tüm dosyaları ayrı ayrı ver). Arayüz dili Türkçe, sayı/para biçimi tr-TR (ondalık ayracı virgül, binlik ayracı nokta) olsun.

1. Teknik gereksinimler
.NET 10, WPF + Fluent tema (ThemeMode="System"), MVVM: CommunityToolkit.Mvvm (ObservableObject, RelayCommand).
İleride Avalonia'ya geçiş ihtimali var (şu an Mac ihtiyacı yok). Bu yüzden katmanlar ve kurallar şöyle:
- Çözüm yapısı: FiyatHesaplama.Core (modeller, CostCalculator, BOM eşleştirme, stok/ihtiyaç servisleri; UI bağımlılığı yok), FiyatHesaplama.Data (SQLite depoları), FiyatHesaplama.ViewModels (net10.0, Windows'a özgü olmayan hedef; WPF referansı YOK), FiyatHesaplama.Wpf (yalnızca View/XAML, converter, tema, uygulama girişi), FiyatHesaplama.Tests (xUnit).
- ViewModel'lerde System.Windows.* türleri kullanılmaz: Visibility, Brush, Color, MessageBox, Dispatcher, ICollectionView yok. Görünürlük bool, renk/durum enum ile (ör. MatchStatus.Yok) verilir; renge ve görünürlüğe çevirme View'daki converter'larda yapılır.
- Diyalog, dosya seçme, pano, yazdırma, tema ve UI thread işlemleri arayüzler üzerinden yapılır (IDialogService, IFilePickerService, IClipboardService, IDispatcher). WPF uygulamaları Wpf projesindedir, ViewModel'e DI ile verilir (Microsoft.Extensions.DependencyInjection).
- Code-behind yalnızca saf görsel işler içindir (odak, kaydırma). İş mantığı code-behind'da olmaz.
- XAML'de WPF'e özgü ve Avalonia'ya taşınması zor yapılar (karmaşık Trigger/MultiDataTrigger zincirleri, ControlTemplate'e gömülü mantık) yerine converter ve ViewModel durum özellikleri tercih edilir.
- tr-TR: Uygulama açılışında FrameworkElement.LanguageProperty.OverrideMetadata ile XmlLanguage "tr-TR" zorlanır (WPF binding'leri varsayılan olarak en-US kullanır). Biçimlendirme/ayrıştırma Core'daki tek bir yardımcıdan geçer.
Veri saklama: yerel SQLite (Microsoft.Data.Sqlite). Stok hareketleri, rezervasyonlar, teklif snapshot'ları ve yedekleme (bölüm 12, 11, 20) ilişkisel veri gerektirdiği için JSON kullanılmaz. Uygulama kapanıp açılınca her şey kalmalı.
Excel içe/dışa aktarma: ClosedXML. CSV içe aktarma da olsun.
Hesap mantığı arayüzden ayrı bir CostCalculator sınıfında olsun ve xUnit birim testleri yazılsın (aşağıdaki örnek sayılarla doğrulanacak).
Tüm parasal hesaplarda decimal kullan. Ekranda 2 ondalık göster, hesapta yuvarlama yapma.
Girdi değişince sonuçlar anında (canlı) güncellensin.
2. Genel mantık (Excel'deki yapı)
Uygulama, her biri bir PCB ürünü olan birden fazla ürün için kart başına maliyet, satış fiyatı, iskonto ve sipariş toplamlarını hesaplar. Excel'de 4 ürün sütun olarak yan yana duruyor (Kart Okuyucu V03, P10 Max485 Entegre, YÜKLEYİCİ V0.2, PLC). Uygulamada ürünler dinamik liste olmalı (ekle / sil / kopyala). Ürünler yan yana kıyaslanabilsin: bir karşılaştırma tablosu ve sağda "Tüm ürünler toplamı" sütunu.

3. Ekranlar
Ürünler ve Hesap (ana ekran): Sol tarafta ürün listesi, seçili ürünün girdileri ve hesap adımları. Üstte veya ayrı sekmede tüm ürünlerin karşılaştırma tablosu.
BOM (malzeme listesi): Her ürün için malzeme satırları.
Parça Veritabanı (Ürünler sayfasının karşılığı): Parça kataloğu.
Genel Varsayımlar: Tüm ürünlerin kullandığı ayarlar.
İçe/Dışa Aktar: Excel'e rapor, KiCad BOM CSV içe aktarma.
Teklifler (Sepet): Birden çok üründen farklı adetlerle toplu teklif (ör. 5 PLC + 5 Kart Okuyucu + 20 Ekran). Ayrıntı bölüm 11.
Stok: Parça bazında stok, rezerve ve kullanılabilir miktarlar ile hareket geçmişi. Ayrıntı bölüm 12.
Malzeme İhtiyacı: Ürün, teklif veya birden çok teklif için eksik malzemeler ve satın alma listesi. Ayrıntı bölüm 13–14.
Ayarlar / Yedekler: Kur güncelleme ve kur geçmişi, uyarı eşikleri, adet kademeleri, yedekleme ve geri yükleme. Ayrıntı bölüm 15–20.
4. Genel varsayımlar (varsayılan değerlerle)
Alan	Varsayılan	Açıklama
KDV oranı	%20	Tüm KDV hesapları için
Marj yöntemi	"Maliyet üzerinden"	Seçenekler: "Satış fiyatı üzerinden" / "Maliyet üzerinden"
Görünmeyen gider oranı	%25	Direkt maliyet üzerine (fire, hatalı üretim, zaman, kur farkı)
USD/TRY kuru	51,097	PCB fiyatı dolar girildiği için
Ücretsiz kargo eşiği (KDV dahil)	1.500 TRY	Özdisan malzeme siparişi için
Malzeme kargo ücreti	150 TRY / sipariş	Eşik altında uygulanır
5. Ürün girdileri (her ürün için)
Alan	Birim	Örnek (Kart Okuyucu)
Kâr marjı	%	80%
Sipariş adedi	kart	20
PCB birim fiyatı	USD/kart, KDV hariç	2
PCB sabit gider (stencil, kurulum)	TRY/sipariş	300
PCB kargo + gümrük	TRY/sipariş	200
Montaj / işçilik	TRY/kart	150
Test / programlama	TRY/kart	50
Eşleşmeyen malzemeler tahmini	TRY/kart, KDV hariç	0
Ambalaj + müşteriye kargo	TRY/kart	140
Malzeme kargosu (elle, opsiyonel)	TRY/sipariş	150 (diğer üç ürün: boş)
PCB birim fiyatı dolar girilir, TRY karşılığı otomatik hesaplanıp altında gösterilir: PCB_TRY = PCB_USD × USDTRY.

6. Hesap formülleri (sırayla, her ürün için)
Gösterim sırası: girdiler → malzeme → kart başına maliyet → satış fiyatı → iskonto → sipariş toplamları.

Malzeme (BOM'dan):

BOM_malzeme = BOM'daki "fiyatlanan" satırların toplamı (Tam + Yaklaşık + Tahmini eşleşenler, KDV hariç, kart başına).
Fiyatsız_satır_sayısı = eşleşmeyen satır sayısı (uyarı olarak göster).
Malzeme_toplamı = BOM_malzeme + Eşleşmeyen_tahmin
Malzeme_sipariş_KDVdahil = Malzeme_toplamı × Adet × (1 + KDV)
Malzeme_kargosu = Malzeme_kargosu_elle doluysa o değer (eşik kontrolü atlanır; 0 da geçerli bir değerdir)
                  aksi hâlde Malzeme_sipariş_KDVdahil >= KargoEşiği ? 0 : KargoÜcreti
  (Excel'de Kart Okuyucu sütununda kargo bilerek 150 yazılmıştır; bölüm 8 değerleri bunu içerir.
   Arayüzde elle girilen kargo, hesaplanan değerden farklıysa "elle" etiketiyle gösterilir.)
Kart başına maliyet (TRY/kart):

Malzeme = Malzeme_toplamı
PCB = PCB_TRY
PCB sabit gider + kargo (adede yayılmış) = (PCB_sabit + PCB_kargo) / Adet
Malzeme kargosu (adede yayılmış) = Malzeme_kargosu / Adet
Montaj, Test, Ambalaj = girdiler
Direkt_maliyet = yukarıdaki 7 kalemin toplamı
Görünmeyen_gider = Direkt_maliyet × GörünmeyenOran
Toplam_maliyet = Direkt_maliyet + Görünmeyen_gider
Toplam_sipariş_maliyeti = Toplam_maliyet × Adet
Satış fiyatı:

Marj yöntemi "Maliyet üzerinden": Fiyat_KDVhariç = Toplam_maliyet × (1 + Marj)
Marj yöntemi "Satış fiyatı üzerinden": Fiyat_KDVhariç = Toplam_maliyet / (1 − Marj) (marj ≥ %100 ise hata ver)
KDV = Fiyat_KDVhariç × KDV_oranı
Fiyat_KDVdahil = Fiyat_KDVhariç + KDV
Fiyat_KDVhariç_USD = Fiyat_KDVhariç / USDTRY
İskonto (KDV dahil fiyat üzerinden), üç alan birbirini hesaplar:
Kullanıcı bir "girdi türü" seçer ve tek bir değer girer; diğer ikisi hesaplanır.

Tür "İskonto %": İndirim_tutarı = Fiyat_KDVdahil × Değer
Tür "İskonto tutarı (TL)": İndirim_tutarı = Değer
Tür "İskontolu fiyat (TL)": İndirim_tutarı = Fiyat_KDVdahil − Değer
Sonra her durumda: İskontolu_fiyat = Fiyat_KDVdahil − İndirim_tutarı ve İskonto_% = Fiyat_KDVdahil = 0 ? 0 : İndirim_tutarı / Fiyat_KDVdahil
Arayüzde üç alanın üçü de görünsün. Seçilen tür düzenlenebilir, diğer ikisi salt okunur ve hesaplanan olarak işaretli olsun. İdeal olarak kullanıcı üç alandan herhangi birine yazınca o alan otomatik "sabitlenen" olsun (Excel'de bunu yapamadık; uygulamada yap). İskonto girdi türü ürün başına ayrı seçilsin.

Sipariş toplamları:

Satış toplamı (KDV hariç) = Fiyat_KDVhariç × Adet
Satış toplamı (KDV dahil) = Fiyat_KDVdahil × Adet
Ek olarak iskontolu toplam: İskontolu_fiyat × Adet
Karşılaştırma tablosunda tüm ürünlerin toplamı: toplam sipariş maliyeti ve satış toplamı (KDV dahil).
7. BOM ve parça eşleştirme (en kritik bölüm)
Her ürünün bir BOM'u var (KiCad çıktısı). BOM satırı alanları: Id, Ref (A1, C1, "R1, R2"…), Tasarım (Value) (ör. 10uF, MAX485ED-HTC), Ayak izi (ör. C_0805_2012Metric), Kartta adet.

Parça veritabanı alanları: Value, Kılıf, Anahtar, Özdisan ürün kodu, Üretici, Açıklama, Birim fiyat TRY (KDV hariç), Eşleşme türü (Tam / Yaklaşık / Tahmini), Kullanıldığı satır sayısı (otomatik), Not.
Ek alanlar (bölüm 12–13): Min. sipariş adedi (MOQ, varsayılan 1), Sipariş katı / paket adedi (varsayılan 1), Stok (otomatik, hareketlerden), Rezerve (otomatik), Kullanılabilir (otomatik), Kritik stok seviyesi (opsiyonel), Raf/konum (opsiyonel).

Eşleşme kuralı:

BOM satırının Kılıf değeri ayak izinin ilk iki _ parçasıdır (ör. C_0805_2012Metric → C_0805; SOIC-8_3.9x4.9mm_P1.27mm → SOIC-8_3.9x4.9mm). İki parça yoksa ayak izinin tamamı. Ayak izi boşsa kılıf da boş.
Anahtar = Trim(Value) + "|" + Kılıf. BOM'daki anahtar veritabanındaki anahtarla eşleşirse satır eşleşir. Karşılaştırma Excel MATCH gibi büyük/küçük harf DUYARSIZDIR ("10k|R_0805" = "10K|R_0805"; PLC BOM'u buna dayanıyor).
Eşleşen kayıt bulunup fiyatı VE eşleşme türü doluysa satırın eşleşme türü kayıttakini alır; kayıt bulunamazsa, fiyatı boşsa veya eşleşme türü boşsa "Yok" (Excel: IF(OR(tür="", fiyat=""), "Yok", tür)).
Satır hesapları: Satır_toplamı_KDVhariç = Adet × Birim_fiyat; KDV dahil = × (1 + KDV).
BOM özetleri: Tam toplam, Yaklaşık toplam, Fiyatlanan_toplam = Tam + Yaklaşık + Tahmini, "Yok" sayısı.
Eşleşmeyen satırlar kırmızı, "Tahmini" sarı, "Yaklaşık" turuncu gösterilsin. Fiyatsız satıra tıklayınca "Parça veritabanına ekle" seçeneği çıksın (Value ve Kılıf otomatik dolsun).
Her BOM satırında bir not alanı ve eşleşen kaydın kodu/üreticisi/açıklaması görünsün.
Parça kataloğunda arama, filtreleme, kullanılmayan (kullanım = 0) parçaları işaretleme olsun.
8. Doğrulama için örnek veri
Varsayılanlar: KDV %20, görünmeyen gider %25, USD/TRY 51,097, kargo eşiği 1.500, kargo ücreti 150, marj yöntemi "Maliyet üzerinden". Aşağıdaki sonuçlar uygulamanın birim testlerinde birebir çıkmalı.

Girdi / sonuç	Kart Okuyucu	P10	YÜKLEYİCİ	PLC
Marj	80%	80%	120%	80%
Adet	20	20	20	20
PCB USD	2	1,25	2	7,8
PCB sabit / kargo	300 / 200	300 / 200	300 / 200	300 / 200
Montaj / Test / Ambalaj	150 / 50 / 140	100 / 25 / 140	100 / 25 / 140	600 / 150 / 160
Eşleşmeyen tahmin	0	0	0	200
BOM malzeme maliyeti	722,026	865,520	506,419	1.180,468
Toplam maliyet (TRY/kart)	1.495,90	1.524,24	1.123,27	3.392,53
Satış KDV hariç	2.692,62	2.743,63	2.471,19	6.106,55
Satış KDV dahil	3.231,14	3.292,36	2.965,42	7.327,87
İskonto testi: Kart Okuyucu için tür "İskontolu fiyat (TL)", değer 3.000 → indirim 231,14 TL, iskonto %7,15. Aynı ürün için tür "İskonto tutarı (TL)", değer 231,144108 girilince iskontolu fiyat 3.000 çıkmalı (üç mod karşılıklı tutarlı olmalı).

9. Arayüz ve kullanılabilirlik
Girdi alanları mavi çerçeve/yazı, hesaplanan alanlar gri zemin ve salt okunur.
Biçim: para #,##0.00, yüzde 0.0%, kur 0.000. Negatif tutarlar parantezli.
Uyarılar: fiyatsız BOM satırı sayısı > 0 ise ürün kartında sarı uyarı ("X satır fiyatsız, maliyet eksik olabilir"). Marj, adet, kur ≤ 0 veya geçersiz ise girdi kırmızı çerçeveli.
"Kopyala" ile ürünü çoğaltma, "Senaryo karşılaştır" ile iki marj/kur senaryosunu yan yana görme (opsiyonel).
Dışa aktarma: seçili ürün veya tüm ürünler için Excel raporu (ClosedXML) ve yazdırılabilir PDF teklif özeti (ürün, adet, birim fiyat KDV dahil, iskontolu fiyat, toplam).
Karanlık/açık tema zorunlu değil. Sade, temiz, kurumsal görünüm yeterli.
10. Çıktı beklentisi
Önce klasör/proje yapısını ve kullanılacak NuGet paketlerini listele.
Sonra tüm dosyaları tek tek tam kod olarak ver (Models, Services/CostCalculator, ViewModels, Views/XAML, Data katmanı, Tests).
Hesap sınıfında formüllerin yukarıdaki Excel formüllerine birebir uyduğunu gösteren kısa yorum satırları bırak.
Sonunda örnek veriyle (bölüm 8, 11, 14, 15, 16 ve 17 doğrulama örnekleri) birim testleri çalıştır ve beklenen değerleri doğrula.
Derleme ve çalıştırma adımlarını kısaca yaz.

11. Teklifler / Sepet (toplu fiyatlandırma)
İki kullanım birlikte olmalı:
- Ürün bazında: Mevcut "Ürünler ve Hesap" ekranı (bölüm 6) değişmeden kalır. Tek ürün için fiyat ve teklif çıkarılabilir.
- Sepet bazında: Birden çok ürün farklı adetlerle tek bir teklifte toplanır (ör. 5 PLC + 5 Kart Okuyucu + 20 Ekran).

Teklif (kalıcı kayıt) alanları: Teklif no (otomatik, ör. TKL-2026-0001), Müşteri adı, Tarih, Geçerlilik tarihi, Not, Durum (Taslak → Gönderildi → Onaylandı → Üretildi; her aşamadan İptal'e geçilebilir). Onaylandı ve Üretildi durumlarının stok etkisi bölüm 12'de.
Teklif satırı alanları: Ürün (ürün listesinden seçilir), Adet, satır iskontosu (girdi türü + değer), Not.
Teklif listesi ekranı: arama (müşteri/teklif no), yeni, aç, kopyala, sil.

Satır hesabı (adet maliyeti değiştirir):
- Satırın fiyatı, ürünün tüm girdileriyle ama Adet = satırın adedi olacak şekilde bölüm 6 formülleriyle BAŞTAN hesaplanır. Örneğin PCB sabit gider ve kargo satır adedine bölünür, malzeme kargo eşiği satır adediyle kontrol edilir.
- Hesap motoru aynı CostCalculator'dır. Ürün girdisini değiştirmeden "adet geçersiz kılma" (override) ile çağrılır, formül kopyalanmaz.
- Ürünler birbirinden bağımsızdır. Sepette ortak malzeme siparişi, ortak kargo ya da ortak PCB gideri YOKTUR. Her satır kendi giderlerini taşır.
- Satır iskontosu bölüm 6'daki üç modlu iskontoyla aynıdır (İskonto % / İskonto tutarı / İskontolu fiyat). Birim KDV dahil fiyata uygulanır ve ürün ekranındaki iskontodan bağımsızdır (varsayılan: iskonto yok).
- Satır gösterimi: Ürün, Adet, Birim maliyet, Birim fiyat KDV hariç / KDV dahil, Satır iskontosu (%, TL), İskontolu birim fiyat, Satır toplamı (iskontolu, KDV dahil), Satır maliyeti (Toplam_maliyet × Adet).
- Satırdaki adet, ürünün kendi "Sipariş adedi"nden farklıysa birim fiyatın değiştiğini belirten bilgi etiketi gösterilir (ör. P10: "20 adette 3.292,36 → 5 adette 3.494,86").

Sepet toplamları:
- Ara_toplam_KDVdahil = Σ (İskontolu_birim_fiyat × Adet)
- Sepet geneli iskonto: üç modlu ve birbirini hesaplayan (İskonto % / İskonto tutarı (TL) / Hedef genel toplam (TL)), Ara_toplam_KDVdahil üzerine uygulanır. Bölüm 6'daki kurallar aynen geçerlidir: yazılan alan sabitlenir, diğer ikisi hesaplanır.
- Genel_toplam_KDVdahil = Ara_toplam_KDVdahil − Sepet_indirim
- Genel_toplam_KDVhariç = Genel_toplam_KDVdahil / (1 + KDV);  KDV_tutarı = fark
- Toplam_maliyet = Σ (Toplam_maliyet_birim × Adet)
- Sepet_kârı = Genel_toplam_KDVhariç − Toplam_maliyet;  Kâr_oranı (maliyet üzerinden) = Sepet_kârı / Toplam_maliyet
- Kâr negatifse veya kâr oranı en düşük satır marjının altına inerse genel toplam kırmızı uyarıyla gösterilir.

Fiyat dondurma:
- "Taslak" durumundaki teklif canlıdır. Ürün girdileri, BOM, kur veya varsayımlar değişirse fiyatlar yeniden hesaplanır.
- "Gönderildi" durumuna geçerken tüm satırların hesaplanmış değerleri ve kullanılan varsayımlar (KDV, kur, görünmeyen gider oranı, marj yöntemi) teklifin içine anlık görüntü (snapshot) olarak kaydedilir. Sonraki değişiklikler bu teklifi etkilemez. Onaylandı ve Üretildi durumlarında da fiyatlar donmuş kalır.
- Gönderilmiş teklif "Kopyala → yeni taslak" ile güncel fiyatlarla yeniden açılabilir.

Dışa aktarma: Teklif PDF'i (müşteri, teklif no, tarih, geçerlilik, satırlar, sepet iskontosu, KDV hariç / KDV / genel toplam). Maliyet ve kâr müşteri PDF'inde GÖRÜNMEZ. Teklif Excel'i ise iç kullanım içindir ve maliyet/kâr sütunlarını içerir.

Sepet doğrulama örneği (bölüm 4 varsayılanları, bölüm 8 ürün girdileri; birim testinde 2 ondalığa yuvarlanmış karşılaştırma):
| Satır | Adet | Birim maliyet | Birim KDV dahil | Satır iskontosu | İskontolu birim | Satır toplamı KDV dahil |
| P10 Max485 Entegre | 5 | 1.617,99 | 3.494,86 | %10 | 3.145,37 | 15.726,85 |
| YÜKLEYİCİ V0.2 | 10 | 1.154,52 | 3.047,92 | yok | 3.047,92 | 30.479,23 |
Ara toplam KDV dahil: 46.206,08. Sepet iskontosu türü "Hedef genel toplam" = 45.000,00 → indirim 1.206,08 TL, %2,61.
Genel toplam KDV hariç 37.500,00 · Toplam maliyet 19.635,11 · Sepet kârı 17.864,89.
Tutarlılık testi: Adet 20 olan tek satırlı bir sepet, bölüm 8'deki ürün sonuçlarının aynısını vermelidir.
12. Stok (kendi stoklarım)
Stok parça veritabanı kayıtları (Özdisan ürün kodu / Anahtar) üzerinden tutulur. Stok miktarı elle yazılan bir alan DEĞİLDİR, hareketlerin toplamıdır.
Stok hareketi alanları: Tarih, Parça, Tür (Giriş / Çıkış / Sayım düzeltmesi / Üretim tüketimi), Miktar (adet, işaretli), Birim alış fiyatı (yalnızca girişte, bilgi amaçlı), Kaynak (teklif no, Özdisan sipariş no veya serbest metin), Not.
- Stok = Σ hareket miktarı
- Rezerve = Σ (durumu "Onaylandı" olan tekliflerin bu parçadaki brüt ihtiyacı) (bölüm 14)
- Kullanılabilir = Stok − Rezerve (negatif olabilir; negatifse kırmızı gösterilir)
Durum geçişlerinin stok etkisi:
- Teklif "Onaylandı" olunca: ihtiyaçları rezerve olur (ayrı kayıt tutulmaz, Rezerve formülle hesaplanır).
- Teklif "Üretildi" olunca: her parça için brüt ihtiyaç kadar "Üretim tüketimi" (eksi) hareketi yazılır, kaynak = teklif no. Rezervasyon kendiliğinden düşer. Bu işlem onay penceresiyle yapılır ve kullanılabilir stok yetmiyorsa uyarı verir (yine de devam edilebilir, stok eksiye düşer).
- "Üretildi" durumundan geri alınırsa yazılan tüketim hareketleri ters kayıtla iptal edilir. Hareketler silinmez.
- "İptal": rezervasyon düşer.
Maliyete etkisi: YOKTUR. Stoktaki parça, ürün maliyetinde yine güncel katalog fiyatıyla sayılır (yerine koyma maliyeti). Stok yalnızca satın alma ihtiyacını azaltır.
Stok ekranı: parça listesi (Stok / Rezerve / Kullanılabilir / Kritik seviye), arama, "kritik seviyenin altındakiler" filtresi, seçili parçanın hareket geçmişi, elle hareket ekleme, Excel'den sayım içe aktarma (Özdisan kodu + sayılan adet → fark kadar "Sayım düzeltmesi" hareketi).

13. Minimum alım adedi ve sipariş katı (MOQ / paket)
Her parça kaydında iki alan: MOQ (tek seferde alınabilecek en az adet, ör. entegrelerde 5 veya 10) ve Sipariş katı (paket adedi, ör. dirençlerde 50 veya 100). İkisi de tam sayı ve ≥ 1, varsayılan 1.
Alınacak adet (net ihtiyaç > 0 ise):
  Alınacak = Tavan( Maks(Net_ihtiyaç, MOQ) / Kat ) × Kat
  Net_ihtiyaç = 0 ise Alınacak = 0.
  Fazla = Alınacak − Net_ihtiyaç  (satın alındığında stoğa girer)
Maliyete etkisi: YOKTUR. Ürün ve teklif fiyatı yalnızca kullanılan adet × birim fiyatla hesaplanır (bölüm 6 değişmez). Fazla alınan parçalar stoğa girer ve sonraki siparişlerde kullanılır.
Bilgi olarak, Malzeme İhtiyacı ekranında "MOQ/paket fazlası tutarı" = Σ Fazla × Birim fiyat ayrıca gösterilir.

14. Malzeme ihtiyacı ve satın alma listesi
Kaynak seçimi (ekranın üstünde):
- Tek ürün × adet (ör. "20 Kart Okuyucu")
- Tek teklif/sepet
- Birden çok teklif: liste üzerinden seçim ve "Onaylanmış tüm teklifler" kısayolu
Hesap (parça kaydı bazında birleştirilir; aynı parça birden çok üründe veya satırda geçiyorsa toplanır):
- Brüt_ihtiyaç = Σ (BOM satırı "Kartta adet" × ürün/satır adedi), yalnızca bir parça kaydıyla eşleşen BOM satırları için
- Kullanılabilir_stok = Stok − Rezerve. Seçilen kaynaklar arasında "Onaylandı" durumundaki teklifler varsa, onların kendi rezervasyonları bu hesapta düşülmez (çift sayım olmaz).
- Net_ihtiyaç = Maks(0, Brüt_ihtiyaç − Kullanılabilir_stok)
- Alınacak, Fazla: bölüm 13
- Satın alma tutarı (KDV hariç) = Alınacak × Birim fiyat; KDV dahil = × (1 + KDV)
- Satın alma kargosu (bilgi) = Σ KDV dahil tutar >= KargoEşiği ? 0 : KargoÜcreti. Bu yalnızca bu satın alma siparişi için bilgidir, ürün fiyatını etkilemez.
Liste sütunları: Özdisan kodu, Value, Kılıf, Üretici, Brüt ihtiyaç, Stok, Rezerve, Kullanılabilir, Net ihtiyaç, MOQ, Kat, Alınacak, Fazla, Birim fiyat, Tutar, Hangi ürünlerde kullanıldığı.
Renkler: Net ihtiyaç = 0 → yeşil (stoktan karşılanıyor); Alınacak > Net → bilgi simgesi (MOQ/paket fazlası).
Eşleşmeyen ("Yok") BOM satırları ayrı bir bölümde listelenir (ürün, Ref, Value, Ayak izi, adet): "Parça kaydı yok, ihtiyaç hesaplanamadı".
Eylemler:
- Özdisan sepet çıktısı: Alınacak > 0 olan satırlar CSV ve Excel olarak (Özdisan ürün kodu; Adet). Sütun adları ve ayraç ayarlardan değiştirilebilir; varsayılan "Ürün Kodu;Adet", noktalı virgül, UTF-8 BOM. Özdisan kodu olmayan parçalar ayrı sayfada/uyarıda listelenir.
- "Satın alındı olarak işaretle": listedeki Alınacak adetler için tek seferde "Giriş" hareketleri oluşturur (alış fiyatı = birim fiyat, kaynak = kullanıcının gireceği sipariş no). Fazlalar da bu yolla stoğa girer.
- Tüm liste Excel'e (iç kullanım) aktarılabilir.

Malzeme ihtiyacı doğrulama örneği (birim testi; parçalar ve fiyatlar örnek):
| Parça | Brüt | Stok | Rezerve | MOQ | Kat | Net | Alınacak | Fazla | Birim fiyat | Tutar |
| A (direnç) | 60 | 30 | 0 | 1 | 100 | 30 | 100 | 70 | 0,12 | 12,00 |
| B (entegre) | 12 | 0 | 0 | 5 | 5 | 12 | 15 | 3 | 45,50 | 682,50 |
| C | 8 | 20 | 15 | 1 | 1 | 3 | 3 | 0 | 2,40 | 7,20 |
| D | 10 | 50 | 0 | 1 | 1 | 0 | 0 | 0 | 3,00 | 0,00 |
| E | 3 | 0 | 0 | 10 | 4 | 3 | 12 | 9 | 8,00 | 96,00 |
Toplam KDV hariç 797,70; KDV dahil 957,24; satın alma kargosu (bilgi) 150 (eşik altında); MOQ/paket fazlası tutarı 216,90 (A 8,40 + B 136,50 + E 72,00).
Rezervasyon testi: C parçasındaki 15 rezerve, başka bir onaylı teklife (T2) ait. T2 de kaynak olarak seçilirse, onun 15 adedi kullanılabilir stoktan düşülmez, bunun yerine brüt ihtiyaca eklenir: Brüt 23, Kullanılabilir 20, Net 3. Net ihtiyaç, T2 seçilmediği durumla aynı çıkmalıdır.

15. Adet–fiyat tablosu (kademeli teklif, OPSİYONEL)
Amaç: Aynı ürünün farklı adetlerdeki birim fiyatını göstermek (PCB sabit gideri ve kargolar adede bölündüğü için fiyat adetle değişir).
Bu tablo TEMEL FİYAT DEĞİLDİR. Ürün ve teklif fiyatı her zaman bölüm 6'ya göre ürünün/satırın kendi adediyle hesaplanır. Tablo yalnızca kullanıcı isterse gösterilir ve teklife eklenir.
- Ayar (Genel Varsayımlar): "Adet–fiyat tablosunu göster" (varsayılan: kapalı) ve adet kademeleri listesi (varsayılan: 5, 10, 20, 50, 100; düzenlenebilir).
- Ürün ekranında açılıp kapanabilir bir panel olarak: her kademe için Birim maliyet, Birim fiyat KDV hariç / KDV dahil ve ürünün kendi adedine göre fark (%).
- Teklif satırında "Kademeli fiyat ekle" onay kutusu (varsayılan: kapalı). İşaretlenirse müşteri PDF'inde o ürünün altında küçük bir "Adet / Birim fiyat (KDV dahil)" tablosu çıkar. Teklif toplamı ise yine satırdaki gerçek adet ve fiyatla hesaplanır.
- Hesap: Her kademe için CostCalculator, ürün girdileriyle ama Adet = kademe değeri olacak şekilde çağrılır (bölüm 11'deki adet override ile aynı yol). Bölüm 17'deki kademeli parça fiyatları varsa onlar da kademe adedine göre seçilir.
Doğrulama (P10 Max485 Entegre, bölüm 8 girdileri, kademeli parça fiyatı yok):
| Adet | 5 | 10 | 20 | 50 | 100 |
| Birim maliyet | 1.617,99 | 1.555,49 | 1.524,24 | 1.505,49 | 1.499,24 |
| Birim fiyat KDV dahil | 3.494,86 | 3.359,86 | 3.292,36 | 3.251,86 | 3.238,36 |

16. İskonto sonrası gerçek marj ve taban fiyat
İskonto bölümünün (bölüm 6) yanında canlı olarak gösterilir:
- Efektif_fiyat_KDVhariç = İskontolu_fiyat / (1 + KDV)
- Efektif_marj: marj yöntemi "Maliyet üzerinden" ise Efektif_fiyat_KDVhariç / Toplam_maliyet − 1; "Satış fiyatı üzerinden" ise 1 − Toplam_maliyet / Efektif_fiyat_KDVhariç (efektif fiyat 0 ise gösterilmez)
- Birim_kâr = Efektif_fiyat_KDVhariç − Toplam_maliyet;  Sipariş_kârı = Birim_kâr × Adet
- Zarar etmeme fiyatı (KDV dahil) = Toplam_maliyet × (1 + KDV)
- Minimum marj fiyatı (KDV dahil) = Minimum marj ile bölüm 6 satış formülü × (1 + KDV)
Genel Varsayımlar'a yeni alan: "Minimum marj uyarı eşiği" (varsayılan %25, marj yöntemine göre yorumlanır).
Uyarılar: Efektif marj < minimum marj → turuncu "Minimum marjın altında". Birim kâr < 0 → kırmızı "ZARAR". Aynı uyarılar teklif satırlarında ve sepet genelinde de gösterilir (sepette efektif marj = Sepet_kârı / Toplam_maliyet, bölüm 11).
Müşteri PDF'inde marj, kâr ve taban fiyatlar GÖRÜNMEZ.
Doğrulama: Kart Okuyucu, iskontolu fiyat 3.000 → efektif fiyat KDV hariç 2.500,00, efektif marj %67,1 (0,671235), birim kâr 1.004,10, zarar etmeme fiyatı 1.795,08.

17. Kademeli parça fiyatları (price breaks)
Neden: Excel'deki BOM fiyatları büyük adet fiyatlarıdır; küçük adetlerde parça birim fiyatı yükselir ve maliyet olduğundan düşük hesaplanır.
Parça kaydına opsiyonel bir fiyat kademeleri listesi eklenir: (Min. adet, Birim fiyat TRY KDV hariç), ör. 1+ 0,85 / 10+ 0,40 / 100+ 0,12. Kademe yoksa mevcut "Birim fiyat" alanı kullanılır ve hesap bugünküyle aynıdır (bölüm 8 testleri değişmez).
Kademe seçimi (ürünler bağımsız olduğu için ürün bazında):
- Kademe_miktarı = Tavan( Maks(Kartta_adet × Adet, MOQ) / Kat ) × Kat. Bu, o ürün için tek başına alınacak miktardır; stok dikkate alınmaz (stok maliyeti etkilemez, bölüm 12).
- Seçilen kademe = Min. adet ≤ Kademe_miktarı olan en büyük kademe. Hiçbir kademe uymuyorsa en küçük kademenin fiyatı kullanılır ve satırda uyarı gösterilir.
- BOM satırında kullanılan birim fiyat ve seçilen kademe görünür (ör. "10+ kademesi: 0,40").
- BOM_malzeme artık adede bağlıdır. Bu yüzden teklif satırı, adet–fiyat tablosu ve senaryo hesapları adet değiştiğinde BOM'u da yeniden fiyatlar.
Malzeme ihtiyacı ekranında (bölüm 14) satın alma tutarı, Alınacak adede göre seçilen kademeyle hesaplanır (birleşik ihtiyaç daha iyi bir kademeye düşebilir; bu yalnızca bilgidir, ürün fiyatını değiştirmez).
Doğrulama: Parça kademeleri 1+ 0,85 / 10+ 0,40 / 100+ 0,12, MOQ 1, Kat 1, kartta 2 adet.
Adet 3 → miktar 6 → 0,85 · Adet 20 → miktar 40 → 0,40 · Adet 50 → miktar 100 → 0,12.
Aynı parça MOQ 10 ile: Adet 3 → miktar 10 → 0,40.

18. Güncel kur ve fiyat yaşı uyarıları
- "Kuru güncelle" butonu: TCMB günlük kur dosyasından (https://www.tcmb.gov.tr/kurlar/today.xml) USD/TRY okunur. Hangi kurun kullanılacağı ayarlanabilir (varsayılan Döviz Satış). Kur ve kur tarihi Genel Varsayımlar'a yazılır. Değer otomatik değiştirilmez: önce eski/yeni kur ve ürün fiyatlarına etkisi gösterilir, kullanıcı onaylar. İnternet yoksa ya da dosya okunamazsa mevcut kur korunur ve hata mesajı gösterilir.
- Kur geçmişi: her güncelleme (tarih, kur, kaynak) kaydedilir.
- Parça kaydına "Fiyat tarihi" alanı eklenir. Elle fiyat girişinde ve içe aktarmada otomatik dolar.
- Uyarılar (eşikler Genel Varsayımlar'da): fiyatı N günden eski parça (varsayılan 60 gün) BOM satırında saat simgesiyle gösterilir ve ürün kartında "X parçanın fiyatı eski" yazar. Kullanılan kurun tarihi N günden eskiyse (varsayılan 3 gün) üst çubukta uyarı çıkar.
- Gönderilmiş tekliflerde (snapshot, bölüm 11) bu uyarılar gösterilmez. Taslak tekliflerde gösterilir.

19. BOM revizyon karşılaştırması
Ürüne "Revizyon" alanı eklenir (ör. V03).
Bir ürün için yeni KiCad BOM içe aktarılırken doğrudan yazılmaz; önce karşılaştırma ekranı açılır:
- Satırlar Ref bazında karşılaştırılır ("R1, R2" gibi grup satırları tek tek Ref'lere açılır): Eklenen, Çıkan, Değişen (aynı Ref için Value veya Kılıf değişmiş) ve Adet değişen olarak renklerle gruplanır.
- Özet: eski/yeni BOM_malzeme (TRY/kart), fark ve yeni fiyatsız satır sayısı (ör. "V03 → V04: +38,20 TL/kart, 2 yeni fiyatsız satır").
- Seçenekler: "Mevcut ürünü güncelle" (Anahtarı değişmeyen satırların notları korunur) veya "Yeni revizyon olarak kaydet" (ürün kopyalanır, yeni BOM ve revizyon adıyla ayrı ürün olur, eskisi arşivlenebilir). İptal edilirse hiçbir şey değişmez.
- Taslak teklifler güncellenen ürünü izler (canlı). Gönderilmiş teklifler snapshot olduğu için etkilenmez.

20. Otomatik yedekleme
- Her uygulama açılışında veri dosyasının tarihli bir yedeği alınır: Yedekler/FiyatHesaplama_yyyyMMdd_HHmmss.db. Açık bağlantıda güvenli kopya için SqliteConnection.BackupDatabase kullanılır, dosya doğrudan kopyalanmaz.
- Son 30 yedek tutulur, eskileri silinir. Sayı Genel Varsayımlar'dan değiştirilebilir.
- "Yedekten geri yükle" ekranı: yedekler tarih ve boyutla listelenir. Geri yüklemeden önce mevcut veri ayrıca yedeklenir ve onay istenir.
- "Şimdi yedekle" ve "Yedek klasörünü aç" butonları.

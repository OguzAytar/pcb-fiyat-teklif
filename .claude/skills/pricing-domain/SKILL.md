---
name: pricing-domain
description: PCB fiyat hesaplama alan kuralları (maliyet/satış/iskonto formülleri, BOM-parça eşleştirme, kılıf/anahtar türetme, sayı biçimleri). CostCalculator, BOM eşleştirme, iskonto mantığı, ViewModel hesapları veya testleri yazarken/değiştirirken kullan.
user-invocable: false
---

# PCB Fiyat Hesaplama – Alan Kuralları

Tam ve bağlayıcı şartname: proje kökündeki `prompt.md` (bölüm 4–9). Bu dosya özet; çelişki olursa `prompt.md` geçerlidir.
Excel kaynağı: `../PCB_Fiyat_Hesaplama.xlsx` (salt okunur, ASLA değiştirme).

## Değişmez kurallar
- Tüm parasal ve oran hesaplarında `decimal`. `double`/`float` yok.
- Hesapta **ara yuvarlama yok**. Yuvarlama yalnızca gösterimde (2 ondalık).
- Kültür: `tr-TR` (ondalık `,`, binlik `.`). Biçimler: para `#,##0.00`, yüzde `0.0%`, kur `0.000`, negatif parantezli.
- Hesap mantığı UI'dan bağımsız `CostCalculator` içinde; her formülün yanında Excel karşılığını gösteren kısa yorum.

## Varsayımlar (varsayılan)
KDV 0,20 · Marj yöntemi "Maliyet üzerinden" · Görünmeyen gider 0,25 · USD/TRY 51,097 · Kargo eşiği (KDV dahil) 1.500 · Malzeme kargo ücreti 150

## Formül zinciri (ürün başına, sırayla)
```
PCB_TRY              = PCB_USD × USDTRY
Malzeme_toplamı      = BOM_fiyatlanan (Tam+Yaklaşık+Tahmini, KDV hariç, kart başı) + Eşleşmeyen_tahmin
Malz_sip_KDVdahil    = Malzeme_toplamı × Adet × (1 + KDV)
Malzeme_kargosu      = Kargo_elle ?? (Malz_sip_KDVdahil >= Eşik ? 0 : KargoÜcreti)   // >= dikkat
                       // Kart Okuyucu: Kargo_elle = 150 (Excel'de bilerek sabit), diğerleri null
Direkt_maliyet       = Malzeme_toplamı + PCB_TRY + (PCB_sabit + PCB_kargo)/Adet
                     + Malzeme_kargosu/Adet + Montaj + Test + Ambalaj      // 7 kalem
Toplam_maliyet       = Direkt × (1 + GörünmeyenOran)
Fiyat_KDVhariç       = Maliyet üzerinden: Toplam × (1 + Marj)
                       Satış üzerinden:   Toplam / (1 − Marj)   (Marj >= 1 → hata)
Fiyat_KDVdahil       = Fiyat_KDVhariç × (1 + KDV);  USD = Fiyat_KDVhariç / USDTRY
```

## İskonto (KDV dahil fiyat üzerinden, ürün başına mod)
- "İskonto %": İndirim = Fiyat_KDVdahil × Değer
- "İskonto tutarı (TL)": İndirim = Değer
- "İskontolu fiyat (TL)": İndirim = Fiyat_KDVdahil − Değer
- Sonra: İskontolu = Fiyat_KDVdahil − İndirim; İskonto_% = Fiyat_KDVdahil == 0 ? 0 : İndirim / Fiyat_KDVdahil
- UI: üç alan görünür; kullanıcının yazdığı alan otomatik "sabitlenen" mod olur, diğer ikisi salt okunur.

## Sipariş toplamları
Satış KDV hariç/dahil × Adet, İskontolu × Adet, Toplam_sipariş_maliyeti = Toplam_maliyet × Adet.

## Teklif / Sepet (prompt.md bölüm 11)
- Satır = ürün + adet + satır iskontosu. Satır, ürün girdileriyle ama **Adet = satır adedi** olacak şekilde CostCalculator ile baştan hesaplanır (adet override; formül kopyalanmaz).
- Ürünler bağımsız: ortak kargo veya ortak PCB gideri yok.
- Ara toplam = Σ İskontolu_birim × Adet (KDV dahil). Sepet iskontosu üç modlu: % / tutar / hedef genel toplam.
- Genel KDV hariç = Genel KDV dahil / (1+KDV); Kâr = Genel KDV hariç − Σ maliyet×adet.
- Taslak canlıdır; "Gönderildi" durumunda değerler ve varsayımlar snapshot olarak kaydedilir.
- Örnek: P10×5 (%10 satır isk.) + YÜKLEYİCİ×10 → ara 46.206,08; hedef 45.000 → indirim 1.206,08 (%2,61); KDV hariç 37.500,00; maliyet 19.635,11; kâr 17.864,89.

## Stok, MOQ, Malzeme ihtiyacı (prompt.md bölüm 12–14)
- **Maliyete etkisi YOK**: stok ve MOQ fiyatı değiştirmez; parça her zaman katalog fiyatı × kullanılan adet.
- Stok = Σ hareket (elle alan değil). Rezerve = Σ "Onaylandı" tekliflerin brüt ihtiyacı. Kullanılabilir = Stok − Rezerve (eksi olabilir).
- "Üretildi" → brüt ihtiyaç kadar "Üretim tüketimi" hareketi; geri alma = ters kayıt (hareket silinmez).
- Brüt = Σ (Kartta adet × ürün/satır adedi), parça kaydı bazında birleşik. Kaynaktaki onaylı tekliflerin kendi rezervi düşülmez.
- Net = Maks(0, Brüt − Kullanılabilir). Alınacak = Net>0 ? Tavan(Maks(Net, MOQ)/Kat)×Kat : 0. Fazla = Alınacak − Net.
- Satın alma kargosu yalnızca bilgi. Özdisan CSV: "Ürün Kodu;Adet", UTF-8 BOM.
- Test: A(60,30,0,1,100)→100 · B(12,0,0,5,5)→15 · C(8,20,15)→3 · D→0 · E(3,MOQ10,Kat4)→12; toplam 797,70 / 957,24; fazla 216,90.

## Ek özellikler (prompt.md bölüm 15–20)
- **15 Adet–fiyat tablosu**: OPSİYONEL, temel fiyat DEĞİL. Varsayılan kapalı; teklif satırında "Kademeli fiyat ekle" ile PDF'e girer. Aynı adet override yolu. P10: 5→3.494,86 · 10→3.359,86 · 20→3.292,36 · 50→3.251,86 · 100→3.238,36.
- **16 Efektif marj**: Efektif KDVh = İskontolu/(1+KDV); marj yöntemine göre efektif marj; zarar etmeme = Toplam_maliyet×(1+KDV); min. marj eşiği %25. KO @3000 → %67,1, kâr 1.004,10, taban 1.795,08. Müşteri PDF'inde görünmez.
- **17 Kademeli parça fiyatı**: Kademe_miktarı = Tavan(Maks(Kartta×Adet, MOQ)/Kat)×Kat (stok yok sayılır). En büyük uygun kademe; yoksa en küçük + uyarı. Kademe yoksa eski davranış, yani bölüm 8 testleri korunur. BOM_malzeme artık adede bağlı.
- **18 Kur/fiyat yaşı**: TCMB today.xml, onaylı güncelleme, kur geçmişi; parça "Fiyat tarihi"; eşikler 60 gün / 3 gün.
- **19 BOM revizyon**: Ref bazında fark (Eklenen/Çıkan/Değişen/Adet), maliyet farkı özeti; güncelle veya yeni revizyon.
- **20 Yedek**: açılışta `BackupDatabase`, son 30, geri yüklemeden önce ek yedek.

## BOM ↔ Parça eşleştirme
- Kılıf = ayak izinin `_` ile ayrılmış **ilk iki parçası** (`C_0805_2012Metric → C_0805`, `SOIC-8_3.9x4.9mm_P1.27mm → SOIC-8_3.9x4.9mm`). Tek parça → tamamı. Boş → boş.
- Anahtar = `Trim(Value) + "|" + Kılıf`. Büyük/küçük harf DUYARSIZ eşleşme (Excel MATCH gibi; PLC "10k" = "10K").
- Bu anahtarla kayıt yoksa tam ayak izi adıyla (kütüphane adı atılmış) bir kez daha aranır: kılıfı ikiden çok parçalı kayıtlar (`P10|LED_Panel_320x160`) böyle bağlanır. İlk iki parça kuralı önceliklidir; onunla eşleşen satırlar değişmez.
- Kayıt bulundu, fiyatı **ve** eşleşme türü dolu → satır türü = kaydın türü; aksi hâlde "Yok" (boş tür = Yok, Excel ile aynı).
- Satır_KDVhariç = Adet × Birim_fiyat; KDV dahil = × (1 + KDV).
- Renkler: Yok = kırmızı, Tahmini = sarı, Yaklaşık = turuncu. Parça kaydının "kullanım sayısı" otomatik hesaplanır.

## Referans sonuçlar (birim testleri birebir sağlamalı)
| | Kart Okuyucu | P10 | YÜKLEYİCİ | PLC |
|---|---|---|---|---|
| Marj | 0,80 | 0,80 | 1,20 | 0,80 |
| Adet | 20 | 20 | 20 | 20 |
| PCB USD | 2 | 1,25 | 2 | 7,8 |
| Sabit/Kargo | 300/200 | 300/200 | 300/200 | 300/200 |
| Montaj/Test/Ambalaj | 150/50/140 | 100/25/140 | 100/25/140 | 600/150/160 |
| Eşleşmeyen tahmin | 0 | 0 | 0 | 200 |
| BOM malzeme | 722,026 | 865,520 | 506,419 | 1.180,468 |
| Toplam maliyet | 1.495,90 | 1.524,24 | 1.123,27 | 3.392,53 |
| Satış KDV hariç | 2.692,62 | 2.743,63 | 2.471,19 | 6.106,55 |
| Satış KDV dahil | 3.231,14 | 3.292,36 | 2.965,42 | 7.327,87 |

İskonto: Kart Okuyucu, "İskontolu fiyat" = 3.000 → indirim 231,14, %7,15. "İskonto tutarı" = 231,144108 → iskontolu 3.000,00.
Testlerde karşılaştırma 2 ondalığa yuvarlanmış değerle yapılır (`Math.Round(x, 2)`), hesabın kendisi yuvarlanmaz.

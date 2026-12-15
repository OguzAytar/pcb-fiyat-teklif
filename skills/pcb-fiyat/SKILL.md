---
name: pcb-fiyat
description: PCB Fiyat ve Teklif uygulamasıyla (MCP sunucusu "pcb-fiyat") çalışma. PCB kartı maliyet/satış fiyatı, müşteri teklifi hazırlama, parça veritabanı ve fiyat girişi, KiCad BOM içe aktarma, stok ve malzeme ihtiyacı sorularında kullan. "Şu karta 250 adet fiyat ver", "ABC'ye teklif hazırla", "bu parçanın fiyatını güncelle", "BOM'u içe aktar", "stokta ne eksik" gibi istekler.
---

# PCB Fiyat ve Teklif

Kullanıcının masaüstü uygulamasıyla aynı veritabanı `pcb-fiyat` MCP araçlarıyla kullanılır. Hesaplar uygulamadakiyle (ve
kullanıcının eski Excel çalışma kitabıyla) birebir aynıdır. Kendi hesabını yapma: her fiyatı `calculate_price` ya da
teklif araçlarından al.

## Alan kuralları

- Tutarlar **TRY**, aksi yazmıyorsa **KDV hariç ve adet başına**. Teklif toplamları KDV dahildir; yanıtta hangisi olduğunu söyle.
- Yüzdeler `5 = %5` biçimindedir (marj, iskonto, KDV).
- **Fiyat uydurma.** Parça fiyatı bilinmiyorsa kullanıcıya sor; tedarikçi sayfasından okuduysan kaynağını söyle.
- BOM satırı parça kaydına **Değer + Kılıf** ile bağlanır: `"10K|R_0805"`. Kılıf KiCad ayak izinden türetilir
  (`Resistor_SMD:R_0805_2012Metric` → `R_0805`). Eş değerler (`ARTI; OK; MENU`) ve "her değer" eşleşmesi aynı fiziksel
  parçanın farklı adlarını tek kayda bağlar.
- Eşleşme durumu: **Tam / Yaklaşık / Tahmini** fiyatlıdır; **Yok** = kayıt ya da fiyat yok, maliyete **0** girer;
  **Maliyetsiz** = test noktası, montaj deliği, fiducial (bilerek maliyet dışı).
- Satış fiyatı: maliyet × (1 + marj) ya da maliyet ÷ (1 − marj) (varsayımlardaki yönteme göre). Görünmeyen gider oranı
  direkt maliyete eklenir. PCB sabit gideri ve kargolar sipariş adedine bölünür: **adet değişince birim fiyat değişir.**
- İskonto KDV dahil fiyata uygulanır. Satır iskontosu ve sepet iskontosu ayrıdır.
- Kur (USD/TRY) bu araçlarla güncellenmez; `usd_try_stale` ise kullanıcıya söyle, uygulamadan güncellemesini öner.
- Parça fiyatı `price_stale` ise (varsayılan 60 günden eski) bunu belirt.

## İş akışları

### Fiyat sorusu ("PLC 6-5'ten 250 adet kaça olur?")
1. `calculate_price(product, quantity)`.
2. `unpriced_lines` varsa: fiyatın eksik olduğunu, hangi satırların fiyatsız olduğunu söyle.
3. Birim fiyatı KDV hariç ve dahil, sipariş toplamını ve marjı ver. Uyarıları (kur, zarar, düşük marj) aktar.

### Teklif hazırlama ("ABC Otomasyon'a %5 iskontolu teklif hazırla, PDF'ini oluştur")
1. Her ürün için `calculate_price`: fiyatsız satır var mı?
2. `create_quote(customer, lines, dry_run: true)` → özeti kullanıcıya göster.
3. Onaylarsa `create_quote` (dry_run olmadan). Fiyatsız satır varsa araç reddeder; kullanıcı açıkça isterse `allow_unpriced: true`.
4. `export_quote_pdf(quote)` → dosya yolunu ver. Teklif taslakta kalır.
5. **Müşteriye gönderildiyse** ve kullanıcı onaylarsa `change_quote_status(to: "sent", confirm: true)`: fiyatlar dondurulur.

### Yeni ürün ve KiCad BOM
1. `create_product(name, quantity, …)` (ya da `copy_from` ile benzer üründen).
2. `import_kicad_bom(product, csv_path)` — **varsayılan önizlemedir**. Eklenen/çıkan satırları, malzeme farkını, eksik parçaları göster.
3. Onaylarsa `dry_run: false`. Yeni revizyon için `mode: "new_revision"`.
4. Eksik ya da fiyatsız parçalar için kullanıcıdan fiyat iste, `upsert_part` ile gir.

### Fiyat güncelleme
- Tek fiyat: `upsert_part(part: "10K|R_0805", unit_price: 0.45)`.
- Kademeli: `price_breaks: "1:0,85; 10:0,40; 100:0,25"`.
- Tedarikçi (TRY/USD): `set_supplier_price(part, supplier, price, currency, use_for_cost)`.
- Fiyat değişikliği ürünleri kullanan **taslak** tekliflerin fiyatını da değiştirir; gönderilmiş teklifler etkilenmez.

### Stok ve satın alma
- `get_stock(below_critical: true)`, `get_requirements()` (onaylı teklifler) ya da `get_requirements(quote)`.
- Giriş/çıkış/sayım: `record_stock_movement` (sayımda `quantity` sayılan toplam adettir).

## Yapma

- Kullanıcı onayı olmadan `change_quote_status` ya da `delete_part` çağırma (araçlar zaten `confirm: true` ister).
- Yazmadan önce önizlemeyi atlama: değişiklik yapan araçlarda önce `dry_run: true`, sonucu göster, sonra uygula.
- Gönderilmiş teklifi değiştirmeye çalışma; gerekiyorsa yeni teklif aç.
- Ürün silme, parça birleştirme, yedekten dönme, Excel'den toplu içe aktarma bu araçlarda yoktur: kullanıcıyı uygulamaya yönlendir.

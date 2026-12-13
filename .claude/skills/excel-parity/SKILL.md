---
name: excel-parity
description: CostCalculator sonuçlarını prompt.md bölüm 8 referans değerleri ve PCB_Fiyat_Hesaplama.xlsx ile karşılaştırır, sapmaları tablo hâlinde raporlar. Formül/hesap kodu değiştikten sonra veya kullanıcı "Excel ile tutuyor mu?" diye sorduğunda kullan.
argument-hint: "[ürün adı | all]"
---

# Excel Parite Kontrolü

Amaç: Uygulamanın hesapları, Excel aracıyla **kuruşu kuruşuna** aynı mı?

## Adımlar

1. **Testleri çalıştır**
   ```
   dotnet test --nologo -v q
   ```
   Başarısız testleri ve beklenen/gerçek değerleri topla.

2. **Referans tabloyla karşılaştır**
   `pricing-domain` skill'indeki (ve `prompt.md` bölüm 8) referans tablo + iskonto testi.
   Her ürün için şu ara değerleri hesapla/logla ve karşılaştır: PCB_TRY, Malzeme_toplamı, Malzeme_kargosu,
   Direkt_maliyet, Toplam_maliyet, Fiyat_KDVhariç, Fiyat_KDVdahil.
   Ara değerler sınanmıyorsa eksik testleri öner (yazmadan önce kullanıcıya sor).

3. **Sapma varsa Excel'e in** (yalnızca gerekirse)
   - Dosya: `../PCB_Fiyat_Hesaplama.xlsx` — **salt okunur**, kopyası üzerinde bile kaydetme.
   - `anthropic-skills:xlsx` skill'i ile ilgili hücrelerin **formüllerini** (değerlerini değil) oku.
   - Farkın kaynağını bul: yuvarlama (ROUND), `>`/`>=`, KDV dahil/hariç karışıklığı, adede bölme sırası, kur.

4. **Rapor** — şu biçimde:

   | Ürün | Kalem | Beklenen | Gerçek | Fark | Olası neden |
   |---|---|---|---|---|---|

   Sonunda: "Parite: ✅ tam" veya "❌ N sapma" ve önerilen düzeltme (kodu değiştirmeden önce onay iste,
   çünkü referans değerin kendisi de hatalı olabilir).

## Kurallar
- `decimal` dışı tip veya ara yuvarlama görürsen ayrıca işaretle.
- Referans değerleri (bölüm 8) testi geçirmek için değiştirme; kullanıcıya sor.

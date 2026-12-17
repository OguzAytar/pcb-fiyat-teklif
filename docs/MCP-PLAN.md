# MCP sunucusu planı — yapay zekaların uygulamayı kullanması

Durum: **uygulandı** (2026-12-15), **1.2.0** ile yayınlandı (2026-12-17; planda 1.3.0 yazıyordu, araya sürüm girmedi). Plandan farklar: ortak kayıtlar ayrı `FiyatHesaplama.Composition` projesinde; ek araç `set_cost_free_lines`; `import_kicad_bom` varsayılanı `dry_run: true`; istemciler Claude Desktop (Store sürümü dahil), Claude Code, VS Code.

## 1. Amaç

Claude (Desktop / Code) ve MCP destekleyen diğer ajanlar (Cursor, VS Code Copilot …) sohbetten şunları yapabilsin:

- parça ara / ekle / düzenle / sil, tedarikçi fiyatı gir
- ürün oluştur / düzenle / arşivle, KiCad BOM içe aktar
- maliyet ve satış fiyatı hesapla (ekrandaki hesabın **aynısı**)
- teklif oluştur, satır ekle, PDF üret, durum değiştir
- stok ve malzeme ihtiyacını oku

Örnek kullanım: *"PLC 6-5 V01'den 250 adet için ABC Otomasyon'a %5 iskontolu teklif hazırla, PDF'ini oluştur."*

Kapsam dışı (şimdilik): bulut asistanları için internete açık HTTPS sunucu (ChatGPT bağlayıcıları vb.). Ayrı güvenlik kararı gerektirir; mimari buna kapı bırakır (bkz. §10).

## 2. Mimari kararlar

| Karar | Seçim | Neden |
|---|---|---|
| Arayüz | **MCP (stdio)** + ince **skill**; CLI sonra | MCP tüm istemcilerde çalışır; skill alan kurallarını öğretir; CLI aynı servis katmanını kullanacağı için sonradan ucuz |
| Süreç | Ayrı konsol exe: `PcbFiyatTeklif.Mcp.exe` (yeni proje `src/FiyatHesaplama.Mcp`) | WPF açılışı yok, stdout temiz kalır (MCP stdout'u protokol için kullanır; log **stderr**'e). Alternatif `PcbFiyatTeklif.exe --mcp` tek dosya avantajı sağlar ama WinExe + stdio kırılgan → **önerilmez** (bkz. §11 açık kararlar) |
| İş mantığı | Mevcut `Workspace`, `QuoteBook`, `InventoryBook`, `PartMergeService`, `DocumentExports`, `KiCadBomCsvParser`, `IQuotePdfWriter` **aynen** kullanılır | Ajan ekrandakiyle birebir aynı sonucu alır; Excel eşitlik testleri MCP'yi de korur |
| Durum | **Durumsuz araç çağrısı**: her çağrı DB'den taze yükler → işlemi yapar → hemen yazar (`ImmediatePersistence`) → revizyonu artırır | WPF ile aynı anda çalışırken bayat bellek sorunu MCP tarafında hiç oluşmaz |
| SDK | Resmi C# SDK: NuGet `ModelContextProtocol` (github.com/modelcontextprotocol/csharp-sdk). **Başlarken Context7/NuGet ile güncel sürüm ve API doğrulanacak** (`AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly()`, `[McpServerToolType]`, `[McpServerTool]`, `[Description]`) | Şema üretimi ve protokol hazır |

### Proje bağımlılıkları

```
FiyatHesaplama.Mcp  →  ViewModels (yalnız Services ad alanı), Data, Interop, Core
```

ViewModels projesine bağımlılık geçici olarak kabul (servisler orada). İleride `Services` ayrı bir `FiyatHesaplama.Application` projesine taşınabilir; bu planın şartı değil.

## 3. Aşama 0 — Ortak kompozisyon (ön hazırlık)

Şu an DI kaydı `Wpf/App.xaml.cs` → `ConfigureServices` içinde. MCP aynı kaydı kopyalamasın:

1. `ViewModels/Services/ServiceRegistration.cs` (ya da yeni Application projesi):
   `IServiceCollection AddFiyatHesaplamaCore(this IServiceCollection s, string databasePath, bool immediatePersistence)`
   - `SqliteDatabase` (+ `Migrate()`), tüm `I*Store`'lar, `IQuotePdfWriter`, `IWorkbookImporter`, `IBackupService`, kur kaynağı, `Workspace`, `InventoryBook`, `QuoteBook`, `PartMergeService`, `MaterialPlanner`, `DocumentExports`, `TimeProvider`.
   - `immediatePersistence: true` → `ImmediatePersistence` (testlerdeki Fakes'ten üretime taşınır); `false` → `DebouncedPersistence`.
2. `DatabasePath` tek yerde: `Data/AppPaths.cs` (`%LOCALAPPDATA%\FiyatHesaplama\fiyat.db`), ortam değişkeni `FIYAT_DB` ile geçersiz kılınabilir (testler ve deneme için).
3. WPF `ConfigureServices` bunu çağırır + kendi UI kayıtlarını ekler. Davranış değişmemeli: tüm testler geçmeli.

## 4. Aşama 1 — Eşzamanlılık: WPF açıkken ajan yazarsa

Sorun: WPF verileri açılışta belleğe alır; dışarıdan yazılanı görmez; kendi sonraki kaydı (kayıt bazında) ajanın değişikliğini ezebilir.

Çözüm:

1. **Migration 12** — `sync_state` tablosu: `id=1, revision INTEGER, writer TEXT, changed_at TEXT`. Ayrıca `ai_log` tablosu (bkz. §6).
2. Her yazan (WPF flush, MCP araç çağrısı) aynı işlemde `revision = revision + 1, writer = 'wpf' | 'mcp'` yazar. Yer: `SqliteDatabase`'e `BumpRevision(writer)`; store'ların yazma yolları ya da persistence flush sonrası tek çağrı.
3. **WPF izleyici** (`ExternalChangeWatcher`, ViewModels/Services): 2 sn'de bir `revision` okur (ucuz tek satır). Bilinenden büyük ve `writer != 'wpf'` ise:
   - önce bekleyen kayıtları `Flush()` et,
   - `Workspace.ReplaceAll(store.Load())`, `InventoryBook.Load()`, `QuoteBook.Load()` (bu sırayla; teklifler ürün ve stoğa bakar),
   - kullanıcıya bilgi şeridi: *"Yapay zeka değişiklik yaptı (3 parça, 1 teklif) — ekran yenilendi."*
   - Açık düzenleme varsa (hücre düzenleniyor) yenilemeyi düzenleme bitene kadar ertele.
4. Aynı kayda aynı anda iki taraf yazarsa son yazan kazanır (kabul edilen risk; pencere en çok 500 ms + 2 sn). `ai_log` sayesinde iz kalır.
5. `PRAGMA data_version` alternatifi değerlendirildi: bağlantı havuzunda güvenilmez, "kim yazdı" bilgisini vermez → revizyon tablosu seçildi.

Testler: iki `SqliteDatabase` örneği aynı dosyada; biri yazar, izleyici diğerinde yeniden yüklemeyi tetikler; WPF'in kendi yazması tetiklemez.

## 5. Aşama 2 — MCP sunucusu ve araçlar

### 5.1 Genel kurallar

- Araç adları İngilizce snake_case (istemciler arası uyum), **açıklamalar Türkçe** ve alan kurallarını içerir (fiyatlar TRY/adet KDV hariç, kademe biçimi vb.).
- Kimlikler: yanıtlarda hem `id` (Guid) hem okunur ad döner; girdi olarak ad **veya** id kabul edilir (`product: "PLC 6-5 V01"`). Ad birden çok kayda uyuyorsa hata: aday listesiyle.
- Sayılar yanıtta iki biçimde: ham (`412.5`) ve gösterim (`"412,50 TL"`, `TrFormat`).
- Hatalar `isError` ile, Türkçe ve **ne yapılacağını söyleyen** mesajla (*"3 parçanın fiyatı yok: … — `part_upsert` ile fiyat girin ya da `allow_unpriced: true` verin."*).
- Her yazma aracı `dry_run` (varsayılan `false`) destekler: değişikliği uygulamadan önizleme döner.
- Liste yanıtları sayfalı (`limit`, varsayılan 50; `offset`).

### 5.2 Araç listesi

**Okuma (yan etkisiz)**

| Araç | Girdi | Çıktı |
|---|---|---|
| `search_parts` | `query`, `package?`, `only_unpriced?`, `limit?` | değer, kılıf, eş değerler, fiyat, maliyet tedarikçisi, stok, kullanım |
| `get_part` | `part` | tüm alanlar + tedarikçi fiyatları + alternatifler |
| `list_products` | `include_archived?` | ad, revizyon, BOM satır sayısı, fiyatsız satır sayısı |
| `get_product` | `product`, `quantity?` | girdiler, BOM (eşleşme türüyle), maliyet/satış özeti |
| `calculate_price` | `product`, `quantity`, `discount_percent?` | `Workspace.Price` sonucu: birim maliyet, satış, kâr, fiyatsız satırlar, bayat fiyat uyarıları |
| `list_quotes` | `status?`, `customer?` | numara, müşteri, durum, toplam |
| `get_quote` | `quote` | satırlar, fiyatlandırma, onaylı alternatifler, üretim eksikleri |
| `get_stock` | `part?`, `below_critical?` | stok, kritik seviye, rezerve |
| `get_requirements` | `quote?` / `product+quantity?` | `MaterialPlanner` çıktısı |
| `get_assumptions` | – | kur, kur tarihi, genel varsayımlar |

**Yazma**

| Araç | Not |
|---|---|
| `upsert_part` | anahtar (değer+kılıf) ile bul ya da oluştur; fiyat girilince `PriceAge.Stamp` tarih vurur |
| `set_supplier_price` | `part, supplier, price, currency (TRY/USD), use_for_cost?` |
| `delete_part` | kullanımda ise reddeder (kullanım sayısını söyler); `dry_run` önerilir |
| `create_product` | `name`, girdiler (katman, ebat, adet …) |
| `update_product` | yalnız verilen alanlar değişir |
| `archive_product` | silme yerine; `delete_product` **yok** (bilinçli) |
| `import_kicad_bom` | `product`, `csv_path` → `KiCadBomCsvParser` + `BomComparison`; eşleşmeyenleri ve maliyetsiz önerilerini döner; `apply: false` varsayılan (önce önizleme) |
| `create_quote` | `customer`, `lines:[{product, quantity, discount_percent?}]`, `note?`; fiyatsız satır varsa `allow_unpriced` olmadan reddeder |
| `update_quote` | yalnız `Draft` durumunda |
| `export_quote_pdf` | `quote`, `path?` (varsayılan Belgeler\Teklifler\…) → dosya yolu döner |
| `change_quote_status` | `quote`, `to`, **`confirm: true` zorunlu**; `Sent`/`Approved` öncesi `QuoteEditorViewModel.UnpricedWarning` ile aynı uyarı mantığı (Core'a taşınacak) |
| `record_stock_movement` | giriş / çıkış / sayım; `dry_run` önerilir |

Bilinçli olarak **yok**: parça birleştirme/ayırma, ürün silme, yedekten geri dönme, Excel'den toplu içe aktarma. Bunlar geri dönüşü zor işler; ekrandan yapılır.

### 5.3 Sunucu talimatı

MCP `initialize` yanıtındaki sunucu talimatına (SDK destekliyorsa) kısa iş akışı yazılır: *"Teklif öncesi `calculate_price` ile fiyatsız satır kontrolü yap; kur bayatsa kullanıcıya söyle; yazma işlemlerinde önce `dry_run`."* Aynı metin skill'e de girer (§8).

## 6. Aşama 3 — Güvenlik ve izlenebilirlik

1. **Otomatik yedek**: MCP süreci ilk yazma çağrısından önce `IBackupService` ile yedek alır (oturum başına bir kez; ad: `FiyatHesaplama_<tarih>_mcp.db`). Saklama sayısı mevcut kuralla.
2. **`ai_log` tablosu** (migration 12): `at, tool, arguments_json, summary, result (ok/error), revision`. Her yazma çağrısı bir satır.
3. WPF'te **"Yapay zeka geçmişi"** listesi (Yedekler sekmesinin yanında ya da altında): ne zaman, hangi araç, ne değişti; satırdan ilgili kayda git.
4. Onay katmanları: istemci (Claude) her araç çağrısında izin sorar + `confirm`/`dry_run` sunucu tarafı ikinci kilit.
5. Dosya yolları: `export_quote_pdf` ve `import_kicad_bom` yalnız kullanıcı klasörleri altında (Belgeler, Masaüstü, İndirilenler) — keyfi yol yazma/okuma yok.
6. Sunucu ağ dinlemez (stdio). Kur güncellemesi (TCMB) mevcut kaynaktan, yalnız `get_assumptions` istenirse değil — kur güncelleme aracı ilk sürümde yok.

## 7. Aşama 4 — Uygulama içi "Yapay zeka bağlantısı" ekranı

Genel Varsayımlar ya da yeni sekme altında:

- **Claude Desktop'a bağla** düğmesi: `%APPDATA%\Claude\claude_desktop_config.json` dosyasını okur, yedeğini alır, `mcpServers.pcb-fiyat = { command: "<kurulum>\PcbFiyatTeklif.Mcp.exe" }` girdisini **birleştirerek** ekler (diğer sunuculara dokunmaz), "Claude Desktop'ı yeniden başlatın" der. Dosya yoksa oluşturur. Yapılandırma biçimi uygulama sırasında güncel belgeden doğrulanacak.
- **Claude Code komutu**: `claude mcp add pcb-fiyat -- "<yol>"` kopyala düğmesi.
- **Diğer istemciler**: exe yolu + kısa JSON örneği kopyala.
- Durum: son MCP çağrısı zamanı (`ai_log`'dan), bağlantıyı kaldır düğmesi.
- Taşınabilir zip'te yol exe'nin bulunduğu klasörden hesaplanır; kullanıcı zip'i taşırsa ekran "yol değişti, yeniden bağla" uyarısı verir.

## 8. Aşama 5 — Skill

`skills/pcb-fiyat/SKILL.md` (repo içinde; kullanıcı Claude'a ekler ya da Claude Code proje skill'i olarak):

- ne zaman kullanılır (teklif, maliyet, parça, BOM soruları)
- iş akışları: teklif hazırlama, yeni ürün + KiCad BOM, fiyat güncelleme, stok kontrolü
- alan kuralları: fiyatlar TRY/adet KDV hariç; eşleşme Değer+Kılıf, eş değerler, "her değer"; maliyetsiz satırlar (TP, MH, fiducial); kur bayatlığı; iskonto mantığı (`pricing-domain` skill'inden özet)
- yapılmaması gerekenler: kullanıcı onayı olmadan `change_quote_status`, fiyat uydurmak (fiyat bilinmiyorsa sor)

Diğer yapay zekalar için aynı metin "sistem talimatı" olarak verilebilir.

## 9. Aşama 6 — Paketleme

- `build.ps1`: `dotnet publish src\FiyatHesaplama.Mcp -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true` → `artifacts\publish\PcbFiyatTeklif.Mcp.exe`; zip'e ekle.
- `installer/setup.iss`: `Source: "..\artifacts\publish\PcbFiyatTeklif.Mcp.exe"; DestDir: "{app}"`.
- Boyut: ayrı self-contained exe ≈ +70 MB. Azaltma seçenekleri: `PublishTrimmed` (Sqlite/QuestPDF ile dikkat, test şart) ya da çerçeveye bağımlı yayın. İlk sürümde trim yok.
- Sürüm: MCP sunucusu uygulama sürümünü (`1.2.0`, derlemedeki Version) `serverInfo.version` olarak bildirir.

## 10. Test planı

1. **Araç birim testleri** (`tests/.../Mcp/`): araç sınıfları in-memory store'larla (mevcut Fakes) doğrudan çağrılır: ad/id çözümleme, belirsiz ad hatası, `dry_run` hiçbir şey yazmaz, fiyatsız teklif reddi, `confirm` zorunluluğu, `calculate_price` = `Workspace.Price` (Excel referans ürünüyle).
2. **Uçtan uca stdio testi**: exe geçici DB ile (`FIYAT_DB`) başlatılır; `initialize` → `tools/list` (beklenen araç adları) → `tools/call create_quote` → DB'de teklif var.
3. **Eşzamanlılık testi**: §4'teki iki bağlantılı senaryo.
4. **Elle deneme**: Claude Desktop'a bağla, örnek cümlelerle (§1) dene — veritabanı deneme kuralı (yedekle, geri yükle) geçerli.

## 11. Kararlar (2026-12-15, kullanıcı)

1. İstemciler: **Claude Desktop, Claude Code, VS Code** (Cursor yok).
2. **Ayrı exe** (`PcbFiyatTeklif.Mcp.exe`).
3. `change_quote_status` ve `delete_part` ilk sürümde **var**, `confirm` ile.
4. Bulut (HTTPS): **şimdilik gerek yok**; yalnız yerel stdio.

## 12. Uygulama sırası ve tahmini büyüklük

| # | İş | Büyüklük |
|---|---|---|
| 0 | Ortak kompozisyon, `AppPaths`, `ImmediatePersistence` üretime | küçük |
| 1 | Migration 12 (`sync_state`, `ai_log`), revizyon artırma, WPF izleyici + bilgi şeridi | orta |
| 2 | Mcp projesi, okuma araçları, testleri | orta |
| 3 | Yazma araçları, `dry_run`/`confirm`, otomatik yedek, `ai_log` yazımı, testler | büyük |
| 4 | Yapay zeka bağlantısı ekranı + geçmiş listesi | orta |
| 5 | Skill, README bölümü | küçük |
| 6 | build.ps1 / setup.iss, uçtan uca test, elle deneme, sürüm 1.2.0 | küçük |

Her aşama ayrı commit; her aşama sonunda tam test paketi (`FIYAT_EXCEL=… dotnet test`) geçmeli. 1–2 bitince okuma araçlarıyla erken deneme yapılabilir (yazma yokken risk yok).

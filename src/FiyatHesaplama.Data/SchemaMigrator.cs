using Microsoft.Data.Sqlite;

namespace FiyatHesaplama.Data;

/// <summary>
/// Sürümlü şema yönetimi. Sürüm SQLite'ın <c>PRAGMA user_version</c> alanında tutulur.
/// Yeni tablo/sütun gerektiğinde mevcut adımlar DEĞİŞTİRİLMEZ; listeye yeni bir adım eklenir
/// (ör. aşama 3'te teklifler, aşama 4'te stok hareketleri).
/// </summary>
/// <remarks>
/// Kurallar: para/oran sütunları TEXT (invariant, tam hassasiyet), enum'lar TEXT (adıyla),
/// kimlikler TEXT (Guid). Böylece kültür ve kayan nokta hataları depoya hiç giremez.
/// </remarks>
internal static class SchemaMigrator
{
    private static readonly string[] Migrations =
    [
        // 1: Ürünler, BOM, parçalar, varsayımlar (aşama 2)
        """
        CREATE TABLE settings (
            id                       INTEGER PRIMARY KEY CHECK (id = 1),
            vat_rate                 TEXT NOT NULL,
            margin_method            TEXT NOT NULL,
            hidden_cost_rate         TEXT NOT NULL,
            usd_try                  TEXT NOT NULL,
            free_shipping_threshold  TEXT NOT NULL,
            material_shipping_fee    TEXT NOT NULL,
            minimum_margin_warning   TEXT NOT NULL
        );

        CREATE TABLE products (
            id                        TEXT PRIMARY KEY,
            sort_order                INTEGER NOT NULL,
            name                      TEXT NOT NULL,
            revision                  TEXT NOT NULL,
            margin                    TEXT NOT NULL,
            quantity                  INTEGER NOT NULL,
            pcb_unit_price_usd        TEXT NOT NULL,
            pcb_fixed_cost            TEXT NOT NULL,
            pcb_shipping              TEXT NOT NULL,
            assembly_per_board        TEXT NOT NULL,
            test_per_board            TEXT NOT NULL,
            unmatched_estimate        TEXT NOT NULL,
            packaging_per_board       TEXT NOT NULL,
            material_shipping_manual  TEXT NULL,
            discount_mode             TEXT NOT NULL,
            discount_value            TEXT NOT NULL
        );

        CREATE TABLE bom_lines (
            id                  TEXT PRIMARY KEY,
            product_id          TEXT NOT NULL REFERENCES products(id) ON DELETE CASCADE,
            sort_order          INTEGER NOT NULL,
            number              TEXT NOT NULL,
            ref                 TEXT NOT NULL,
            value               TEXT NOT NULL,
            footprint           TEXT NOT NULL,
            quantity_per_board  INTEGER NOT NULL,
            note                TEXT NOT NULL
        );
        CREATE INDEX ix_bom_lines_product ON bom_lines(product_id, sort_order);

        CREATE TABLE parts (
            id               TEXT PRIMARY KEY,
            value            TEXT NOT NULL,
            package          TEXT NOT NULL,
            ozdisan_code     TEXT NOT NULL,
            manufacturer     TEXT NOT NULL,
            description      TEXT NOT NULL,
            unit_price       TEXT NULL,
            match_type       TEXT NOT NULL,
            moq              INTEGER NOT NULL,
            order_multiple   INTEGER NOT NULL,
            note             TEXT NOT NULL
        );

        CREATE TABLE part_price_breaks (
            part_id       TEXT NOT NULL REFERENCES parts(id) ON DELETE CASCADE,
            min_quantity  INTEGER NOT NULL,
            unit_price    TEXT NOT NULL,
            PRIMARY KEY (part_id, min_quantity)
        );
        """,

        // 2: Teklifler / sepet (aşama 3). Snapshot sütunları taslakta NULL'dur.
        // quote_lines.product_id bilerek yabancı anahtar DEĞİL: ürün silinse de gönderilmiş teklif yaşar.
        """
        CREATE TABLE quotes (
            id                        TEXT PRIMARY KEY,
            number                    TEXT NOT NULL UNIQUE,
            customer                  TEXT NOT NULL,
            date                      TEXT NOT NULL,
            valid_until               TEXT NULL,
            note                      TEXT NOT NULL,
            status                    TEXT NOT NULL,
            basket_discount_mode      TEXT NOT NULL,
            basket_discount_value     TEXT NOT NULL,
            snapshot_at               TEXT NULL,
            snap_vat_rate             TEXT NULL,
            snap_margin_method        TEXT NULL,
            snap_hidden_cost_rate     TEXT NULL,
            snap_usd_try              TEXT NULL,
            snap_free_shipping        TEXT NULL,
            snap_shipping_fee         TEXT NULL,
            snap_minimum_margin       TEXT NULL
        );

        CREATE TABLE quote_lines (
            id                        TEXT PRIMARY KEY,
            quote_id                  TEXT NOT NULL REFERENCES quotes(id) ON DELETE CASCADE,
            sort_order                INTEGER NOT NULL,
            product_id                TEXT NOT NULL,
            quantity                  INTEGER NOT NULL,
            discount_mode             TEXT NOT NULL,
            discount_value            TEXT NOT NULL,
            note                      TEXT NOT NULL,
            snap_product_name         TEXT NULL,
            snap_unit_cost            TEXT NULL,
            snap_unit_price_excl_vat  TEXT NULL,
            snap_unit_price_incl_vat  TEXT NULL,
            snap_discounted_price     TEXT NULL
        );
        CREATE INDEX ix_quote_lines_quote ON quote_lines(quote_id, sort_order);
        """,

        // 3: Stok (aşama 4). Hareketler yalnızca eklenir; parça silinse de geçmiş kalır (yabancı anahtar yok).
        """
        CREATE TABLE stock_movements (
            id            TEXT PRIMARY KEY,
            date          TEXT NOT NULL,
            part_id       TEXT NOT NULL,
            kind          TEXT NOT NULL,
            quantity      INTEGER NOT NULL,
            unit_price    TEXT NULL,
            source        TEXT NOT NULL,
            note          TEXT NOT NULL,
            quote_id      TEXT NULL,
            reversal_of   TEXT NULL
        );
        CREATE INDEX ix_stock_movements_part ON stock_movements(part_id, date);

        ALTER TABLE parts ADD COLUMN critical_level INTEGER NULL;
        ALTER TABLE parts ADD COLUMN location TEXT NOT NULL DEFAULT '';

        ALTER TABLE settings ADD COLUMN cart_code_header TEXT NULL;
        ALTER TABLE settings ADD COLUMN cart_quantity_header TEXT NULL;
        ALTER TABLE settings ADD COLUMN cart_separator TEXT NULL;
        """,

        // 4: Aşama 5 — kur geçmişi ve fiyat yaşı (bölüm 18), adet–fiyat tablosu (15), yedek sayısı (20).
        // Yeni ayar sütunları NULL olabilir: NULL = varsayılan değer (eski veritabanları için).
        // Mevcut fiyatlı parçaların fiyat tarihi bilinmiyor; "bugün" ile başlatılır ki yaş uyarısı bundan sonra işlesin.
        """
        CREATE TABLE exchange_rates (
            id           TEXT PRIMARY KEY,
            date         TEXT NOT NULL,
            rate         TEXT NOT NULL,
            kind         TEXT NOT NULL,
            source       TEXT NOT NULL,
            recorded_at  TEXT NOT NULL
        );

        ALTER TABLE parts ADD COLUMN price_date TEXT NULL;
        UPDATE parts SET price_date = date('now', 'localtime')
         WHERE unit_price IS NOT NULL OR id IN (SELECT part_id FROM part_price_breaks);

        ALTER TABLE settings ADD COLUMN usd_try_date TEXT NULL;
        ALTER TABLE settings ADD COLUMN rate_kind TEXT NULL;
        ALTER TABLE settings ADD COLUMN price_age_days INTEGER NULL;
        ALTER TABLE settings ADD COLUMN rate_age_days INTEGER NULL;
        ALTER TABLE settings ADD COLUMN show_quantity_table INTEGER NULL;
        ALTER TABLE settings ADD COLUMN quantity_tiers TEXT NULL;
        ALTER TABLE settings ADD COLUMN backup_keep INTEGER NULL;
        """,

        // 5: Aşama 6 — teklif belgesi. Satırda "Kademeli fiyat ekle" (bölüm 15) ve gönderilmiş teklifin donmuş
        // kademe fiyatları; teklif PDF'indeki satıcı bilgileri (NULL = boş).
        """
        ALTER TABLE quote_lines ADD COLUMN include_tiers INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE quote_tier_prices (
            quote_id             TEXT NOT NULL REFERENCES quotes(id) ON DELETE CASCADE,
            line_id              TEXT NOT NULL,
            quantity             INTEGER NOT NULL,
            unit_price_incl_vat  TEXT NOT NULL,
            PRIMARY KEY (line_id, quantity)
        );
        CREATE INDEX ix_quote_tier_prices_quote ON quote_tier_prices(quote_id);

        ALTER TABLE settings ADD COLUMN company_name TEXT NULL;
        ALTER TABLE settings ADD COLUMN company_address TEXT NULL;
        ALTER TABLE settings ADD COLUMN company_contact TEXT NULL;
        ALTER TABLE settings ADD COLUMN company_tax TEXT NULL;
        ALTER TABLE settings ADD COLUMN quote_footer TEXT NULL;
        """,

        // 6: Aşama 7 — eski revizyonu arşivleme (bölüm 19).
        """
        ALTER TABLE products ADD COLUMN is_archived INTEGER NOT NULL DEFAULT 0;
        """,

        // 7: Alternatif parçalar — marka/muadil kayıtları, elle bağlar, ürün ve teklif düzeyinde onaylar.
        // part_alternatives'ta yabancı anahtar yok: parçalar INSERT OR REPLACE ile yazılır, CASCADE bağları silerdi.
        """
        ALTER TABLE parts ADD COLUMN mpn TEXT NOT NULL DEFAULT '';
        ALTER TABLE parts ADD COLUMN tolerance TEXT NOT NULL DEFAULT '';
        ALTER TABLE parts ADD COLUMN rating TEXT NOT NULL DEFAULT '';
        ALTER TABLE parts ADD COLUMN is_primary INTEGER NOT NULL DEFAULT 1;

        CREATE TABLE part_alternatives (
            part_id         TEXT NOT NULL,
            alternative_id  TEXT NOT NULL,
            PRIMARY KEY (part_id, alternative_id)
        );

        ALTER TABLE bom_lines ADD COLUMN substitute_part_id TEXT NULL;

        CREATE TABLE quote_line_substitutions (
            quote_id            TEXT NOT NULL REFERENCES quotes(id) ON DELETE CASCADE,
            line_id             TEXT NOT NULL,
            part_id             TEXT NOT NULL,
            substitute_part_id  TEXT NOT NULL,
            PRIMARY KEY (line_id, part_id)
        );
        CREATE INDEX ix_quote_line_substitutions_quote ON quote_line_substitutions(quote_id);
        """,

        // 8: Tedarikçi kodları (LCSC, Mouser…). Metin: "LCSC: C25804; Mouser: …" (SupplierCodeList biçimi).
        """
        ALTER TABLE parts ADD COLUMN supplier_codes TEXT NOT NULL DEFAULT '';
        """,

        // 9: Tedarikçi fiyatları (TRY/USD, tarihli; SupplierPriceList saklama biçimi) ve maliyette kullanılan tedarikçi.
        """
        ALTER TABLE parts ADD COLUMN supplier_prices TEXT NOT NULL DEFAULT '';
        ALTER TABLE parts ADD COLUMN cost_supplier TEXT NULL;
        """,

        // 10: Maliyetsiz BOM satırı (test noktası, montaj deliği…).
        """
        ALTER TABLE bom_lines ADD COLUMN is_cost_free INTEGER NOT NULL DEFAULT 0;
        """,

        // 11: Eş değerler ("ARTI; OK; MENU") ve değerden bağımsız eşleşme (aynı fiziksel parça, farklı BOM adları).
        """
        ALTER TABLE parts ADD COLUMN value_aliases TEXT NOT NULL DEFAULT '';
        ALTER TABLE parts ADD COLUMN match_any_value INTEGER NOT NULL DEFAULT 0;
        """,

        // 12: Süreçler arası değişiklik sayacı (masaüstü + MCP aynı dosyaya yazar) ve yapay zeka işlem geçmişi.
        """
        CREATE TABLE sync_state (
            writer      TEXT PRIMARY KEY,
            revision    INTEGER NOT NULL,
            changed_at  TEXT NOT NULL
        );

        CREATE TABLE ai_log (
            id              INTEGER PRIMARY KEY AUTOINCREMENT,
            at              TEXT NOT NULL,
            tool            TEXT NOT NULL,
            arguments_json  TEXT NOT NULL,
            summary         TEXT NOT NULL,
            ok              INTEGER NOT NULL
        );
        """,
    ];

    public static int LatestVersion => Migrations.Length;

    public static void Migrate(SqliteConnection connection)
    {
        var current = GetVersion(connection);
        if (current > LatestVersion)
            throw new InvalidOperationException(
                $"Veritabanı sürümü ({current}) uygulamanın desteklediğinden ({LatestVersion}) yeni. Uygulamayı güncelleyin.");

        for (var version = current + 1; version <= LatestVersion; version++)
        {
            using var tx = connection.BeginTransaction();
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations[version - 1] + $"\nPRAGMA user_version = {version};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private static int GetVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}

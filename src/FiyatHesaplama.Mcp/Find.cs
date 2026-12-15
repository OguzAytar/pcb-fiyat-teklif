using System.Globalization;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Core.Domain;
using FiyatHesaplama.Core.Quotes;
using ModelContextProtocol;

namespace FiyatHesaplama.Mcp;

/// <summary>
/// Girdideki adı ya da kimliği kayda çevirir. Ad birden çok kayda uyuyorsa adaylarla hata verir; tahmin yapmaz.
/// </summary>
public static class Find
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static bool Same(string? a, string? b) =>
        string.Compare(a?.Trim(), b?.Trim(), Tr, CompareOptions.IgnoreCase) == 0;

    public static bool Contains(string? text, string query) =>
        text is not null && Tr.CompareInfo.IndexOf(text, query, CompareOptions.IgnoreCase) >= 0;

    // ------------------------------------------------------------------ ürün

    /// <param name="text">Kimlik (Guid) ya da ürün adı (büyük/küçük harf duyarsız). Arşivdekiler de bulunur.</param>
    public static Product Product(Session s, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new McpException("Ürün adı ya da kimliği verilmedi.");
        if (Guid.TryParse(text.Trim(), out var id))
            return s.Workspace.FindProduct(id) ?? throw new McpException($"'{text}' kimlikli ürün yok. `list_products` ile bakın.");

        var exact = s.Workspace.Products.Where(p => Same(p.Name, text)).ToList();
        if (exact.Count == 1) return exact[0];
        if (exact.Count > 1)
            throw new McpException($"'{text}' adında {exact.Count} ürün var; kimlikle belirtin: " +
                                   string.Join("; ", exact.Select(p => $"{p.Id}{(p.IsArchived ? " (arşivde)" : "")}")));

        var partial = s.Workspace.Products.Where(p => Contains(p.Name, text.Trim())).ToList();
        var active = partial.Where(p => !p.IsArchived).ToList();
        if (active.Count == 1) return active[0];
        if (partial.Count == 1) return partial[0];
        throw new McpException(partial.Count == 0
            ? $"'{text}' adlı ürün bulunamadı. `list_products` ile mevcut ürünlere bakın."
            : $"'{text}' birden çok ürüne uyuyor, tam adı yazın: " + string.Join("; ", partial.Select(p => p.Name)));
    }

    // ------------------------------------------------------------------ parça

    /// <param name="text">
    /// Kimlik, "DEĞER|KILIF" anahtarı (ör. "10K|R_0805"), Özdisan kodu, üretici parça no ya da tek başına değer
    /// (yalnızca bir kayda uyuyorsa).
    /// </param>
    public static Part Part(Session s, string text) =>
        TryPart(s, text, out var error) ?? throw new McpException(error!);

    public static Part? TryPart(Session s, string text, out string? error)
    {
        error = null;
        var parts = s.Workspace.Parts;
        if (string.IsNullOrWhiteSpace(text)) { error = "Parça verilmedi."; return null; }
        text = text.Trim();

        if (Guid.TryParse(text, out var id))
        {
            var byId = s.Workspace.FindPart(id);
            if (byId is null) error = $"'{text}' kimlikli parça yok.";
            return byId;
        }

        if (text.Contains('|'))
        {
            var (value, package) = SplitKey(text);
            var key = PartKey.Create(value, package);
            if (s.Workspace.Catalog.Find(key) is { } primary) return s.Workspace.FindPart(primary.Id);
            error = $"'{key}' anahtarlı parça yok. Değer ve kılıfı `search_parts` ile kontrol edin; yeni ise `upsert_part` ile ekleyin.";
            return null;
        }

        var codes = parts.Where(p => Same(p.OzdisanCode, text) || Same(p.ManufacturerPartNumber, text)).ToList();
        if (codes.Count == 1) return codes[0];

        var byValue = parts.Where(p => Same(p.Value, text)).ToList();
        if (byValue.Count == 1) return byValue[0];

        var candidates = codes.Concat(byValue).DistinctBy(p => p.Id).ToList();
        error = candidates.Count == 0
            ? $"'{text}' ile eşleşen parça yok. `search_parts` ile arayın."
            : $"'{text}' birden çok parçaya uyuyor; \"DEĞER|KILIF\" ya da kimlikle belirtin: " +
              string.Join("; ", candidates.Take(10).Select(p => $"{p.Key} ({p.Id})"));
        return null;
    }

    /// <summary>"10K | R_0805" → ("10K", "R_0805").</summary>
    public static (string Value, string Package) SplitKey(string key)
    {
        var i = key.IndexOf('|');
        return i < 0 ? (key.Trim(), "") : (key[..i].Trim(), key[(i + 1)..].Trim());
    }

    // ------------------------------------------------------------------ teklif

    /// <param name="text">Teklif numarası ("TKL-2026-0012", ya da yalnızca "12" / "0012") veya kimlik.</param>
    public static Quote Quote(Session s, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new McpException("Teklif numarası verilmedi.");
        text = text.Trim();
        if (Guid.TryParse(text, out var id))
            return s.Quotes.Find(id) ?? throw new McpException($"'{text}' kimlikli teklif yok.");

        var exact = s.Quotes.Quotes.FirstOrDefault(q => Same(q.Number, text));
        if (exact is not null) return exact;

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
        {
            var suffix = s.Quotes.Quotes.Where(q => q.Number.Split('-').LastOrDefault() is { } last
                                                     && int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m == n).ToList();
            if (suffix.Count == 1) return suffix[0];
            if (suffix.Count > 1)
                throw new McpException($"'{text}' birden çok teklife uyuyor: {string.Join(", ", suffix.Select(q => q.Number))}. Tam numarayı yazın.");
        }
        throw new McpException($"'{text}' numaralı teklif yok. `list_quotes` ile bakın.");
    }

    /// <summary>"draft", "taslak", "sent", "gönderildi" … → durum.</summary>
    public static QuoteStatus Status(string text)
    {
        var t = text.Trim().ToLower(Tr);
        return t switch
        {
            "draft" or "taslak" => QuoteStatus.Draft,
            "sent" or "gönderildi" or "gonderildi" => QuoteStatus.Sent,
            "approved" or "onaylandı" or "onaylandi" => QuoteStatus.Approved,
            "produced" or "üretildi" or "uretildi" => QuoteStatus.Produced,
            "cancelled" or "canceled" or "iptal" => QuoteStatus.Cancelled,
            _ => throw new McpException($"'{text}' bir teklif durumu değil. Geçerli: draft, sent, approved, produced, cancelled."),
        };
    }
}

namespace FiyatHesaplama.Core.Bom;

/// <summary>Kılıf ve Anahtar türetme kuralları (prompt.md bölüm 7).</summary>
public static class PartKey
{
    /// <summary>
    /// Kılıf = ayak izinin '_' ile ayrılmış ilk iki parçası.
    /// "C_0805_2012Metric" → "C_0805"; "SOIC-8_3.9x4.9mm_P1.27mm" → "SOIC-8_3.9x4.9mm".
    /// İki parça yoksa ayak izinin tamamı; boşsa boş.
    /// </summary>
    public static string PackageFromFootprint(string? footprint)
    {
        if (string.IsNullOrEmpty(footprint)) return "";
        var parts = footprint.Split('_');
        return parts.Length >= 2 ? parts[0] + "_" + parts[1] : footprint;
    }

    /// <summary>Anahtar = Trim(Value) + "|" + Kılıf. Karşılaştırma büyük/küçük harf duyarsızdır (Excel MATCH gibi).</summary>
    public static string Create(string? value, string? package) =>
        (value ?? "").Trim() + "|" + (package ?? "");
}

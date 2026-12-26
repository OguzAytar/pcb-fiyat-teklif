namespace FiyatHesaplama.Core.Bom;

/// <summary>Kılıf ve Anahtar türetme kuralları (prompt.md bölüm 7).</summary>
public static class PartKey
{
    /// <summary>
    /// Kılıf = ayak izinin '_' ile ayrılmış ilk iki parçası.
    /// "C_0805_2012Metric" → "C_0805"; "SOIC-8_3.9x4.9mm_P1.27mm" → "SOIC-8_3.9x4.9mm".
    /// KiCad şema BOM'u ayak izini "Kütüphane:AyakIzi" biçiminde verir; kütüphane adı (son ':' işaretine kadar) atılır:
    /// "Capacitor_SMD:C_0805_2012Metric" → "C_0805".
    /// İki parça yoksa ayak izinin tamamı; boşsa boş.
    /// </summary>
    public static string PackageFromFootprint(string? footprint)
    {
        var name = FootprintName(footprint);
        var parts = name.Split('_');
        return parts.Length >= 2 ? parts[0] + "_" + parts[1] : name;
    }

    /// <summary>Kütüphane adı atılmış tam ayak izi: "Display:LED_Panel_320x160" → "LED_Panel_320x160". Boşsa boş.</summary>
    public static string FootprintName(string? footprint)
    {
        if (string.IsNullOrWhiteSpace(footprint)) return "";
        var name = footprint.Trim();
        var colon = name.LastIndexOf(':');
        return colon >= 0 && colon < name.Length - 1 ? name[(colon + 1)..] : name;
    }

    /// <summary>Anahtar = Trim(Value) + "|" + Kılıf. Karşılaştırma büyük/küçük harf duyarsızdır (Excel MATCH gibi).</summary>
    public static string Create(string? value, string? package) =>
        (value ?? "").Trim() + "|" + (package ?? "");
}

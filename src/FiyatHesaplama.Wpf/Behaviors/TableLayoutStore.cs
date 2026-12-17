using System.IO;
using System.Text.Json;
using FiyatHesaplama.Data;

namespace FiyatHesaplama.Wpf.Behaviors;

/// <summary>Bir sütunun kullanıcıya ait düzeni. <see cref="Width"/> null = XAML'deki genişlik ("*" sütunlar).</summary>
public sealed class ColumnLayout
{
    public string Key { get; set; } = "";
    public double? Width { get; set; }
    public int Index { get; set; }
    public bool Visible { get; set; } = true;
}

public sealed class TableLayout
{
    public List<ColumnLayout> Columns { get; set; } = [];
    public int? Frozen { get; set; }
}

/// <summary>
/// Tabloların kullanıcı düzeni (sütun genişliği, sırası, gizliliği, sabit sütun sayısı): veritabanının yanındaki
/// <c>tablo-duzeni.json</c> dosyasında tutulur. Sekmeler her geçişte yeniden kurulduğu için düzen bellekte de
/// burada yaşar. Dosya bozuksa ya da yazılamıyorsa sessizce varsayılan düzene dönülür: düzen veri değildir.
/// </summary>
internal static class TableLayoutStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // Türkçe başlıklar okunur kalsın
    };
    private static Dictionary<string, TableLayout>? _layouts;

    private static string FilePath =>
        Path.Combine(Path.GetDirectoryName(AppPaths.DatabasePath) ?? ".", "tablo-duzeni.json");

    private static Dictionary<string, TableLayout> Layouts => _layouts ??= Load();

    public static TableLayout? Get(string key) => Layouts.GetValueOrDefault(key);

    public static void Set(string key, TableLayout layout)
    {
        Layouts[key] = layout;
        Save();
    }

    public static void Remove(string key)
    {
        if (Layouts.Remove(key)) Save();
    }

    private static Dictionary<string, TableLayout> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, TableLayout>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return [];
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Layouts, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

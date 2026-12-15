namespace FiyatHesaplama.Data;

/// <summary>
/// Veritabanı yolu tek yerde: masaüstü uygulaması ve MCP sunucusu aynı dosyayı kullanır.
/// Varsayılan %LOCALAPPDATA%\FiyatHesaplama\fiyat.db; <c>FIYAT_DB</c> ortam değişkeni bunu geçersiz kılar
/// (testler ve deneme için).
/// </summary>
public static class AppPaths
{
    public const string DatabaseVariable = "FIYAT_DB";

    public static string DefaultDatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiyatHesaplama", "fiyat.db");

    public static string DatabasePath =>
        Environment.GetEnvironmentVariable(DatabaseVariable) is { Length: > 0 } custom ? Path.GetFullPath(custom) : DefaultDatabasePath;
}

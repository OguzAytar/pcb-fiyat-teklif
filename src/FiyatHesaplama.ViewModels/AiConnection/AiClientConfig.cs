using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FiyatHesaplama.ViewModels.AiConnection;

/// <summary>Ayar dosyasını uygulamanın kendisi düzenleyebildiği yapay zeka istemcileri.</summary>
public enum AiClientKind
{
    /// <summary>claude_desktop_config.json → "mcpServers".</summary>
    ClaudeDesktop,

    /// <summary>VS Code kullanıcı mcp.json → "servers" (type: stdio).</summary>
    VsCode,
}

/// <param name="ConfigPath">İstemcinin MCP ayar dosyası (yoksa bağlanırken oluşturulur).</param>
/// <param name="IsInstalled">İstemci bu bilgisayarda bulundu mu (ayar klasörü var mı).</param>
public sealed record AiClientTarget(AiClientKind Kind, string DisplayName, string ConfigPath, bool IsInstalled)
{
    /// <summary>Sunucuların durduğu kök anahtar.</summary>
    public string RootKey => Kind == AiClientKind.VsCode ? "servers" : "mcpServers";
}

/// <summary>Bir istemcinin ayar dosyasında bu sunucunun durumu.</summary>
public enum AiConnectionState
{
    NotConnected,
    Connected,

    /// <summary>Kayıt var ama başka bir exe'yi gösteriyor (uygulama taşınmış ya da güncellenmiş).</summary>
    WrongPath,

    /// <summary>Dosya okunamıyor (bozuk JSON): uygulama dokunmaz, kullanıcı elle düzeltir.</summary>
    Unreadable,
}

/// <summary>
/// İstemci ayar dosyalarına "pcb-fiyat" sunucusunu ekler / çıkarır. Diğer sunuculara ve alanlara dokunmaz.
/// Yorumlu JSON (VS Code) okunur; yazarken yorumlar korunamaz, bu yüzden çağıran önce dosyanın yedeğini alır.
/// </summary>
public static class AiClientConfig
{
    public const string ServerName = "pcb-fiyat";

    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Bu bilgisayardaki Claude Desktop (normal kurulum ya da Microsoft Store) ve VS Code ayar dosyaları.</summary>
    public static IReadOnlyList<AiClientTarget> Discover()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Microsoft Store sürümü %APPDATA%'yı kendi paket klasörüne yönlendirir; o varsa ayar orada okunur.
        var packages = Path.Combine(local, "Packages");
        var store = Directory.Exists(packages)
            ? Directory.EnumerateDirectories(packages, "Claude_*").FirstOrDefault()
            : null;
        var claudeFolder = store is not null
            ? Path.Combine(store, "LocalCache", "Roaming", "Claude")
            : Path.Combine(roaming, "Claude");
        var claudeInstalled = store is not null || Directory.Exists(Path.Combine(roaming, "Claude"))
                              || File.Exists(Path.Combine(local, "AnthropicClaude", "claude.exe"));

        var vsCodeFolder = Path.Combine(roaming, "Code", "User");
        return
        [
            new(AiClientKind.ClaudeDesktop, "Claude Desktop", Path.Combine(claudeFolder, "claude_desktop_config.json"), claudeInstalled),
            new(AiClientKind.VsCode, "VS Code", Path.Combine(vsCodeFolder, "mcp.json"), Directory.Exists(vsCodeFolder)),
        ];
    }

    /// <summary>İstemcinin bu sunucu için beklediği kayıt.</summary>
    public static JsonObject Entry(AiClientKind kind, string exePath) => kind == AiClientKind.VsCode
        ? new JsonObject { ["type"] = "stdio", ["command"] = exePath, ["args"] = new JsonArray() }
        : new JsonObject { ["command"] = exePath, ["args"] = new JsonArray() };

    public static AiConnectionState State(string? json, AiClientTarget target, string exePath)
    {
        if (string.IsNullOrWhiteSpace(json)) return AiConnectionState.NotConnected;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: ReadOptions);
        }
        catch (JsonException)
        {
            return AiConnectionState.Unreadable;
        }
        if (root?[target.RootKey]?[ServerName] is not JsonObject entry) return AiConnectionState.NotConnected;
        var command = entry["command"]?.GetValueKind() == JsonValueKind.String ? entry["command"]!.GetValue<string>() : null;
        return string.Equals(command, exePath, StringComparison.OrdinalIgnoreCase) ? AiConnectionState.Connected : AiConnectionState.WrongPath;
    }

    /// <summary>Kaydı ekler ya da günceller; dosyanın geri kalanı aynen kalır.</summary>
    /// <exception cref="JsonException">Dosya geçerli JSON değil (üzerine yazılmaz).</exception>
    public static string Connect(string? json, AiClientTarget target, string exePath)
    {
        var root = Parse(json);
        if (root[target.RootKey] is not JsonObject servers)
        {
            servers = new JsonObject();
            root[target.RootKey] = servers;
        }
        servers[ServerName] = Entry(target.Kind, exePath);
        return root.ToJsonString(WriteOptions);
    }

    /// <summary>Kaydı çıkarır; kayıt yoksa null (dosyaya dokunulmaz).</summary>
    public static string? Disconnect(string? json, AiClientTarget target)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var root = Parse(json);
        if (root[target.RootKey] is not JsonObject servers || !servers.Remove(ServerName)) return null;
        return root.ToJsonString(WriteOptions);
    }

    /// <summary>Claude Code için kullanıcı kapsamında ekleme komutu.</summary>
    public static string ClaudeCodeCommand(string exePath) => $"claude mcp add --scope user {ServerName} -- \"{exePath}\"";

    /// <summary>Diğer istemciler için örnek ayar.</summary>
    public static string GenericJson(string exePath) =>
        new JsonObject { ["mcpServers"] = new JsonObject { [ServerName] = Entry(AiClientKind.ClaudeDesktop, exePath) } }.ToJsonString(WriteOptions);

    private static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonObject();
        return JsonNode.Parse(json, documentOptions: ReadOptions) as JsonObject
               ?? throw new JsonException("Ayar dosyasının kökü bir JSON nesnesi değil.");
    }
}

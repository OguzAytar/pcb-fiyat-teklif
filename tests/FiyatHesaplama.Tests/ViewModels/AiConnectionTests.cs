using System.Text.Json.Nodes;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.ViewModels.AiConnection;
using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Yapay zeka bağlantı ekranı: istemci ayar dosyalarına ekleme/çıkarma ve geçmiş listesi.</summary>
public sealed class AiConnectionTests : IDisposable
{
    private const string Exe = @"C:\Program Files\PCB Fiyat ve Teklif\PcbFiyatTeklif.Mcp.exe";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fiyat-ai-{Guid.NewGuid():N}");

    public AiConnectionTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private AiClientTarget Claude => new(AiClientKind.ClaudeDesktop, "Claude Desktop", Path.Combine(_folder, "Claude", "claude_desktop_config.json"), true);
    private AiClientTarget VsCode => new(AiClientKind.VsCode, "VS Code", Path.Combine(_folder, "Code", "mcp.json"), true);

    [Fact]
    public void Connect_DigerSunuculariVeAlanlariKorur()
    {
        const string existing = """{"mcpServers":{"other":{"command":"x.exe"}},"globalShortcut":"Ctrl+Space"}""";
        var json = JsonNode.Parse(AiClientConfig.Connect(existing, Claude, Exe))!;

        Assert.Equal("x.exe", (string)json["mcpServers"]!["other"]!["command"]!);
        Assert.Equal(Exe, (string)json["mcpServers"]!["pcb-fiyat"]!["command"]!);
        Assert.Equal("Ctrl+Space", (string)json["globalShortcut"]!);
        Assert.Equal(AiConnectionState.Connected, AiClientConfig.State(json.ToJsonString(), Claude, Exe));
        Assert.Equal(AiConnectionState.WrongPath, AiClientConfig.State(json.ToJsonString(), Claude, @"D:\baska\PcbFiyatTeklif.Mcp.exe"));
    }

    [Fact]
    public void VsCode_YorumluDosyayiOkur_TypeStdioYazar()
    {
        const string existing = """
            {
              // yorum
              "servers": { "github": { "type": "http", "url": "https://x" }, },
              "inputs": []
            }
            """;
        var json = JsonNode.Parse(AiClientConfig.Connect(existing, VsCode, Exe))!;
        Assert.Equal("stdio", (string)json["servers"]!["pcb-fiyat"]!["type"]!);
        Assert.NotNull(json["servers"]!["github"]);
        Assert.NotNull(json["inputs"]);

        var removed = JsonNode.Parse(AiClientConfig.Disconnect(json.ToJsonString(), VsCode)!)!;
        Assert.Null(removed["servers"]!["pcb-fiyat"]);
        Assert.NotNull(removed["servers"]!["github"]);
        Assert.Null(AiClientConfig.Disconnect(removed.ToJsonString(), VsCode));   // kayıt yoksa dosyaya dokunulmaz
    }

    [Fact]
    public void BozukDosya_OkunamazDurumu_UzerineYazilmaz()
    {
        Assert.Equal(AiConnectionState.Unreadable, AiClientConfig.State("{ bozuk", Claude, Exe));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => AiClientConfig.Connect("{ bozuk", Claude, Exe));
        Assert.Equal(AiConnectionState.NotConnected, AiClientConfig.State(null, Claude, Exe));
    }

    [Fact]
    public void Komutlar_ExeYolunuTirnaklar()
    {
        Assert.Equal($"claude mcp add --scope user pcb-fiyat -- \"{Exe}\"", AiClientConfig.ClaudeCodeCommand(Exe));
        Assert.Contains("PcbFiyatTeklif.Mcp.exe", AiClientConfig.GenericJson(Exe));
        Assert.Contains("\"mcpServers\"", AiClientConfig.GenericJson(Exe));
    }

    [Fact]
    public void Sayfa_BaglarYedekAlirKaldirir_GecmisiGosterir()
    {
        var exe = Path.Combine(_folder, "PcbFiyatTeklif.Mcp.exe");
        File.WriteAllText(exe, "");
        Directory.CreateDirectory(Path.GetDirectoryName(Claude.ConfigPath)!);
        File.WriteAllText(Claude.ConfigPath, """{"mcpServers":{"other":{"command":"x.exe"}}}""");

        var log = new FakeAiLog();
        log.Add(new AiLogEntry(1, new DateTime(2026, 12, 15, 14, 5, 0), "create_quote", "{}", "TKL-2026-0001 oluşturuldu", true));
        var clipboard = new FakeClipboard();
        var page = new AiConnectionPageViewModel(new AiConnectionOptions(exe, [Claude, VsCode]), log, new FakeDialogs(confirm: true),
            clipboard, new NoShell(), TimeProvider.System);

        var claude = page.Clients[0];
        Assert.Equal("Bağlı değil", claude.State);
        claude.ConnectCommand.Execute(null);
        Assert.Equal("✔ Bağlı", claude.State);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Claude.ConfigPath)!, "*.bak-*"));   // önceki ayarın yedeği
        Assert.Contains("\"other\"", File.ReadAllText(Claude.ConfigPath));

        var vs = page.Clients[1];
        vs.ConnectCommand.Execute(null);                                     // dosya yoksa oluşturulur
        Assert.True(File.Exists(VsCode.ConfigPath));
        Assert.Equal("✔ Bağlı", vs.State);

        claude.DisconnectCommand.Execute(null);
        Assert.Equal("Bağlı değil", claude.State);
        Assert.Contains("\"other\"", File.ReadAllText(Claude.ConfigPath));

        page.CopyClaudeCodeCommandCommand.Execute(null);
        Assert.Equal(AiClientConfig.ClaudeCodeCommand(exe), clipboard.Text);

        var row = Assert.Single(page.History);
        Assert.Equal(("create_quote", "✔"), (row.Tool, row.Result));
        Assert.Contains("15.12.2026 14:05", page.LastActivity);
    }

    [Fact]
    public void ExeYoksa_BaglanmazHataGosterir()
    {
        var dialogs = new FakeDialogs();
        var page = new AiConnectionPageViewModel(new AiConnectionOptions(Path.Combine(_folder, "yok.exe"), [Claude]), new FakeAiLog(),
            dialogs, new FakeClipboard(), new NoShell(), TimeProvider.System);
        page.Clients[0].ConnectCommand.Execute(null);
        Assert.Contains("error:Bağlanamadı", dialogs.Shown);
        Assert.False(File.Exists(Claude.ConfigPath));
    }

    private sealed class FakeAiLog : IAiLog
    {
        private readonly List<AiLogEntry> _entries = [];
        public void Add(AiLogEntry entry) => _entries.Add(entry);
        public IReadOnlyList<AiLogEntry> Recent(int limit) => _entries.AsEnumerable().Reverse().Take(limit).ToList();
        public IReadOnlyList<AiLogEntry> Since(long afterId) => _entries.Where(e => e.Id > afterId).ToList();
        public long LastId() => _entries.Count == 0 ? 0 : _entries.Max(e => e.Id);
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public string? Text { get; private set; }
        public void SetText(string text) => Text = text;
    }

    private sealed class NoShell : ISystemShell
    {
        public void OpenFolder(string path) { }
        public void OpenFile(string path) { }
    }
}

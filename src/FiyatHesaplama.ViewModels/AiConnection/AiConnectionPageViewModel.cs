using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.AiConnection;

/// <param name="McpExePath">MCP sunucusunun exe'si (masaüstü uygulamasının yanında).</param>
/// <param name="Clients">Ayar dosyası uygulamadan düzenlenebilen istemciler (<see cref="AiClientConfig.Discover"/>).</param>
public sealed record AiConnectionOptions(string McpExePath, IReadOnlyList<AiClientTarget> Clients);

/// <summary>Bir istemcinin satırı: durum metni ve bağla / kaldır komutları.</summary>
public sealed partial class AiClientRow(AiClientTarget target, AiConnectionPageViewModel owner) : ObservableObject
{
    public AiClientTarget Target { get; } = target;

    public string Name => Target.DisplayName;

    public string ConfigPath => Target.ConfigPath;

    [ObservableProperty] private string _state = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DisconnectCommand))]
    private bool _isConnected;

    [RelayCommand]
    private void Connect() => owner.Connect(this);

    [RelayCommand(CanExecute = nameof(IsConnected))]
    private void Disconnect() => owner.Disconnect(this);
}

/// <summary>Yapay zeka geçmişindeki bir satır.</summary>
public sealed record AiLogRow(string At, string Tool, string Summary, string Result);

/// <summary>
/// "Yapay zeka" sayfası (docs/MCP-PLAN.md §7): Claude Desktop ve VS Code'a tek tıkla bağlama, Claude Code komutu,
/// diğer istemciler için örnek ayar ve yapay zekanın yaptığı değişikliklerin geçmişi.
/// </summary>
public sealed partial class AiConnectionPageViewModel : PageViewModel
{
    private readonly AiConnectionOptions _options;
    private readonly IAiLog _log;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly ISystemShell _shell;
    private readonly TimeProvider _clock;

    public AiConnectionPageViewModel(AiConnectionOptions options, IAiLog log, IDialogService dialogs, IClipboardService clipboard,
        ISystemShell shell, TimeProvider clock, ExternalChangeWatcher? watcher = null)
        : base("Yapay zeka")
    {
        _options = options;
        _log = log;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _shell = shell;
        _clock = clock;
        Clients = options.Clients.Select(c => new AiClientRow(c, this)).ToList();
        if (watcher is not null) watcher.Reloaded += (_, _) => RefreshHistory();
        Refresh();
    }

    public string ExePath => _options.McpExePath;

    public bool ExeExists => File.Exists(ExePath);

    public string ExeText => ExeExists
        ? ExePath
        : $"{ExePath} — BULUNAMADI. Kurulum paketiyle gelen PcbFiyatTeklif.Mcp.exe bu klasörde olmalı.";

    public IReadOnlyList<AiClientRow> Clients { get; }

    public string ClaudeCodeCommand => AiClientConfig.ClaudeCodeCommand(ExePath);

    public string GenericJson => AiClientConfig.GenericJson(ExePath);

    public ObservableCollection<AiLogRow> History { get; } = [];

    /// <summary>"Son yapay zeka işlemi: 15.12.2026 14:05 (create_quote)" ya da henüz yok.</summary>
    [ObservableProperty] private string _lastActivity = "";

    [ObservableProperty] private string _status = "";

    [RelayCommand]
    private void Refresh()
    {
        foreach (var row in Clients) RefreshState(row);
        RefreshHistory();
    }

    [RelayCommand]
    private void CopyClaudeCodeCommand()
    {
        _clipboard.SetText(ClaudeCodeCommand);
        Status = "Claude Code komutu panoya kopyalandı. Bir terminale yapıştırıp çalıştırın, sonra Claude Code'u yeniden başlatın.";
    }

    [RelayCommand]
    private void CopyGenericJson()
    {
        _clipboard.SetText(GenericJson);
        Status = "Örnek ayar panoya kopyalandı.";
    }

    internal void Connect(AiClientRow row)
    {
        if (!ExeExists)
        {
            _dialogs.ShowError("Bağlanamadı", ExeText);
            return;
        }

        var path = row.Target.ConfigPath;
        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            var updated = AiClientConfig.Connect(existing, row.Target, ExePath);
            var backup = Write(path, existing, updated);
            Status = $"{row.Name} bağlandı. {row.Name}'u tamamen kapatıp yeniden açın; araçlar 'pcb-fiyat' adıyla görünür." +
                     (backup is null ? "" : $" Önceki ayar: {Path.GetFileName(backup)}");
        }
        catch (JsonException ex)
        {
            _dialogs.ShowError("Ayar dosyası okunamadı",
                $"{path} geçerli JSON değil; üzerine yazılmadı. Dosyayı düzeltin ya da aşağıdaki örnek ayarı elle ekleyin.\n\n{ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError("Ayar dosyası yazılamadı", ex.Message);
        }
        RefreshState(row);
    }

    internal void Disconnect(AiClientRow row)
    {
        var path = row.Target.ConfigPath;
        if (!_dialogs.Confirm("Bağlantıyı kaldır", $"{row.Name} ayarından 'pcb-fiyat' sunucusu çıkarılsın mı? Diğer sunuculara dokunulmaz.")) return;
        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            if (AiClientConfig.Disconnect(existing, row.Target) is { } updated)
            {
                Write(path, existing, updated);
                Status = $"{row.Name} bağlantısı kaldırıldı. {row.Name}'u yeniden başlatın.";
            }
        }
        catch (JsonException ex)
        {
            _dialogs.ShowError("Ayar dosyası okunamadı", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError("Ayar dosyası yazılamadı", ex.Message);
        }
        RefreshState(row);
    }

    [RelayCommand]
    private void OpenConfigFolder(AiClientRow? row)
    {
        if (row is null) return;
        var folder = Path.GetDirectoryName(row.Target.ConfigPath)!;
        Directory.CreateDirectory(folder);
        _shell.OpenFolder(folder);
    }

    /// <summary>Önce mevcut dosyanın tarihli yedeği (ör. mcp.json.bak-20261215-140500), sonra yeni içerik. Yedek yolunu döner.</summary>
    private string? Write(string path, string? existing, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string? backup = null;
        if (existing is not null)
        {
            backup = $"{path}.bak-{_clock.GetLocalNow():yyyyMMdd-HHmmss}";
            File.WriteAllText(backup, existing);
        }
        File.WriteAllText(path, content);
        return backup;
    }

    private void RefreshState(AiClientRow row)
    {
        string? json = null;
        try
        {
            if (File.Exists(row.Target.ConfigPath)) json = File.ReadAllText(row.Target.ConfigPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            row.State = $"Ayar dosyası okunamadı: {ex.Message}";
            row.IsConnected = false;
            return;
        }

        var state = AiClientConfig.State(json, row.Target, ExePath);
        row.IsConnected = state is AiConnectionState.Connected or AiConnectionState.WrongPath;
        row.State = state switch
        {
            AiConnectionState.Connected => "✔ Bağlı",
            AiConnectionState.WrongPath => "⚠ Bağlı ama başka bir exe'yi gösteriyor (uygulama taşınmış olabilir): yeniden bağlayın",
            AiConnectionState.Unreadable => "⚠ Ayar dosyası geçerli JSON değil; elle düzeltilmeli",
            _ when !row.Target.IsInstalled => "Bu bilgisayarda bulunamadı (kuruluysa yine de bağlayabilirsiniz)",
            _ => "Bağlı değil",
        };
    }

    private void RefreshHistory()
    {
        IReadOnlyList<AiLogEntry> entries;
        try
        {
            entries = _log.Recent(200);
        }
        catch (Exception)
        {
            return;   // veritabanı geçici olarak kilitli: sonraki yenilemede
        }

        History.Clear();
        foreach (var e in entries)
            History.Add(new AiLogRow(e.At.ToString("dd.MM.yyyy HH:mm:ss", TrFormat.Culture), e.Tool, e.Summary, e.Ok ? "✔" : "✗ hata"));
        LastActivity = entries.Count == 0
            ? "Yapay zeka henüz bir değişiklik yapmadı."
            : $"Son yapay zeka işlemi: {entries[0].At.ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("tr-TR"))} ({entries[0].Tool})";
    }
}

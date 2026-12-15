using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.ViewModels.Backups;

/// <summary>Yedek listesindeki bir satır.</summary>
public sealed record BackupRow(string Path, string FileName, string CreatedAt, string Size);

/// <summary>
/// "Yedekler" sayfası (prompt.md bölüm 20): yedek listesi, şimdi yedekle, klasörü aç, geri yükle.
/// Açılış yedeği de buradan alınır (<see cref="RunStartupBackup"/>), böylece kural tek yerde ve test edilebilir.
/// </summary>
public sealed partial class BackupsPageViewModel : PageViewModel
{
    private readonly IBackupService _backups;
    private readonly Workspace _workspace;
    private readonly InventoryBook _inventory;
    private readonly QuoteBook _quotes;
    private readonly IPersistenceScheduler _persistence;
    private readonly IDialogService _dialogs;
    private readonly ISystemShell _shell;
    private readonly ExternalChangeWatcher? _watcher;

    public BackupsPageViewModel(IBackupService backups, Workspace workspace, InventoryBook inventory, QuoteBook quotes,
        IPersistenceScheduler persistence, IDialogService dialogs, ISystemShell shell, ExternalChangeWatcher? watcher = null)
        : base("Yedekler")
    {
        _backups = backups;
        _workspace = workspace;
        _inventory = inventory;
        _quotes = quotes;
        _persistence = persistence;
        _dialogs = dialogs;
        _shell = shell;
        _watcher = watcher;
        Refresh();
    }

    public string Folder => _backups.Folder;

    public ObservableCollection<BackupRow> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private BackupRow? _selectedItem;

    /// <summary>Son işlemin sonucu ("Açılış yedeği alındı…").</summary>
    [ObservableProperty] private string _status = "";

    /// <summary>Açılışta: tarihli yedek al, saklama sayısının üstündekileri sil. Hata uygulamayı durdurmaz.</summary>
    public void RunStartupBackup()
    {
        try
        {
            var created = _backups.Create();
            var removed = _backups.Prune(_workspace.Assumptions.BackupKeepCount);
            Status = $"Açılış yedeği alındı: {created.FileName}" + (removed > 0 ? $" · {removed} eski yedek silindi" : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Açılış yedeği alınamadı: {ex.Message}";
        }
        Refresh();
    }

    [RelayCommand]
    private void BackupNow()
    {
        _persistence.Flush();   // son 500 ms'deki değişiklikler de yedeğe girsin
        var created = TryRun(() => _backups.Create(), "Yedek alınamadı");
        if (created is null) return;
        _backups.Prune(_workspace.Assumptions.BackupKeepCount);
        Status = $"Yedek alındı: {created.FileName}";
        Refresh();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        Directory.CreateDirectory(_backups.Folder);
        _shell.OpenFolder(_backups.Folder);
    }

    [RelayCommand]
    private void RefreshList() => Refresh();

    /// <summary>Önce bekleyen kayıtlar yazılır ve mevcut veri ayrıca yedeklenir; sonra yedek geri yüklenir ve tüm veri yeniden okunur.</summary>
    [RelayCommand(CanExecute = nameof(CanRestore))]
    private void Restore()
    {
        var item = SelectedItem!;
        var message = $"{item.CreatedAt} tarihli yedek geri yüklenecek. Şu anki tüm ürünler, parçalar, teklifler ve stok " +
                      "hareketleri bu yedektekilerle DEĞİŞTİRİLECEK.\n\nMevcut veri önce ayrıca yedeklenir (bu listeden geri dönebilirsiniz).\n\nDevam edilsin mi?";
        if (!_dialogs.Confirm("Yedekten geri yükle", message)) return;

        _persistence.Flush();
        var safety = TryRun(() => _backups.Create(), "Mevcut veri yedeklenemedi; geri yükleme yapılmadı");
        if (safety is null) return;

        if (TryRun(() => { _backups.Restore(item.Path); return true; }, "Geri yüklenemedi") is not true) return;

        // Bellekteki tek kaynaklar yeniden okunur; Changed olaylarıyla tüm ekranlar tazelenir.
        _workspace.Load();
        _inventory.Load();
        _quotes.Load();
        _watcher?.Baseline();   // yedekteki değişiklik sayaçları "dışarıdan değişti" sanılmasın

        Status = $"Geri yüklendi: {item.FileName} · önceki veri: {safety.FileName}";
        Refresh();
        _dialogs.ShowInfo("Geri yüklendi", $"{item.FileName} geri yüklendi.\nÖnceki veri şu yedekte: {safety.FileName}");
    }

    private bool CanRestore() => SelectedItem is not null;

    private T? TryRun<T>(Func<T> work, string errorTitle)
    {
        try
        {
            return work();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      )
        {
            _dialogs.ShowError(errorTitle, ex.Message);
            return default;
        }
    }

    private void Refresh()
    {
        var keep = SelectedItem?.Path;
        Items.Clear();
        foreach (var b in _backups.List())
        {
            Items.Add(new BackupRow(b.Path, b.FileName, b.CreatedAt.ToString("dd.MM.yyyy HH:mm:ss", TrFormat.Culture), Size(b.SizeBytes)));
        }
        SelectedItem = Items.FirstOrDefault(i => i.Path == keep);
    }

    private static string Size(long bytes) => bytes >= 1024 * 1024
        ? $"{(bytes / 1024m / 1024m).ToString("0.0", TrFormat.Culture)} MB"
        : $"{(bytes / 1024m).ToString("0", TrFormat.Culture)} KB";
}

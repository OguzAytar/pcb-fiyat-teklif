namespace FiyatHesaplama.ViewModels.Infrastructure;

/// <summary>
/// Kullanıcıya soru/mesaj gösterme. ViewModel'ler MessageBox'ı doğrudan çağırmaz (prompt.md bölüm 1);
/// WPF uygulaması Wpf projesinde, ileride Avalonia uygulaması kendi projesinde olur. Testlerde sahte uygulama kullanılır.
/// </summary>
public interface IDialogService
{
    bool Confirm(string title, string message);

    void ShowError(string title, string message);

    void ShowInfo(string title, string message);
}

/// <summary>Dosya seçme penceresi.</summary>
public interface IFilePickerService
{
    /// <param name="filter">Ör. "Excel dosyaları|*.xlsx;*.xlsm".</param>
    /// <returns>Seçilen dosyanın yolu; iptal edilirse null.</returns>
    string? OpenFile(string title, string filter);

    /// <summary>Kaydetme yeri seçtirir; vazgeçilirse null. Var olan dosyanın üzerine yazma onayı diyalogdadır.</summary>
    string? SaveFile(string title, string filter, string defaultFileName);
}

/// <summary>Arka plan iş parçacığından arayüz iş parçacığına geçiş (ör. kayıt hatası bildirimi).</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>İşletim sistemi kabuğu: klasörü dosya gezgininde açma (bölüm 20 "Yedek klasörünü aç").</summary>
public interface ISystemShell
{
    void OpenFolder(string path);

    /// <summary>Dosyayı varsayılan uygulamasıyla açar (PDF görüntüleyici, Excel).</summary>
    void OpenFile(string path);
}

/// <summary>Panoya metin kopyalama (ör. Claude Code bağlantı komutu).</summary>
public interface IClipboardService
{
    void SetText(string text);
}

using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.Wpf;

public partial class App : Application
{
    static App()
    {
        // WPF binding'leri CurrentCulture'ı değil, FrameworkElement.Language'ı (varsayılan en-US) kullanır.
        // Bu yapılmazsa "1,5" girdisi 15 olarak okunur ve sayılar 1,234.50 biçiminde görünür (prompt.md bölüm 1).
        CultureInfo.DefaultThreadCurrentCulture = TrFormat.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = TrFormat.Culture;
        CultureInfo.CurrentCulture = TrFormat.Culture;
        CultureInfo.CurrentUICulture = TrFormat.Culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(TrFormat.Culture.IetfLanguageTag)));
    }
}

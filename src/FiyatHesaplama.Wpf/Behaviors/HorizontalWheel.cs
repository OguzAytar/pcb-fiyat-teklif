using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace FiyatHesaplama.Wpf.Behaviors;

/// <summary>
/// Yatay tekerlek: dokunmatik yüzeyde iki parmakla yana kaydırma ve tekerleği yana yatırma (WM_MOUSEHWHEEL).
/// WPF bu iletiyi hiç işlemez; sığmayan tablolar yalnızca Shift+tekerlekle ya da çubuğu sürükleyerek kayardı.
/// İleti pencereye ulaşmadan iş parçacığının ileti döngüsünde yakalanır: imlecin altındaki, yana kayabilen en içteki
/// kaydırma alanı kayar; o yönde kenara dayanmışsa dıştakine geçer (dikey tekerlekteki <see cref="DataGridPlus"/>
/// davranışıyla aynı). <see cref="Register"/> uygulama açılışında bir kez çağrılır; bütün pencereleri kapsar.
/// </summary>
public static class HorizontalWheel
{
    private const int WM_MOUSEHWHEEL = 0x020E;

    public static void Register() => ComponentDispatcher.ThreadPreprocessMessage += OnThreadMessage;

    private static void OnThreadMessage(ref MSG msg, ref bool handled)
    {
        if (handled || msg.message != WM_MOUSEHWHEEL) return;
        // HIWORD(wParam): pozitif = sağa. 120 = tekerleğin bir çentiği; dokunmatik yüzey sık ve küçük adımlar yollar,
        // bu yüzden adım piksel olarak uygulanır (Shift+tekerlekteki gibi 1 çentik = 120 px).
        var delta = unchecked((short)((msg.wParam.ToInt64() >> 16) & 0xFFFF));
        if (delta == 0 || Mouse.DirectlyOver is not DependencyObject over) return;
        handled = Scroll(over, delta);
    }

    private static bool Scroll(DependencyObject? node, double delta)
    {
        for (; node is not null; node = Parent(node))
        {
            // Metin kutusunun içindeki kaydırma alanı atlanır: tablo hücresindeki "Not" kutusu tabloyu kaydırmayı engellemesin.
            if (node is not ScrollViewer viewer || viewer.TemplatedParent is TextBoxBase) continue;
            var target = Math.Clamp(viewer.HorizontalOffset + delta, 0, viewer.ScrollableWidth);
            if (Math.Abs(target - viewer.HorizontalOffset) < 0.5) continue;   // bu yönde kayamıyor: dıştakine
            viewer.ScrollToHorizontalOffset(target);
            return true;
        }
        return false;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
}

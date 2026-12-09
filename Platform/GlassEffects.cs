using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace QuickFind.Platform;

/// <summary>
/// 玻璃质感：窗口用分层透明（AllowsTransparency），底板换成半透明 GlassBrush，
/// 桌面/下层窗口会透上来；加一层柔光渐变后看起来像磨砂玻璃。
/// 主题切换时重新取一次画刷即可。
/// </summary>
public static class GlassEffects
{
    /// <summary>给窗口应用当前主题的玻璃底板。返回是否用上了半透明底板。</summary>
    public static bool Apply(Window window, Border surface, bool dark, string brushKey = "GlassBrush")
    {
        var res = Application.Current?.Resources;
        var glass = res?[brushKey] as Brush;
        bool ok = glass != null;

        window.Background = Brushes.Transparent;
        if (surface != null)
        {
            surface.Background = ok ? glass : res?["BgBrush"] as Brush;
            surface.BorderBrush = res?["WindowBorderBrush"] as Brush;
        }
        return ok;
    }
}

using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QuickFind.Core;

namespace QuickFind.Platform;

/// <summary>托盘右键菜单：深色卡片式，替代系统白底菜单。</summary>
public partial class TrayMenuWindow : Window
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private readonly App _app;

    public TrayMenuWindow(App app)
    {
        InitializeComponent();
        _app = app;

        HeaderInfo.Text = _app.Searcher.Total > 0
            ? $"已索引 {_app.Searcher.Total:N0} 项"
            : "正在建立索引";
        StartupCheck.Visibility = _app.Settings.StartWithWindows
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateExplorerMenuState();
        HotkeyTag.Text = _app.Settings.Hotkey switch
        {
            "alt_space" => "Alt+Space",
            "both" => "双击 Ctrl / Alt+Space",
            "custom" => HotkeySpec.ShortDisplay(_app.Settings.CustomHotkey),
            _ => "双击 Ctrl"
        };
    }

    public void ShowAtCursor()
    {
        Opacity = 0;
        Show();
        UpdateLayout();

        var cursor = System.Windows.Forms.Cursor.Position;
        var hwnd = new WindowInteropHelper(this).Handle;
        double scale = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) / 96.0 : 1.0;
        if (scale <= 0) scale = 1.0;

        var wa = SystemParameters.WorkArea;
        double x = cursor.X / scale;
        double y = cursor.Y / scale;
        Left = Math.Clamp(x, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - ActualWidth - 6));
        Top = Math.Min(y, Math.Max(wa.Top + 4, wa.Bottom - ActualHeight - 6));

        Activate();

        // 显示后短暂保护，避免刚弹出就因失焦被关掉
        var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        guard.Tick += (_, __) =>
        {
            guard.Stop();
            Deactivated += OnDeactivated;
        };
        guard.Start();

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CardScale.ScaleX = 0.94;
        CardScale.ScaleY = 0.94;
        CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    private void OnDeactivated(object? sender, EventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void ShowSearch_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.ShowWindow();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.OpenSettings();
    }

    private void Rebuild_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _ = _app.RebuildIndexAsync();
    }

    private void DataDir_Click(object sender, RoutedEventArgs e)
    {
        Close();
        try { System.Diagnostics.Process.Start("explorer.exe", AppSettings.DataDir); } catch { }
    }

    private void UpdateExplorerMenuState()
    {
        bool installed = ExplorerContextMenu.IsInstalled;
        ExplorerMenuState.Text = installed ? "已安装" : "未安装";
        ExplorerMenuBadge.Background = (Brush)FindResource(
            installed ? "AccentSoftBrush" : "PillBgBrush");
        ExplorerMenuState.Foreground = (Brush)FindResource(
            installed ? "AccentTextBrush" : "MutedBrush");
    }

    private void ExplorerMenu_Click(object sender, RoutedEventArgs e)
    {
        bool installed = ExplorerContextMenu.IsInstalled;
        if (installed)
            ExplorerContextMenu.Uninstall();
        else
            ExplorerContextMenu.Install();

        UpdateExplorerMenuState();
        Close();
    }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        var on = !_app.Settings.StartWithWindows;
        _app.Settings.StartWithWindows = on;
        _app.Settings.Save();
        App.SetStartup(on, _app.Settings);
        Close();
    }

    private void Quit_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.Quit();
    }
}

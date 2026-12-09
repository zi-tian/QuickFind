using System.IO;
using System.Windows;
using QuickFind.Core;

namespace QuickFind.Platform;

/// <summary>托盘常驻：左键唤起搜索窗，右键弹出深色卡片菜单。</summary>
public sealed class TrayService : IDisposable
{
    private readonly App _app;
    private System.Windows.Forms.NotifyIcon? _icon;
    private System.Drawing.Icon? _iconImage;
    private TrayMenuWindow? _menu;

    public TrayService(App app) => _app = app;

    public void Install()
    {
        _iconImage = LoadIcon();

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = _iconImage ?? System.Drawing.SystemIcons.Application,
            Visible = true,
            Text = "QuickFind 快寻",
        };

        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Right)
                OnUi(ShowMenu);
            else if (e.Button == System.Windows.Forms.MouseButtons.Left)
                _app.Dispatcher.BeginInvoke(new Action(_app.ShowWindow));
        };
    }

    private void ShowMenu()
    {
        if (_menu != null)
        {
            _menu.Close();
            _menu = null;
        }

        _menu = new TrayMenuWindow(_app);
        _menu.Closed += (_, __) => _menu = null;
        _menu.ShowAtCursor();
    }

    private void OnUi(Action action) => _app.Dispatcher.BeginInvoke(action);

    private static System.Drawing.Icon? LoadIcon()
    {
        try
        {
            var sri = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (sri?.Stream is { } stream)
            {
                using (stream)
                using (var ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    ms.Position = 0;
                    return new System.Drawing.Icon(ms, new System.Drawing.Size(32, 32));
                }
            }
        }
        catch { }
        return null;
    }

    public void Dispose()
    {
        try { _menu?.Close(); } catch { }
        _menu = null;
        if (_icon != null) { _icon.Visible = false; _icon.Dispose(); _icon = null; }
    }
}

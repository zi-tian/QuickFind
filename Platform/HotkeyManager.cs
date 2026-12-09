using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using QuickFind.Core;

namespace QuickFind.Platform;

/// <summary>全局热键：Alt+Space / 双击 Ctrl / 自定义组合键。</summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0xB701;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_SPACE = 0x20;
    private const int VK_CONTROL = 0x11;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private HwndSource? _source;
    private DispatcherTimer? _timer;
    private bool _prevCtrl;
    private long _pressAt;
    private long _lastTap;
    private bool _hotkeyRegistered;

    public string Error { get; private set; } = "";
    public event Action? Triggered;

    public void Start(string mode, string custom = "")
    {
        var p = new HwndSourceParameters("QuickFindHotkeyWindow")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
            ParentWindow = new IntPtr(-3),    // HWND_MESSAGE
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);

        bool altSpace = mode is "alt_space" or "both";
        bool doubleCtrl = mode is "double_ctrl" or "both";

        if (altSpace)
        {
            _hotkeyRegistered = RegisterHotKey(_source.Handle, HotkeyId,
                HotkeySpec.ModAlt | MOD_NOREPEAT, VK_SPACE);
            if (!_hotkeyRegistered)
                Error = "Alt+Space 被其他程序占用，可用双击 Ctrl 唤起";
        }
        else if (mode == "custom")
        {
            if (!HotkeySpec.TryParse(custom, out var mods, out var vk))
            {
                Error = "自定义快捷键无效，请到设置里重新录制";
            }
            else
            {
                _hotkeyRegistered = RegisterHotKey(_source.Handle, HotkeyId,
                    mods | MOD_NOREPEAT, (uint)vk);
                if (!_hotkeyRegistered)
                    Error = $"{HotkeySpec.ShortDisplay(custom)} 被其他程序占用，换一个组合试试";
            }
        }

        if (doubleCtrl)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(15)
            };
            _timer.Tick += OnTick;
            _timer.Start();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam.ToInt32() == HotkeyId) // WM_HOTKEY
        {
            Triggered?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        bool down = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        long now = Environment.TickCount64;
        if (down && !_prevCtrl)
        {
            _pressAt = now;
        }
        else if (!down && _prevCtrl)
        {
            if (now - _pressAt < 280)
            {
                if (now - _lastTap < 600)
                {
                    _lastTap = 0;
                    Triggered?.Invoke();
                }
                else
                {
                    _lastTap = now;
                }
            }
        }
        _prevCtrl = down;
    }

    public void Dispose()
    {
        if (_timer != null) { _timer.Stop(); _timer.Tick -= OnTick; _timer = null; }
        if (_source != null)
        {
            if (_hotkeyRegistered) UnregisterHotKey(_source.Handle, HotkeyId);
            _source.Dispose();
            _source = null;
        }
    }
}

using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Threading;

namespace QuickFind.Platform;

/// <summary>
/// 资源管理器文件列表内直接键入：捕获第一个可打印字符，唤起 QuickFind 并把该字符带进搜索框。
/// 只在文件列表获得焦点时生效；地址栏、搜索框、重命名输入框和导航树都不拦截。
/// </summary>
public sealed class ExplorerInlineSearchService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const uint MAPVK_VK_TO_VSC = 0;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicode(uint vk, uint scan, byte[] state, StringBuilder buffer,
        int length, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public Rect CaretRect;
    }

    private LowLevelKeyboardProc? _proc;
    private IntPtr _hook;
    private long _lastOpenAt;
    private readonly Dispatcher _dispatcher;
    private readonly Action<char, IntPtr> _open;

    public ExplorerInlineSearchService(Dispatcher dispatcher, Action<char, IntPtr> open)
    {
        _dispatcher = dispatcher;
        _open = open;
    }

    public bool IsRunning => _hook != IntPtr.Zero;

    public bool Start()
    {
        Stop();
        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam.ToInt32() == WM_KEYDOWN &&
            Environment.TickCount64 - _lastOpenAt > 180)
        {
            try
            {
                if (!CtrlAltWinDown() && IsExplorerFileListFocused(out IntPtr explorer))
                {
                    int vk = Marshal.ReadInt32(lParam);
                    char ch = ToPrintable(vk, (uint)(Marshal.ReadInt32(lParam + 4) & 0xFF));
                    if (ch != '\0')
                    {
                        _lastOpenAt = Environment.TickCount64;
                        _dispatcher.BeginInvoke(new Action(() => _open(ch, explorer)));
                        return new IntPtr(1);
                    }
                }
            }
            catch { }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool CtrlAltWinDown()
        => Down(VK_CONTROL) || Down(VK_MENU) || Down(VK_LWIN) || Down(VK_RWIN);

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static char ToPrintable(int vk, uint scan)
    {
        var state = new byte[256];
        if (!GetKeyboardState(state)) return '\0';
        if (scan == 0) scan = MapVirtualKey((uint)vk, MAPVK_VK_TO_VSC);
        var buffer = new StringBuilder(8);
        int count = ToUnicode((uint)vk, scan, state, buffer, buffer.Capacity, 0);
        if (count != 1 || buffer.Length == 0) return '\0';
        char ch = buffer[0];
        return char.IsControl(ch) || char.IsWhiteSpace(ch) ? '\0' : ch;
    }

    /// <summary>确认前台是 Explorer，且键盘焦点在文件列表而不是地址栏 / 搜索框 / 导航树。</summary>
    private static bool IsExplorerFileListFocused(out IntPtr explorer)
    {
        explorer = GetForegroundWindow();
        if (!ExplorerFolders.IsExplorer(explorer)) return false;

        uint threadId = GetWindowThreadProcessId(explorer, out _);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(threadId, ref info) || info.Focus == IntPtr.Zero) return false;

        var cls = new StringBuilder(64);
        GetClassName(info.Focus, cls, cls.Capacity);
        if (!IsFileViewClass(cls.ToString())) return false;

        // 同一套 DirectUI 也承载地址栏和重命名编辑框；用 UI Automation 再确认焦点不在输入控件里。
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null) return true;
            var type = focused.Current.ControlType;
            if (type == ControlType.Edit || type == ControlType.ComboBox || type == ControlType.Document)
                return false;
        }
        catch { }
        return true;
    }

    private static bool IsFileViewClass(string name)
        => name is "UIItemsView" or "DirectUIHWND" or "SysListView32" or "DUIViewWndClassName";

    public void Stop()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        _proc = null;
    }

    public void Dispose() => Stop();
}

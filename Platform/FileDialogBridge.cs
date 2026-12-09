using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using QuickFind.Core;

namespace QuickFind.Platform;

/// <summary>文件对话框辅助：识别“打开/保存/选择文件夹”对话框，找到文件名输入框并填值。</summary>
public static class FileDialogBridge
{
    private const int WM_SETTEXT = 0x000C;
    private const int WM_USER = 0x0400;
    private const int CDM_GETFOLDERPATH = WM_USER + 102;

    [DllImport("user32.dll")] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr h, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageBuf(IntPtr h, int msg, IntPtr w, StringBuilder l);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool fAttach);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, int flags, int extra);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(
        IntPtr hwnd, int attr, out RECT value, int size);

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    public static bool Alive(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd);

    public static IntPtr Foreground => GetForegroundWindow();

    public static (int Left, int Top, int Right, int Bottom) Rect(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var r);
        return (r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>可见窗体边界（不含 Win11 外框投影）；失败时退回 GetWindowRect。</summary>
    public static (int Left, int Top, int Right, int Bottom) VisibleRect(IntPtr hwnd)
    {
        try
        {
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r,
                    Marshal.SizeOf<RECT>()) == 0)
                return (r.Left, r.Top, r.Right, r.Bottom);
        }
        catch { }
        return Rect(hwnd);
    }

    /// <summary>读取文件对话框当前打开的文件夹；失败时返回 null。</summary>
    public static string? FolderPath(IntPtr dialog)
    {
        if (!Alive(dialog)) return null;
        try
        {
            var sb = new StringBuilder(1024);
            IntPtr n = SendMessageBuf(dialog, CDM_GETFOLDERPATH, (IntPtr)sb.Capacity, sb);
            if (n.ToInt64() > 0 && sb.Length > 0) return sb.ToString();
        }
        catch { }

        // 新版资源管理器式对话框不响应 CDM_GETFOLDERPATH，从地址栏工具栏取路径
        string? found = null;
        try
        {
            EnumChildWindows(dialog, (h, _) =>
            {
                var cls = new StringBuilder(64);
                GetClassName(h, cls, cls.Capacity);
                if (!cls.ToString().Equals("ToolbarWindow32", StringComparison.OrdinalIgnoreCase))
                    return true;

                var text = new StringBuilder(1024);
                GetWindowText(h, text, text.Capacity);
                var path = ParseAddressBarText(text.ToString());
                if (path == null) return true;
                found = path;
                return false;
            }, IntPtr.Zero);
        }
        catch { }
        return found;
    }

    private static string? ParseAddressBarText(string text)
    {
        string s = text.Trim();
        int colon = s.IndexOf(':');
        if (colon >= 0)
        {
            string tail = s[(colon + 1)..].Trim();
            if (IsAbsolutePath(tail)) return tail;
        }
        return IsAbsolutePath(s) ? s : null;
    }

    private static bool IsAbsolutePath(string s)
        => (s.Length >= 3 && char.IsLetter(s[0]) && s[1] == ':' && (s[2] == '\\' || s[2] == '/'))
           || s.StartsWith("\\\\", StringComparison.Ordinal);

    /// <summary>是否是文件选择类对话框（标题 + 存在可编辑输入框）。</summary>
    public static bool IsFileDialog(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var cls = new StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        if (!cls.ToString().Equals("#32770", StringComparison.OrdinalIgnoreCase)) return false;

        var title = new StringBuilder(256);
        GetWindowText(hwnd, title, title.Capacity);
        string t = title.ToString();
        bool titled = t.StartsWith("打开") || t.StartsWith("保存") || t.StartsWith("另存为")
            || t.StartsWith("选择文件夹") || t.StartsWith("浏览")
            || t.StartsWith("Open", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Save", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Select Folder", StringComparison.OrdinalIgnoreCase);
        if (!titled) return false;

        return FindFileNameEdit(hwnd) != IntPtr.Zero;
    }

    /// <summary>找最靠下的可见编辑框，通常就是“文件名”输入框。</summary>
    public static IntPtr FindFileNameEdit(IntPtr dialog)
    {
        IntPtr best = IntPtr.Zero;
        int bestTop = int.MinValue, bestWidth = 0;

        EnumChildWindows(dialog, (h, _) =>
        {
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            if (!cls.ToString().Equals("Edit", StringComparison.OrdinalIgnoreCase)) return true;
            if (!IsWindowVisible(h)) return true;
            if (!GetWindowRect(h, out var r)) return true;

            int w = r.Right - r.Left;
            if (w < 120) return true;

            if (r.Top > bestTop || (r.Top == bestTop && w > bestWidth))
            {
                best = h;
                bestTop = r.Top;
                bestWidth = w;
            }
            return true;
        }, IntPtr.Zero);

        return best;
    }

    /// <summary>把路径写入文件名框并回车确认，让对话框直接打开/选中该项。</summary>
    public static bool Commit(IntPtr dialog, string path)
    {
        if (!Alive(dialog)) return false;
        IntPtr edit = FindFileNameEdit(dialog);
        if (edit == IntPtr.Zero) return false;

        SendMessage(edit, WM_SETTEXT, IntPtr.Zero, path);

        // 切到对话框所在线程的输入队列，把焦点真正放到文件名框，避免 Enter 触发默认“打开”按钮。
        uint dialogThread = GetWindowThreadProcessId(dialog, out _);
        uint myThread = GetCurrentThreadId();
        bool attached = false;
        try
        {
            attached = dialogThread != 0 && dialogThread != myThread &&
                       AttachThreadInput(myThread, dialogThread, true);
            SetForegroundWindow(dialog);
            SetFocus(edit);
        }
        finally
        {
            if (attached) AttachThreadInput(myThread, dialogThread, false);
        }

        Thread.Sleep(50);
        keybd_event(0x0D, 0, 0, 0);
        keybd_event(0x0D, 0, 2, 0);
        return true;
    }
}

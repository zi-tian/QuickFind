using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Threading;
using QuickFind.Core;

namespace QuickFind.Platform;

/// <summary>
/// 资源管理器地址栏直接输入：只在 Explorer 地址栏按 Enter 时读取文本，
/// 识别到自定义命令或网页搜索就拦截并执行；普通路径和文件夹名原样交给 Explorer。
/// </summary>
public sealed class ExplorerDirectCommandService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int VK_RETURN = 0x0D;
    private const int VK_ESCAPE = 0x1B;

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
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    private LowLevelKeyboardProc? _proc;
    private IntPtr _hook;
    private long _suppressUntil;
    private readonly Dispatcher _dispatcher;
    private readonly Func<string, SearchCommand?> _resolve;
    private readonly Action<SearchCommand> _execute;

    public ExplorerDirectCommandService(Dispatcher dispatcher,
        Func<string, SearchCommand?> resolve, Action<SearchCommand> execute)
    {
        _dispatcher = dispatcher;
        _resolve = resolve;
        _execute = execute;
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
            Marshal.ReadInt32(lParam) == VK_RETURN &&
            Environment.TickCount64 >= _suppressUntil)
        {
            try
            {
                if (ExplorerFolders.IsExplorer(GetForegroundWindow()))
                {
                    string? text = ReadAddressBarText();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var command = _resolve(text.Trim());
                        if (command is not null)
                        {
                            _suppressUntil = Environment.TickCount64 + 700;
                            _dispatcher.BeginInvoke(new Action(() =>
                            {
                                CancelAddressBarEdit();
                                _execute(command);
                            }));
                            return new IntPtr(1);
                        }
                    }
                }
            }
            catch { }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>读取当前焦点控件；只接受 Explorer 地址栏，避免误伤重命名、搜索框等输入。</summary>
    private static string? ReadAddressBarText()
    {
        var focused = AutomationElement.FocusedElement;
        if (focused is null) return null;
        string name = focused.Current.Name ?? "";
        if (!IsAddressBarName(name)) return null;
        if (!focused.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern)) return null;
        return ((ValuePattern)pattern).Current.Value;
    }

    private static bool IsAddressBarName(string name)
        => name.Contains("地址栏", StringComparison.OrdinalIgnoreCase)
           || name.Contains("address bar", StringComparison.OrdinalIgnoreCase)
           || name.Contains("adressleiste", StringComparison.OrdinalIgnoreCase)
           || name.Contains("barre d'adresse", StringComparison.OrdinalIgnoreCase);

    /// <summary>退出地址栏编辑，恢复当前文件夹路径，避免命令文本留在地址栏。</summary>
    public static void CancelAddressBarEdit()
    {
        keybd_event(VK_ESCAPE, 0, 0, UIntPtr.Zero);
        keybd_event(VK_ESCAPE, 0, 2, UIntPtr.Zero);
    }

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

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using QuickFind.Core;

namespace QuickFind.Platform;

/// <summary>按命令注册全局热键；作用范围在触发时判断。</summary>
public sealed class CommandHotkeyService : IDisposable
{
    private const int BaseId = 0xB800;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

    private HwndSource? _source;
    private readonly Dictionary<int, CommandDefinition> _commands = new();
    private readonly List<int> _registered = new();

    public string Error { get; private set; } = "";
    public event Action<CommandDefinition>? Triggered;

    public void Start(IEnumerable<CommandDefinition> commands)
    {
        Stop();
        var p = new HwndSourceParameters("QuickFindCommandHotkeyWindow")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = 0x00000080,
            ParentWindow = new IntPtr(-3),
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);

        int id = BaseId;
        var errors = new List<string>();
        foreach (var command in commands)
        {
            if (!command.Enabled || string.IsNullOrWhiteSpace(command.Hotkey)) continue;
            if (id > 0xBFFF) break;
            if (!HotkeySpec.TryParse(command.Hotkey, out uint mods, out int vk))
            {
                errors.Add($"{command.Keyword} 的热键格式无效");
                continue;
            }
            int current = id++;
            if (!RegisterHotKey(_source.Handle, current, mods | MOD_NOREPEAT, (uint)vk))
            {
                errors.Add($"{command.Keyword} 的热键 {HotkeySpec.ShortDisplay(command.Hotkey)} 被占用");
                continue;
            }
            _commands[current] = command;
            _registered.Add(current);
        }
        Error = string.Join("；", errors);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && _commands.TryGetValue(wParam.ToInt32(), out var command))
        {
            handled = true;
            if (IsScopeActive(command.HotkeyScope))
            {
                try { Triggered?.Invoke(command); }
                catch { }
            }
        }
        return IntPtr.Zero;
    }

    private static bool IsScopeActive(string scope)
    {
        if (scope is not ("explorer" or "quickfind")) return true;

        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        GetWindowThreadProcessId(foreground, out uint pid);
        if (scope == "quickfind") return pid == (uint)Environment.ProcessId;

        try
        {
            string process = Process.GetProcessById((int)pid).ProcessName;
            if (!process.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return false;
            var sb = new System.Text.StringBuilder(128);
            GetClassName(foreground, sb, sb.Capacity);
            string cls = sb.ToString();
            return cls is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW";
        }
        catch
        {
            return false;
        }
    }

    public void Stop()
    {
        if (_source != null)
        {
            foreach (int id in _registered) UnregisterHotKey(_source.Handle, id);
            _source.Dispose();
            _source = null;
        }
        _registered.Clear();
        _commands.Clear();
        Error = "";
    }

    public void Dispose() => Stop();
}

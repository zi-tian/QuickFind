using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace QuickFind.Platform;

/// <summary>监听某个外部窗口的移动/缩放和销毁，实时回调搜索浮层。</summary>
public static class WindowFollowHook
{
    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int OBJID_WINDOW = 0;
    private const int CHILDID_SELF = 0;

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod,
        WinEventProc proc, uint pid, uint tid, uint flags);

    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    // 必须保持引用，否则委托被回收后回调会指向野指针
    private static WinEventProc? _moveProc;
    private static IntPtr _moveHook;
    private static WinEventProc? _destroyProc;
    private static IntPtr _destroyHook;
    private static IntPtr _target;
    private static Action? _onMove;
    private static Action? _onDestroyed;
    private static bool _moveQueued;
    private static bool _destroyQueued;

    public static void Install(IntPtr target, Action onMove, Action? onDestroyed = null)
    {
        Uninstall();
        if (target == IntPtr.Zero) return;

        _target = target;
        _onMove = onMove;
        _onDestroyed = onDestroyed;
        _moveProc = OnMoveEvent;

        GetWindowThreadProcessId(target, out uint pid);
        _moveHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _moveProc, pid, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        if (onDestroyed != null)
        {
            _destroyProc = OnDestroyEvent;
            _destroyHook = SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_DESTROY,
                IntPtr.Zero, _destroyProc, pid, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        }
    }

    public static void Uninstall()
    {
        if (_moveHook != IntPtr.Zero)
        {
            try { UnhookWinEvent(_moveHook); } catch { }
        }
        if (_destroyHook != IntPtr.Zero)
        {
            try { UnhookWinEvent(_destroyHook); } catch { }
        }
        _moveHook = IntPtr.Zero;
        _moveProc = null;
        _onMove = null;
        _moveQueued = false;
        _destroyHook = IntPtr.Zero;
        _destroyProc = null;
        _onDestroyed = null;
        _destroyQueued = false;
        _target = IntPtr.Zero;
    }

    private static void OnMoveEvent(IntPtr hook, uint ev, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd != _target || idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return;
        var cb = _onMove;
        var app = Application.Current;
        if (cb == null || app == null || _moveQueued) return;

        // 拖动时事件很密集，合并成每帧一次；用 Send 优先级，避免被鼠标输入队列拖到下一帧才跟随
        _moveQueued = true;
        app.Dispatcher.BeginInvoke(new Action(() =>
        {
            _moveQueued = false;
            try { cb(); } catch { /* 窗口正在关闭/销毁时忽略 */ }
        }), DispatcherPriority.Send);
    }

    private static void OnDestroyEvent(IntPtr hook, uint ev, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd != _target || idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return;
        var cb = _onDestroyed;
        var app = Application.Current;
        if (cb == null || app == null || _destroyQueued) return;

        // 对话框销毁时，owned 搜索浮层会被系统一起销毁；这里负责在轮询之前尽早收尾。
        _destroyQueued = true;
        app.Dispatcher.BeginInvoke(new Action(() =>
        {
            _destroyQueued = false;
            try { cb(); } catch { }
        }), DispatcherPriority.Send);
    }
}

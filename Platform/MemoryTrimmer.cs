using System.Runtime.InteropServices;

namespace QuickFind.Platform;

/// <summary>
/// 空闲内存回收：窗口隐藏且一段时间没有搜索时，做一次非压缩 GC 并回收工作集。
/// 索引本身常驻，只把可回收的页交给系统，避免下次搜索冷启动。
/// </summary>
public sealed class MemoryTrimmer : IDisposable
{
    private const int IdleMs = 45_000;
    private const int CheckMs = 10_000;

    private readonly Func<bool> _canTrim;
    private readonly Timer _timer;
    private long _lastActivity = Environment.TickCount64;

    public MemoryTrimmer(Func<bool> canTrim)
    {
        _canTrim = canTrim;
        _timer = new Timer(_ => Tick(), null, CheckMs, CheckMs);
    }

    public void Touch() => Interlocked.Exchange(ref _lastActivity, Environment.TickCount64);

    private void Tick()
    {
        try
        {
            long idle = Environment.TickCount64 - Interlocked.Read(ref _lastActivity);
            if (idle < IdleMs || !_canTrim()) return;

            long before = Environment.WorkingSet;
            TrimWorkingSet();
            long after = Environment.WorkingSet;
            if (before - after > 8L * 1048576)
                App.LogDiag($"MEM idle trim ws={before / 1048576}->{after / 1048576}MB");
            Touch();
        }
        catch { }
    }

    /// <summary>立即回收一次工作集，供空闲计时器和冷启动基准复用。</summary>
    public static void TrimWorkingSet()
    {
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);
        try
        {
            EmptyWorkingSet(GetCurrentProcess());
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    public void Dispose() => _timer.Dispose();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);
}

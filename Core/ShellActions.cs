using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickFind.Core;

/// <summary>通过 Shell 图标缓存获取文件/扩展名图标（带缓存）。</summary>
public static class IconProvider
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint fileAttributes,
        ref SHFILEINFO info, uint cbInfo, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_LARGEICON = 0x0;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint SHGFI_TYPENAME = 0x400;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;

    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static ImageSource Get(string path, string ext, bool isDir)
    {
        string key = isDir ? "dir" :
            (ext is ".exe" or ".lnk" or ".ico" or ".msi" ? "f:" + path : "e:" + ext);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        var img = Load(path, ext, isDir);
        lock (Gate)
        {
            Cache[key] = img;
        }
        return img;
    }

    /// <summary>应用启动索引的图标：优先快捷方式/目标 exe，UWP 走 Shell 图标工厂。</summary>
    public static ImageSource GetApp(string shortcutPath, string target, bool isUwp)
    {
        // 普通应用优先用目标 exe 的图标，避免快捷方式图标上的小箭头；
        // UWP 的 Target 是 AUMID，不能当文件路径用，优先走 Shell 图标工厂。
        if (!isUwp && !string.IsNullOrWhiteSpace(target) && File.Exists(target))
            return Get(target, Path.GetExtension(target).ToLowerInvariant(), false);
        if (isUwp)
        {
            var shellImage = TryShellImage("shell:AppsFolder\\" + target);
            if (shellImage != null) return shellImage;
        }
        if (!string.IsNullOrWhiteSpace(shortcutPath) && File.Exists(shortcutPath))
            return Get(shortcutPath, ".lnk", false);

        string key = "app:" + target;
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }
        var img = isUwp ? TryShellImage("shell:AppsFolder\\" + target) : null;
        img ??= AppFallback();
        lock (Gate)
        {
            Cache[key] = img;
        }
        return img;
    }

    // -------------------------------------------------- UWP / Shell 命名空间图标
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
        public NativeSize(int w, int h) { Width = w; Height = h; }
    }

    [Flags]
    private enum SIIGBF
    {
        ResizeToFit = 0x00,
        BiggerSizeOk = 0x01,
        MemoryOnly = 0x02,
        IconOnly = 0x04,
        ThumbnailOnly = 0x08,
        InCacheOnly = 0x10,
        CropToSquare = 0x20,
        WideThumbnails = 0x40,
        IconBackground = 0x80,
        ScaleUp = 0x100
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, SIIGBF flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path, IntPtr bindCtx, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private static ImageSource? TryShellImage(string parsingName)
    {
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var factory);
            int hr = factory.GetImage(new NativeSize(64, 64),
                SIIGBF.IconOnly | SIIGBF.BiggerSizeOk | SIIGBF.ScaleUp, out var hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero,
                    Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DeleteObject(hbm); }
        }
        catch { return null; }
    }

    private static ImageSource AppFallback()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromRgb(0xE8, 0xF1, 0xFB)), null,
                new Rect(0, 0, 32, 32), 7, 7);
            var brush = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));
            dc.DrawRoundedRectangle(brush, null, new Rect(8, 8, 7, 7), 1.5, 1.5);
            dc.DrawRoundedRectangle(brush, null, new Rect(17, 8, 7, 7), 1.5, 1.5);
            dc.DrawRoundedRectangle(brush, null, new Rect(8, 17, 7, 7), 1.5, 1.5);
            dc.DrawRoundedRectangle(brush, null, new Rect(17, 17, 7, 7), 1.5, 1.5);
        }
        var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static ImageSource Load(string path, string ext, bool isDir)
    {
        var info = new SHFILEINFO();
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;
        string target;
        uint attrs;
        if (isDir)
        {
            target = path;
            attrs = FILE_ATTRIBUTE_DIRECTORY;
            flags |= SHGFI_USEFILEATTRIBUTES;
        }
        else if (ext is ".exe" or ".lnk" or ".ico")
        {
            target = path;
            attrs = FILE_ATTRIBUTE_NORMAL;
        }
        else
        {
            target = "placeholder" + (ext.Length > 0 ? ext : ".dat");
            attrs = FILE_ATTRIBUTE_NORMAL;
            flags |= SHGFI_USEFILEATTRIBUTES;
        }

        try
        {
            SHGetFileInfo(target, attrs, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
            if (info.hIcon != IntPtr.Zero)
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                DestroyIcon(info.hIcon);
                return src;
            }
        }
        catch { }

        return Fallback(isDir);
    }

    /// <summary>获取 Shell 显示的文件类型描述，如“PDF 文档”。</summary>
    public static string GetTypeName(string path, string ext, bool isDir)
    {
        if (isDir) return "文件夹";
        try
        {
            var info = new SHFILEINFO();
            string target = "placeholder" + (ext.Length > 0 ? ext : ".dat");
            SHGetFileInfo(target, FILE_ATTRIBUTE_NORMAL, ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES);
            if (!string.IsNullOrWhiteSpace(info.szTypeName)) return info.szTypeName;
        }
        catch { }
        return ext.TrimStart('.').ToUpperInvariant() + " 文件";
    }

    private static string _themeIconKey = "";
    private static ImageSource? _calcIcon;
    private static ImageSource? _webIcon;
    private static ImageSource? _commandIcon;

    /// <summary>计算器结果图标。</summary>
    public static ImageSource CalcIcon()
    {
        EnsureThemeIcons();
        return _calcIcon!;
    }

    /// <summary>网页命令结果图标。</summary>
    public static ImageSource WebIcon()
    {
        EnsureThemeIcons();
        return _webIcon!;
    }

    /// <summary>内置命令结果图标。</summary>
    public static ImageSource CommandIcon()
    {
        EnsureThemeIcons();
        return _commandIcon!;
    }

    public static void InvalidateThemeIcons() => _themeIconKey = "";

    private static void EnsureThemeIcons()
    {
        if (_themeIconKey == IconTheme.Current && _calcIcon != null &&
            _webIcon != null && _commandIcon != null)
            return;
        _calcIcon = BuildCalcIcon();
        _webIcon = BuildWebIcon();
        _commandIcon = BuildCommandIcon();
        _themeIconKey = IconTheme.Current;
    }

    private static void DrawGlyph(DrawingContext dc, string key, Brush brush, double size = 18)
    {
        var geometry = IconTheme.Resolve(key);
        if (geometry is null || geometry.Bounds.IsEmpty) return;
        var bounds = geometry.Bounds;
        double scale = size / Math.Max(bounds.Width, bounds.Height);
        dc.PushTransform(new TranslateTransform(16, 16));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.PushTransform(new TranslateTransform(-(bounds.X + bounds.Width / 2),
            -(bounds.Y + bounds.Height / 2)));
        dc.DrawGeometry(brush, null, geometry);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static ImageSource BuildCalcIcon()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x3D)), null,
                new Rect(0, 0, 32, 32), 5, 5);
            DrawGlyph(dc, "IconCalc", new SolidColorBrush(Color.FromRgb(0xB3, 0x8C, 0xFF)));
        }
        var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static ImageSource BuildWebIcon()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromRgb(0x2F, 0x6B, 0xED)), null,
                new Rect(0, 0, 32, 32), 7, 7);
            DrawGlyph(dc, "QueryIconWebGeometry", Brushes.White);
        }
        var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static ImageSource BuildCommandIcon()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromRgb(0x24, 0x2D, 0x3A)), null,
                new Rect(0, 0, 32, 32), 7, 7);
            DrawGlyph(dc, "QueryIconCommandGeometry",
                new SolidColorBrush(Color.FromRgb(0xA8, 0xD8, 0xFF)));
        }
        var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static ImageSource Fallback(bool isDir)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(isDir ? Color.FromRgb(0x2B, 0x21, 0x18) : Color.FromRgb(0x23, 0x26, 0x2C)),
                null, new Rect(0, 0, 32, 32), 5, 5);
            dc.DrawText(new FormattedText(isDir ? "D" : "F",
                System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 15,
                new SolidColorBrush(isDir ? Color.FromRgb(0xE8, 0xA5, 0x5C) : Color.FromRgb(0x9A, 0xA1, 0xAD)),
                1.0), new Point(12, 7));
        }
        var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>Shell 动作：打开 / 定位 / 提权运行 / 复制路径。</summary>
public static class ShellActions
{
    private static readonly object VerbCacheLock = new();
    private static readonly Dictionary<string, (long At, List<string> Verbs)> VerbCache =
        new(StringComparer.OrdinalIgnoreCase);
    private const long VerbCacheMs = 20_000;

    // 某些网盘/同步软件的 Shell 扩展会让 Verbs() 永久卡住。
    // 记下这些路径，短时间内不再重试，直接走兜底菜单。
    private static readonly object SlowPathLock = new();
    private static readonly Dictionary<string, long> SlowPaths =
        new(StringComparer.OrdinalIgnoreCase);
    private const long SlowPathCacheMs = 5 * 60_000;

    public static void Open(string path)
    {
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    public static void OpenAsAdmin(string path)
    {
        Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            Verb = "runas"
        });
    }

    public static void Reveal(string path)
    {
        if (Directory.Exists(path))
            Process.Start("explorer.exe", $"\"{path}\"");
        else
            Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    public static void CopyText(string text)
    {
        Clipboard.SetText(text);
    }

    /// <summary>打开 Windows 文件/文件夹属性面板。</summary>
    public static void ShowProperties(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Verb = "properties"
            });
        }
        catch { }
    }

    /// <summary>打开“打开方式”选择器。</summary>
    public static void OpenWith(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "rundll32.exe",
                Arguments = $"shell32.dll,OpenAs_RunDLL \"{path}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    /// <summary>在新资源管理器窗口中打开文件夹。</summary>
    public static void OpenInNewWindow(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/n,\"{path}\"")
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    /// <summary>在文件/文件夹旁边创建 .lnk 快捷方式。</summary>
    public static bool CreateShortcut(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? "";
            string name = Path.GetFileName(full.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (dir.Length == 0 || name.Length == 0) return false;

            string link = Path.Combine(dir, name + " - 快捷方式.lnk");
            Type? type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return false;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = full;
            shortcut.WorkingDirectory = dir;
            shortcut.Save();
            return true;
        }
        catch { return false; }
    }

    /// <summary>在 Windows Terminal 中打开目录；未安装时退回 PowerShell。</summary>
    public static void OpenTerminal(string path)
    {
        string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? "";
        if (dir.Length == 0) return;
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{dir}\"")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            string escaped = dir.Replace("'", "''");
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoExit -Command \"Set-Location -LiteralPath '{escaped}'\"")
            {
                UseShellExecute = true
            });
        }
    }

    /// <summary>打开 cmd 或 Windows PowerShell，并在指定目录启动。</summary>
    public static bool OpenShell(string kind, string workingDirectory, bool asAdmin = false)
    {
        string dir = Directory.Exists(workingDirectory)
            ? workingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Directory.Exists(dir)) dir = Environment.CurrentDirectory;

        try
        {
            string exe = kind.Equals("psh", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")
                : Path.Combine(Environment.SystemDirectory, "cmd.exe");
            if (!File.Exists(exe))
                exe = kind.Equals("psh", StringComparison.OrdinalIgnoreCase) ? "powershell.exe" : "cmd.exe";

            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = dir,
                UseShellExecute = true
            };
            if (asAdmin) psi.Verb = "runas";
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>立即关机或重启；调用方必须先做二次确认。</summary>
    public static bool ShutdownOrRestart(bool shutdown)
    {
        try
        {
            Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
                shutdown ? "/s /t 0" : "/r /t 0")
            {
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>打开 Listary 风格的系统内置入口；固定参数，不接受任意命令。</summary>
    public static bool OpenBuiltinAction(string action)
    {
        try
        {
            return action switch
            {
                "connections" => OpenControlPanel("netconnections"),
                "uninstall" => OpenControlPanel("appwiz.cpl"),
                "hosts" => OpenHosts(),
                _ => false
            };
        }
        catch
        {
            return false;
        }
    }

    private static bool OpenControlPanel(string page)
    {
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "control.exe"), page)
        {
            UseShellExecute = true
        });
        return true;
    }

    private static bool OpenHosts()
    {
        string hosts = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "drivers", "etc", "hosts");
        if (!File.Exists(hosts)) return false;

        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{hosts}\"")
        {
            UseShellExecute = true,
            Verb = "runas"
        });
        return true;
    }

    /// <summary>在指定目录新建子文件夹；名称只允许单层文件名。</summary>
    public static (bool Ok, string Message, string Path) CreateFolder(string parent, string name)
    {
        if (!TryChildPath(parent, name, out string path, out string error))
            return (false, error, "");

        try
        {
            if (Directory.Exists(path))
                return (true, "文件夹已存在", path);
            if (File.Exists(path))
                return (false, "同名文件已存在", path);

            Directory.CreateDirectory(path);
            return (true, "已新建文件夹", path);
        }
        catch (Exception ex)
        {
            return (false, "新建文件夹失败：" + ex.Message, "");
        }
    }

    /// <summary>在指定目录新建空文件；已存在时只更新时间戳。</summary>
    public static (bool Ok, string Message, string Path) CreateFile(string parent, string name)
    {
        if (!TryChildPath(parent, name, out string path, out string error))
            return (false, error, "");

        try
        {
            if (Directory.Exists(path))
                return (false, "同名文件夹已存在", path);
            if (File.Exists(path))
            {
                File.SetLastWriteTime(path, DateTime.Now);
                return (true, "文件已存在，已更新时间戳", path);
            }

            using (File.Create(path)) { }
            return (true, "已新建空文件", path);
        }
        catch (Exception ex)
        {
            return (false, "新建文件失败：" + ex.Message, "");
        }
    }

    private static bool TryChildPath(string parent, string name, out string path, out string error)
    {
        path = "";
        error = "";
        if (!Directory.Exists(parent))
        {
            error = "当前文件夹不存在";
            return false;
        }

        string trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0)
        {
            error = "名称不能为空";
            return false;
        }
        if (trimmed is "." or "..")
        {
            error = "名称不能是 . 或 ..";
            return false;
        }
        if (Path.IsPathRooted(trimmed) || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "名称不能包含路径分隔符或非法字符";
            return false;
        }
        if (trimmed.EndsWith(' ') || trimmed.EndsWith('.'))
        {
            error = "名称不能以空格或点结尾";
            return false;
        }

        string parentFull = Path.GetFullPath(parent)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(parent, trimmed));
        if (!candidate.StartsWith(parentFull, StringComparison.OrdinalIgnoreCase))
        {
            error = "不能创建到当前文件夹之外";
            return false;
        }

        path = candidate;
        return true;
    }

    // -------------------------------------------------- Windows 上下文菜单 / VS Code

    private static readonly Lazy<string?> VsCodeExecutable = new(FindVsCode,
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>检测本机 VS Code；找不到时返回 null，不显示相关菜单。</summary>
    public static string? VsCodePath => VsCodeExecutable.Value;

    /// <summary>用 VS Code 打开文件或文件夹。</summary>
    public static bool OpenInVsCode(string path)
    {
        string? exe = VsCodePath;
        if (string.IsNullOrWhiteSpace(exe) || string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe, $"\"{path}\"")
            {
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 读取 Windows Shell 给这个文件/文件夹提供的全部动词。
    /// 只读取名称；真正执行时重新打开 Shell 对象，避免长期持有 COM 引用。
    /// </summary>
    public static List<string> GetShellVerbs(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new List<string>();

        long now = Environment.TickCount64;
        lock (VerbCacheLock)
        {
            if (VerbCache.TryGetValue(path, out var cached) && now - cached.At < VerbCacheMs)
                return new List<string>(cached.Verbs);
        }

        var names = ReadShellVerbs(path);
        lock (VerbCacheLock)
        {
            if (VerbCache.Count > 128)
            {
                foreach (string key in VerbCache
                             .Where(pair => now - pair.Value.At >= VerbCacheMs)
                             .Select(pair => pair.Key)
                             .ToList())
                    VerbCache.Remove(key);
            }
            VerbCache[path] = (now, names);
        }
        return names;
    }

    /// <summary>
    /// 在 STA 线程读取 Shell 动词。超过 timeoutMs 未返回就放弃，
    /// 不让单个第三方 Shell 扩展把右键菜单永久卡在“正在读取”。
    /// </summary>
    public static async Task<List<string>> GetShellVerbsAsync(string path, int timeoutMs = 2200)
    {
        if (string.IsNullOrWhiteSpace(path)) return new List<string>();

        lock (SlowPathLock)
        {
            if (SlowPaths.TryGetValue(path, out long at) &&
                Environment.TickCount64 - at < SlowPathCacheMs)
                return new List<string>();
        }

        var tcs = new TaskCompletionSource<List<string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { tcs.TrySetResult(GetShellVerbs(path)); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        })
        {
            IsBackground = true,
            Name = "QuickFind.ShellVerbs"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Task completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs)).ConfigureAwait(true);
        if (completed != tcs.Task)
        {
            lock (SlowPathLock) SlowPaths[path] = Environment.TickCount64;
            return new List<string>();
        }

        try { return await tcs.Task.ConfigureAwait(true); }
        catch
        {
            lock (SlowPathLock) SlowPaths[path] = Environment.TickCount64;
            return new List<string>();
        }
    }

    private static List<string> ReadShellVerbs(string path)
    {
        var names = new List<string>();
        object? shellObj = null;
        object? folderObj = null;
        object? itemObj = null;
        object? verbsObj = null;
        try
        {
            if (!TryCreateShellItem(path, out shellObj, out folderObj, out itemObj)) return names;
            dynamic item = itemObj!;
            verbsObj = item.Verbs();
            if (verbsObj is null) return names;
            dynamic verbs = verbsObj;
            int count = Convert.ToInt32(verbs.Count);
            for (int i = 0; i < count; i++)
            {
                object? verbObj = null;
                try
                {
                    dynamic verb = verbs.Item(i);
                    verbObj = (object)verb;
                    string name = CleanVerbName((string?)verb.Name);
                    if (name.Length > 0 && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                        names.Add(name);
                }
                catch { }
                finally { ReleaseCom(verbObj); }
            }
        }
        catch { }
        finally
        {
            ReleaseCom(verbsObj);
            ReleaseCom(itemObj);
            ReleaseCom(folderObj);
            ReleaseCom(shellObj);
        }
        return names;
    }

    /// <summary>执行 Windows Shell 菜单里的指定动词。</summary>
    public static bool InvokeShellVerb(string path, string verbName)
    {
        if (string.IsNullOrWhiteSpace(verbName)) return false;
        // “复制文件地址”由部分 Shell 扩展实现，DoIt() 会返回 E_FAIL；直接写剪贴板更稳。
        if (verbName is "复制文件地址" or "复制文件地址(&A)")
        {
            try
            {
                System.Windows.Clipboard.SetText(path);
                return true;
            }
            catch { return false; }
        }
        object? shellObj = null;
        object? folderObj = null;
        object? itemObj = null;
        object? verbsObj = null;
        try
        {
            if (!TryCreateShellItem(path, out shellObj, out folderObj, out itemObj)) return false;
            dynamic item = itemObj!;
            verbsObj = item.Verbs();
            if (verbsObj is null) return false;
            dynamic verbs = verbsObj;
            int count = Convert.ToInt32(verbs.Count);
            for (int i = 0; i < count; i++)
            {
                object? verbObj = null;
                try
                {
                    dynamic verb = verbs.Item(i);
                    verbObj = (object)verb;
                    if (!string.Equals(CleanVerbName((string?)verb.Name), verbName,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    verb.DoIt();
                    return true;
                }
                catch { }
                finally { ReleaseCom(verbObj); }
            }
        }
        catch { }
        finally
        {
            ReleaseCom(verbsObj);
            ReleaseCom(itemObj);
            ReleaseCom(folderObj);
            ReleaseCom(shellObj);
        }
        return false;
    }

    private static bool TryCreateShellItem(string path,
        out object? shellObj, out object? folderObj, out object? itemObj)
    {
        shellObj = null;
        folderObj = null;
        itemObj = null;
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return false;
            shellObj = Activator.CreateInstance(shellType);
            if (shellObj is null) return false;

            string full;
            try { full = Path.GetFullPath(path); }
            catch { full = path; }

            string parent;
            string leaf;
            string root = Path.GetPathRoot(full) ?? "";
            if (root.Length > 0 && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            {
                parent = full;
                leaf = "";
            }
            else
            {
                string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                parent = Path.GetDirectoryName(trimmed) ?? "";
                leaf = Path.GetFileName(trimmed);
            }
            if (parent.Length == 0) return false;

            dynamic shell = shellObj;
            folderObj = shell.NameSpace(parent);
            if (folderObj is null) return false;
            dynamic folder = folderObj;
            itemObj = leaf.Length == 0 ? folder.Self : folder.ParseName(leaf);
            return itemObj is not null;
        }
        catch
        {
            ReleaseCom(itemObj);
            ReleaseCom(folderObj);
            ReleaseCom(shellObj);
            shellObj = folderObj = itemObj = null;
            return false;
        }
    }

    private static string CleanVerbName(string? raw)
    {
        string name = (raw ?? "").Trim();
        int accelerator = name.LastIndexOf("(&", StringComparison.Ordinal);
        if (accelerator > 0 && name.EndsWith(')')) name = name[..accelerator].TrimEnd();
        return name.Replace("&", "").Trim();
    }

    private static void ReleaseCom(object? value)
    {
        if (value is null || !Marshal.IsComObject(value)) return;
        try { Marshal.ReleaseComObject(value); } catch { }
    }

    private static string? FindVsCode()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string[] candidates =
        {
            Path.Combine(local, "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(programFiles, "Microsoft VS Code", "Code.exe"),
            Path.Combine(programFilesX86, "Microsoft VS Code", "Code.exe"),
        };
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate)) return PreferVsCodeExe(candidate);
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;
        foreach (string raw in pathEnv.Split(Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string dir = raw.Trim().Trim('"');
            if (dir.Length == 0) continue;
            foreach (string file in new[] { "Code.exe", "code.cmd", "code.exe" })
            {
                try
                {
                    string candidate = Path.Combine(dir, file);
                    if (File.Exists(candidate)) return PreferVsCodeExe(candidate);
                }
                catch { }
            }
        }
        return null;
    }

    // PATH 里通常是 bin\code.cmd；优先换成同安装目录的 Code.exe，避免弹控制台。
    private static string PreferVsCodeExe(string candidate)
    {
        if (!candidate.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)) return candidate;
        try
        {
            string? dir = Path.GetDirectoryName(candidate);
            if (dir is null) return candidate;
            string exe = Path.GetFullPath(Path.Combine(dir, "..", "Code.exe"));
            return File.Exists(exe) ? exe : candidate;
        }
        catch
        {
            return candidate;
        }
    }

    public static bool CanRunAsAdmin(string ext) =>
        ext is ".exe" or ".msi" or ".bat" or ".cmd" or ".lnk";
}

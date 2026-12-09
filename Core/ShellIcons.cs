using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickFind.Core;

/// <summary>
/// 为右键菜单解析“原生感”图标：优先取文件/程序自身的图标，
/// 取不到时由界面回退到内置线性图标。
/// </summary>
public static class ShellIcons
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint ShgfiUseFileAttributes = 0x000000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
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
    private static extern IntPtr SHGetFileInfo(
        string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly Dictionary<string, ImageSource?> PathIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource?> VerbIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> ExeCache = new(StringComparer.OrdinalIgnoreCase);
    private static ImageSource? _windowsLogo;

    public static ImageSource? IconForPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (PathIcons.TryGetValue(path, out var cached)) return cached;

        ImageSource? icon = null;
        try
        {
            var info = new ShFileInfo();
            IntPtr handle = SHGetFileInfo(path, 0, ref info,
                (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            icon = FromHandle(info.hIcon);
            if (handle == IntPtr.Zero && icon == null)
            {
                // 文件暂时不可访问时，按扩展名取类型图标。
                string ext = Path.GetExtension(path);
                if (!string.IsNullOrEmpty(ext))
                {
                    info = new ShFileInfo();
                    SHGetFileInfo(ext, 0x80, ref info,
                        (uint)Marshal.SizeOf<ShFileInfo>(),
                        ShgfiIcon | ShgfiLargeIcon | ShgfiUseFileAttributes);
                    icon = FromHandle(info.hIcon);
                }
            }
        }
        catch
        {
            icon = null;
        }

        PathIcons[path] = icon;
        return icon;
    }

    public static ImageSource? GetVerbIcon(string verb, string path)
    {
        if (string.IsNullOrWhiteSpace(verb)) return null;
        string cacheKey = verb == "打开" ? verb + "\u0001" + path : verb;
        if (VerbIcons.TryGetValue(cacheKey, out var cached)) return cached;

        ImageSource? icon;
        try
        {
            icon = ResolveVerbIcon(verb, path);
        }
        catch
        {
            icon = null;
        }
        VerbIcons[cacheKey] = icon;
        return icon;
    }

    /// <summary>取不到图片时，子项用哪个内置线性图标。</summary>
    public static string FallbackGlyph(string verb)
    {
        if (Has(verb, "复制文件地址") || Has(verb, "路径")) return "IconShare";
        if (Has(verb, "剪切")) return "IconCut";
        if (Has(verb, "复制")) return "IconCopy";
        if (Has(verb, "删除")) return "IconDelete";
        if (Has(verb, "重命名")) return "IconEdit";
        if (Has(verb, "属性")) return "IconSettings";
        if (Has(verb, "还原") || Has(verb, "版本")) return "IconRefresh";
        if (Has(verb, "包含到库")) return "IconFolder";
        if (Has(verb, "固定")) return "IconStar";
        if (Has(verb, "收藏")) return "IconStar";
        if (Has(verb, "权限") || Has(verb, "安全")) return "IconShield";
        if (Has(verb, "发送") || Has(verb, "共享") || Has(verb, "快捷")) return "IconShare";
        if (Has(verb, "打开")) return "IconOpen";
        return "IconOpen";
    }

    public static string? TerminalPath => FindFirst(
        Combine(LocalAppData, "Microsoft", "WindowsApps", "wt.exe"),
        Combine(SystemRoot, "System32", "cmd.exe"));

    public static ImageSource WindowsLogo
    {        get
        {
            if (_windowsLogo != null) return _windowsLogo;

            var group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                var blue = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
                blue.Freeze();
                const double gap = 1.2;
                const double side = 6.4;
                dc.DrawRectangle(blue, null, new Rect(1.2, 1.2, side, side));
                dc.DrawRectangle(blue, null, new Rect(1.2 + side + gap, 1.2, side, side));
                dc.DrawRectangle(blue, null, new Rect(1.2, 1.2 + side + gap, side, side));
                dc.DrawRectangle(blue, null, new Rect(1.2 + side + gap, 1.2 + side + gap, side, side));
            }
            group.Freeze();

            var image = new DrawingImage(group);
            image.Freeze();
            _windowsLogo = image;
            return image;
        }
    }

    private static ImageSource? ResolveVerbIcon(string verb, string path)
    {
        // 先处理带品牌/程序名的动词，避免“复制”“打开”等通用词抢先命中。
        if (Has(verb, "WinRAR"))
            return IconForPath(FindFirst(
                Combine(ProgramFiles, "WinRAR", "WinRAR.exe"),
                Combine(ProgramFilesX86, "WinRAR", "WinRAR.exe")));

        if (Has(verb, "Visual Studio") && !Has(verb, "Code"))
            return IconForPath(FindVisualStudio());

        if (Has(verb, "CodeBuddy"))
            return IconForPath(FindFirst(
                Combine(LocalAppData, "Programs", "CodeBuddy CN", "CodeBuddy CN.exe"),
                Combine(ProgramFiles, "CodeBuddy CN", "CodeBuddy CN.exe"),
                @"D:\Program Files\CodeBuddy CN\CodeBuddy CN.exe"));

        if (Has(verb, "Git GUI"))
            return IconForPath(FindFirst(
                FindOnPath("git-gui.exe"),
                @"D:\Program Files\Git\cmd\git-gui.exe",
                @"C:\Program Files\Git\cmd\git-gui.exe"));

        if (Has(verb, "Git Bash"))
            return IconForPath(FindFirst(
                FindOnPath("git-bash.exe"),
                @"D:\Program Files\Git\git-bash.exe",
                @"C:\Program Files\Git\git-bash.exe"));

        if (Has(verb, "记事本"))
            return IconForPath(Combine(SystemRoot, "System32", "notepad.exe"));

        if (Has(verb, "Code"))
            return IconForPath(ShellActions.VsCodePath);

        if (Has(verb, "终端"))
            return IconForPath(FindFirst(
                Combine(LocalAppData, "Microsoft", "WindowsApps", "wt.exe"),
                Combine(SystemRoot, "System32", "cmd.exe")));

        if (Has(verb, "QuickFind"))
            return IconForPath(Process.GetCurrentProcess().MainModule?.FileName);

        if (Has(verb, "QQ音乐"))
            return IconForPath(FindFirst(
                Combine(ProgramFilesX86, "Tencent", "QQMusic", "QQMusic.exe"),
                Combine(ProgramFiles, "Tencent", "QQMusic", "QQMusic.exe"),
                @"D:\Program Files (x86)\Tencent\QQMusic\QQMusic.exe",
                @"D:\Program Files\Tencent\QQMusic\QQMusic.exe"));

        if (Has(verb, "ToDesk"))
            return IconForPath(FindFirst(
                Combine(ProgramFiles, "ToDesk", "ToDesk.exe"),
                Combine(ProgramFilesX86, "ToDesk", "ToDesk.exe"),
                @"D:\Program Files\ToDesk\ToDesk.exe"));

        if (Has(verb, "小米互传"))
            return IconForPath(FindFirst(
                Combine(ProgramFiles, "MI", "XiaomiPCManager", "XiaomiPcManager.exe"),
                @"C:\Program Files\MI\XiaomiPCManager\5.8.1.140\XiaomiPcManager.exe"));

        if (Has(verb, "Defender") || Has(verb, "安全"))
            return IconForPath(Combine(SystemRoot, "System32", "SecurityHealthSystray.exe"));

        if (Has(verb, "百度网盘") || Has(verb, "用手机打开") ||
            Has(verb, "自动备份") || Has(verb, "同步至其它设备"))
            return IconForPath(FindFirst(
                Combine(ProgramFiles, "BaiduNetdisk", "BaiduNetdisk.exe"),
                Combine(ProgramFilesX86, "BaiduNetdisk", "BaiduNetdisk.exe"),
                @"D:\Program Files\BaiduNetdisk\BaiduNetdisk.exe"));

        if (Has(verb, "打开方式"))
            return IconForPath(Combine(SystemRoot, "System32", "OpenWith.exe"));

        if (Has(verb, "打开") || Has(verb, "Open"))
            return IconForPath(path);

        return null;
    }

    private static bool Has(string value, string token)
        => value.Contains(token, StringComparison.OrdinalIgnoreCase);

    private static ImageSource? FromHandle(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static string? FindFirst(params string?[] candidates)
        => candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));

    private static string? FindOnPath(string fileName)
    {
        string? cachedKey = fileName;
        if (ExeCache.TryGetValue(cachedKey, out var cached)) return cached;

        string? found = null;
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (string dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim(), fileName);
                    if (File.Exists(candidate))
                    {
                        found = candidate;
                        break;
                    }
                }
                catch
                {
                    // 忽略 PATH 中的非法目录。
                }
            }
        }

        ExeCache[cachedKey] = found;
        return found;
    }

    private static string? FindVisualStudio()
    {
        if (ExeCache.TryGetValue("devenv.exe", out var cached)) return cached;

        string? found = null;
        foreach (string root in new[]
                 {
                     ProgramFiles, ProgramFilesX86,
                     @"D:\Program Files", @"D:\Program Files (x86)"
                 })
        {
            try
            {
                string vsRoot = Path.Combine(root, "Microsoft Visual Studio");
                if (!Directory.Exists(vsRoot)) continue;
                foreach (string year in Directory.EnumerateDirectories(vsRoot))
                {
                    foreach (string edition in Directory.EnumerateDirectories(year))
                    {
                        string candidate = Path.Combine(edition, "Common7", "IDE", "devenv.exe");
                        if (File.Exists(candidate))
                        {
                            found = candidate;
                            break;
                        }
                    }
                    if (found != null) break;
                }
            }
            catch
            {
                // 安装目录无权限时忽略。
            }
            if (found != null) break;
        }

        ExeCache["devenv.exe"] = found;
        return found;
    }

    private static string ProgramFiles =>
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    private static string ProgramFilesX86 =>
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

    private static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string SystemRoot =>
        Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    private static string Combine(string root, params string[] parts)
    {
        string result = root;
        foreach (string part in parts) result = Path.Combine(result, part);
        return result;
    }
}

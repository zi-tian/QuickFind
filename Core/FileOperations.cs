using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace QuickFind.Core;

/// <summary>应用内文件剪贴板；同时同步到系统剪贴板，便于在资源管理器里直接粘贴。</summary>
public static class FileClipboard
{
    private static string[] _paths = Array.Empty<string>();
    private static bool _cut;

    public static bool HasFiles
    {
        get
        {
            SyncFromSystem();
            return _paths.Length > 0 &&
                   _paths.Any(p => File.Exists(p) || Directory.Exists(p));
        }
    }

    public static bool IsCut
    {
        get { SyncFromSystem(); return _cut; }
    }

    public static IReadOnlyList<string> Paths
    {
        get { SyncFromSystem(); return _paths; }
    }

    public static void Set(IEnumerable<string> paths, bool cut)
    {
        _paths = paths.Where(p => !string.IsNullOrWhiteSpace(p) &&
                                  (File.Exists(p) || Directory.Exists(p)))
                      .Select(Path.GetFullPath)
                      .Distinct(StringComparer.OrdinalIgnoreCase)
                      .ToArray();
        _cut = cut && _paths.Length > 0;
        if (_paths.Length == 0) return;

        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, _paths);
            var effect = new byte[4];
            effect[0] = (byte)(_cut ? 2 : 1); // DROPEFFECT_MOVE / DROPEFFECT_COPY
            data.SetData("Preferred DropEffect", new MemoryStream(effect));
            Clipboard.SetDataObject(data, true);
        }
        catch { }
    }

    /// <summary>如果应用没记录过，就从系统剪贴板读取资源管理器复制/剪切的文件。</summary>
    public static void SyncFromSystem()
    {
        if (_paths.Length > 0)
        {
            _paths = _paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
            if (_paths.Length > 0) return;
        }

        try
        {
            var data = Clipboard.GetDataObject();
            if (data?.GetDataPresent(DataFormats.FileDrop) != true) return;
            if (data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
            _paths = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
            _cut = false;
            if (data.GetDataPresent("Preferred DropEffect") &&
                data.GetData("Preferred DropEffect") is MemoryStream ms)
            {
                var bytes = ms.ToArray();
                if (bytes.Length > 0 && bytes[0] == 2) _cut = true;
            }
        }
        catch { }
    }

    public static void Clear()
    {
        _paths = Array.Empty<string>();
        _cut = false;
    }
}

public readonly record struct FileOpResult(int Succeeded, List<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>文件复制/移动/回收站删除。所有操作都先做目标去重，不覆盖已有文件。</summary>
public static class FileOperations
{
    public static FileOpResult Paste(IEnumerable<string> sources, string destination, bool cut)
    {
        var errors = new List<string>();
        int ok = 0;
        if (!Directory.Exists(destination))
        {
            errors.Add("目标文件夹不存在");
            return new FileOpResult(0, errors);
        }

        foreach (var source in sources.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(source) && !Directory.Exists(source))
                {
                    errors.Add($"{Path.GetFileName(source)} 已不存在");
                    continue;
                }

                string name = Path.GetFileName(source.TrimEnd('\\'));
                if (name.Length == 0)
                {
                    errors.Add("无法处理盘符根目录");
                    continue;
                }

                string? parent = Directory.Exists(source)
                    ? Directory.GetParent(source.TrimEnd('\\'))?.FullName
                    : Path.GetDirectoryName(source);
                bool sameFolder = string.Equals(parent, destination.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
                if (cut && sameFolder) continue;

                string target = UniquePath(destination, name);
                if (Directory.Exists(source))
                {
                    if (cut && IsInside(destination, source))
                    {
                        errors.Add($"{name} 不能移动到自身内部");
                        continue;
                    }
                    if (cut)
                    {
                        try { Directory.Move(source, target); }
                        catch (IOException)
                        {
                            CopyDirectory(source, target);
                            Directory.Delete(source, true);
                        }
                    }
                    else
                    {
                        CopyDirectory(source, target);
                    }
                }
                else
                {
                    if (cut)
                    {
                        try { File.Move(source, target); }
                        catch (IOException)
                        {
                            File.Copy(source, target, false);
                            File.Delete(source);
                        }
                    }
                    else
                    {
                        File.Copy(source, target, false);
                    }
                }
                ok++;
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(source)}：{ex.Message}");
            }
        }
        return new FileOpResult(ok, errors);
    }

    /// <summary>删除到回收站；返回失败数量，失败时系统不会永久删除。</summary>
    public static int DeleteToRecycleBin(IEnumerable<string> paths)
    {
        var list = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (list.Count == 0) return 0;
        if (list.Any(IsDriveRoot)) return 1;

        // SHFileOperation 对线程单元敏感，统一放到 STA 线程执行。
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            int result = 0;
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try { result = DeleteToRecycleBinCore(list); }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) throw error;
            return result;
        }
        return DeleteToRecycleBinCore(list);
    }

    private static int DeleteToRecycleBinCore(List<string> list)
    {
        var from = string.Join("\0", list) + "\0\0";
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = from,
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
        };
        return SHFileOperation(ref op);
    }

    private static bool IsDriveRoot(string path)
    {
        try
        {
            string full = Path.GetFullPath(path).TrimEnd('\\');
            string? root = Path.GetPathRoot(full)?.TrimEnd('\\');
            return root != null && string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
        }
        catch { return true; }
    }

    private static bool IsInside(string child, string parent)
    {
        try
        {
            string c = Path.GetFullPath(child).TrimEnd('\\') + "\\";
            string p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), false);
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            var info = new DirectoryInfo(dir);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    /// <summary>同名时追加 (2)、(3)，文件保留扩展名。</summary>
    public static string UniquePath(string folder, string name)
    {
        string candidate = Path.Combine(folder, name);
        if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;

        bool isDir = Directory.Exists(candidate);
        string stem = isDir ? name : Path.GetFileNameWithoutExtension(name);
        string ext = isDir ? "" : Path.GetExtension(name);
        for (int i = 2; i < 1000; i++)
        {
            candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(folder, $"{stem} ({Guid.NewGuid():N}){ext}");
    }

    // -------------------------------------------------- 回收站
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}

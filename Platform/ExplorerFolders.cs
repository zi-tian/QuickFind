using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickFind.Platform;

/// <summary>读取当前已打开的资源管理器窗口所在文件夹，用作快速切换候选。</summary>
public static class ExplorerFolders
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    /// <summary>当前前台窗口是否资源管理器窗口。</summary>
    public static bool IsExplorer(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var cls = new StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        return cls.ToString() is "CabinetWClass" or "ExploreWClass";
    }

    /// <summary>
    /// 读取资源管理器当前可用于“切回对话框”的文件夹：
    /// 单选文件夹时优先取它；没有焦点项时取窗口当前文件夹；选中文件或多选时返回 null。
    /// </summary>
    public static string? FolderForJump(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return null;
            shell = Activator.CreateInstance(type);
            if (shell == null) return null;

            dynamic windows = ((dynamic)shell).Windows();
            int count = windows.Count;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    dynamic window = windows.Item(i);
                    if (Convert.ToInt64(window.HWND) != hwnd.ToInt64()) continue;

                    // SelectedItems 在 Explorer 失去前台时可能返回 0；只在能读到数量时用它拦截多选。
                    dynamic? selected = null;
                    int selectedCount = 0;
                    try
                    {
                        selected = window.Document.SelectedItems();
                        selectedCount = Convert.ToInt32(selected.Count);
                    }
                    catch { }
                    if (selectedCount > 1) return null;

                    string? current = null;
                    try
                    {
                        string raw = window.Document.Folder.Self.Path;
                        if (!string.IsNullOrWhiteSpace(raw) && Directory.Exists(raw))
                            current = NormalizeFolder(raw);
                    }
                    catch { }

                    // 单选时以选中项为准；FocusedItem 有时会停在上一次点击的未选中项。
                    if (selectedCount == 1)
                    {
                        try
                        {
                            dynamic? item = selected!.Item(0);
                            if (item != null)
                            {
                                bool isFolder = Convert.ToBoolean(item.IsFolder);
                                string? path = Convert.ToString(item.Path);
                                if (isFolder && !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                                    return NormalizeFolder(path);
                                return null;
                            }
                        }
                        catch { }
                    }

                    try
                    {
                        dynamic? focused = window.Document.FocusedItem;
                        if (focused != null)
                        {
                            bool isFolder = Convert.ToBoolean(focused.IsFolder);
                            string? path = Convert.ToString(focused.Path);
                            if (isFolder && !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                                return NormalizeFolder(path);
                            // 焦点在文件上：用户不是要切文件夹，不能拿当前目录顶替。
                            return null;
                        }
                    }
                    catch { }

                    // 没有焦点项（例如刚切走焦点）时，退回窗口当前文件夹。
                    return current;
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (shell != null)
            {
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }

        return null;
    }

    private static string NormalizeFolder(string path)
    {
        string trimmed = path.TrimEnd('\\');
        return trimmed.Length == 2 && char.IsLetter(trimmed[0]) && trimmed[1] == ':'
            ? trimmed + "\\"
            : trimmed;
    }

    /// <summary>读取指定资源管理器窗口的当前文件夹；不受选中文件或多选影响。</summary>
    public static string? CurrentFolder(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return null;
            shell = Activator.CreateInstance(type);
            if (shell == null) return null;

            dynamic windows = ((dynamic)shell).Windows();
            int count = windows.Count;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    dynamic window = windows.Item(i);
                    if (Convert.ToInt64(window.HWND) != hwnd.ToInt64()) continue;
                    string raw = window.Document.Folder.Self.Path;
                    if (!string.IsNullOrWhiteSpace(raw) && Directory.Exists(raw))
                        return NormalizeFolder(raw);
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (shell != null)
            {
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }

        return null;
    }

    public static List<string> OpenFolders()
    {
        var result = new List<string>();
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return result;
            shell = Activator.CreateInstance(type);
            if (shell == null) return result;

            dynamic windows = ((dynamic)shell).Windows();
            int count = windows.Count;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    dynamic window = windows.Item(i);
                    string path = window.Document.Folder.Self.Path;
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                        result.Add(path.TrimEnd('\\'));
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (shell != null)
            {
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }

        return result
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace QuickFind.Platform;

/// <summary>
/// 用当前用户注册表给 Explorer 增加 QuickFind 右键入口。
/// 不加载 shell 扩展 DLL，只注册静态动词，卸载/搬移程序都不会留下正在运行的 Explorer 插件。
/// </summary>
public static class ExplorerContextMenu
{
    private const string Root = @"Software\Classes";
    private const string KeyName = "QuickFindSearch";

    private static readonly (string Path, string Label, string Arg)[] Entries =
    {
        (@"Directory\shell\" + KeyName, "用 QuickFind 搜索此文件夹", "%1"),
        (@"Directory\Background\shell\" + KeyName, "用 QuickFind 搜索当前文件夹", "%V"),
        (@"Drive\shell\" + KeyName, "用 QuickFind 搜索此盘", "%1"),
        (@"*\shell\" + KeyName, "在 QuickFind 中查找", "%1"),
    };

    public static bool IsInstalled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    Root + @"\Directory\shell\" + KeyName + @"\command");
                return key?.GetValue(null) is string value && value.Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>注册/更新四个入口；重复调用会覆盖旧 exe 路径。</summary>
    public static bool Install(string? exePath = null)
    {
        exePath = ResolveExe(exePath);
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return false;

        try
        {
            foreach (var (path, label, arg) in Entries)
            {
                using var key = Registry.CurrentUser.CreateSubKey(Root + "\\" + path);
                if (key == null) continue;
                key.SetValue("", label ?? "");
                key.SetValue("Icon", exePath!);
                key.SetValue("MultiSelectModel", "Single");
                using var command = key.CreateSubKey("command");
                command?.SetValue("", $"\"{exePath}\" --explorer-search \"{arg}\"");
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool Uninstall()
    {
        try
        {
            foreach (var (path, _, _) in Entries)
                Registry.CurrentUser.DeleteSubKeyTree(Root + "\\" + path, false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveExe(string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(exePath)) return exePath;
        try
        {
            string? path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;
            return Process.GetCurrentProcess().MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }
}

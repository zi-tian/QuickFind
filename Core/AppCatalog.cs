using System.Diagnostics;
using System.IO;
using System.Text;

namespace QuickFind.Core;

/// <summary>开始菜单 / 系统应用里的一个可启动应用。</summary>
public sealed class AppEntry
{
    public string Name = "";
    /// <summary>普通应用是 exe/目标路径；UWP 是 AppUserModelID。</summary>
    public string Target = "";
    /// <summary>开始菜单快捷方式路径，用于图标和保留启动参数。</summary>
    public string ShortcutPath = "";
    public string Arguments = "";
    public string WorkingDirectory = "";
    public string Keywords = "";
    public string Pinyin = "";
    public string PinyinFull = "";
    public bool IsUwp;
    public string Source = "";
}

/// <summary>
/// 独立的应用启动索引：开始菜单快捷方式 + shell:AppsFolder。
/// 文件索引只负责“找到文件”，这里负责“像开始菜单一样找到并启动应用”。
/// </summary>
public sealed class AppCatalog
{
    public static readonly AppCatalog Empty = new(Array.Empty<AppEntry>());

    private readonly AppEntry[] _entries;

    private AppCatalog(IEnumerable<AppEntry> entries) => _entries = entries.ToArray();

    public int Count => _entries.Length;

    // -------------------------------------------------- 建立索引
    public static AppCatalog Build()
    {
        // WScript.Shell / Shell.Application 都是 COM，放到 STA 线程里取，避免在 MTA 线程上偶尔拿不到快捷方式目标。
        AppCatalog? result = null;
        var thread = new Thread(() =>
        {
            try { result = BuildCore(); }
            catch { result = Empty; }
        })
        {
            IsBackground = true,
            Name = "QuickFind.AppCatalog"
        };
        try { thread.SetApartmentState(ApartmentState.STA); }
        catch { /* 极少数宿主不允许改公寓状态，退回 MTA 也继续尝试 */ }
        thread.Start();
        thread.Join();
        return result ?? Empty;
    }

    private static AppCatalog BuildCore()
    {
        try
        {
            var list = new List<AppEntry>();
            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 开始菜单里的快捷方式优先：能保留参数、工作目录和快捷方式图标。
            var startMenus = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
            };
            foreach (var root in startMenus.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                var programs = Path.Combine(root, "Programs");
                if (!Directory.Exists(programs)) continue;
                string[] links;
                try { links = Directory.GetFiles(programs, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }
                foreach (var link in links)
                {
                    try
                    {
                        var entry = FromShortcut(link);
                        if (entry == null) continue;
                        if (!seenNames.Add(entry.Name)) continue;
                        var key = TargetKey(entry);
                        if (!string.IsNullOrEmpty(key) && !seenTargets.Add(key)) continue;
                        list.Add(entry);
                    }
                    catch { /* 单个损坏的快捷方式不影响整个索引 */ }
                }
            }

            // AppsFolder 覆盖 UWP 和没有开始菜单快捷方式的桌面应用。
            foreach (var entry in FromAppsFolder())
            {
                if (!seenNames.Add(entry.Name)) continue;
                var key = TargetKey(entry);
                if (!string.IsNullOrEmpty(key) && !seenTargets.Add(key)) continue;
                list.Add(entry);
            }

            return new AppCatalog(list
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray());
        }
        catch
        {
            return Empty;
        }
    }

    private static AppEntry? FromShortcut(string link)
    {
        string name = Path.GetFileNameWithoutExtension(link).Trim();
        if (name.Length == 0) return null;
        if (name.EndsWith(" - 快捷方式", StringComparison.OrdinalIgnoreCase))
            name = name[..^" - 快捷方式".Length].Trim();
        if (name.Length == 0 || IsUninstall(name)) return null;

        string target = "";
        string args = "";
        string workDir = "";
        try
        {
            var wshType = Type.GetTypeFromProgID("WScript.Shell");
            if (wshType != null)
            {
                dynamic wsh = Activator.CreateInstance(wshType)!;
                dynamic sc = wsh.CreateShortcut(link);
                target = Convert.ToString(sc.TargetPath) ?? "";
                args = Convert.ToString(sc.Arguments) ?? "";
                workDir = Convert.ToString(sc.WorkingDirectory) ?? "";
            }
        }
        catch { }

        target = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
        string? appId = AppsFolderId(args);
        bool isUwp = appId != null &&
            (target.Length == 0 || Path.GetFileName(target).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase));
        if (isUwp) target = appId!;
        if (target.Length == 0) target = link;

        if (!IsLaunchable(target, appId)) return null;
        if (IsUninstall(name)) return null;
        var entry = new AppEntry
        {
            Name = name,
            Target = target,
            ShortcutPath = link,
            Arguments = args,
            WorkingDirectory = workDir,
            IsUwp = isUwp,
            Source = "开始菜单",
            Keywords = BuildKeywords(name, target, appId)
        };
        FillPinyin(entry);
        return entry;
    }

    private static IEnumerable<AppEntry> FromAppsFolder()
    {
        var result = new List<AppEntry>();
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return result;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            if (folder == null) return result;
            foreach (dynamic item in folder.Items())
            {
                try
                {
                    string name = Convert.ToString(item.Name) ?? "";
                    string path = Convert.ToString(item.Path) ?? "";
                    name = name.Trim();
                    path = path.Trim();
                    if (name.Length == 0 || path.Length == 0 || IsUninstall(name)) continue;
                    if (!TryReadAppsFolderEntry(path, out bool isUwp)) continue;

                    var entry = new AppEntry
                    {
                        Name = name,
                        Target = path,
                        IsUwp = isUwp,
                        Source = isUwp ? "Windows 应用" : "系统应用",
                        Keywords = BuildKeywords(name, path, isUwp ? path : null)
                    };
                    FillPinyin(entry);
                    result.Add(entry);
                }
                catch { }
            }
        }
        catch { }
        return result;
    }

    private static string BuildKeywords(string name, string target, string? appId)
    {
        var sb = new StringBuilder(name);
        try
        {
            var file = Path.GetFileNameWithoutExtension(target);
            if (!string.IsNullOrWhiteSpace(file)) sb.Append(' ').Append(file);
        }
        catch { }
        if (!string.IsNullOrWhiteSpace(appId)) sb.Append(' ').Append(appId);
        return sb.ToString();
    }

    private static void FillPinyin(AppEntry e)
    {
        e.Pinyin = PinyinIndex.Initials(e.Name);
        e.PinyinFull = PinyinIndex.Full(e.Name);
    }

    /// <summary>开始菜单里夹杂着帮助文档、网页链接和卸载器，它们不是可启动应用。</summary>
    private static bool IsLaunchable(string target, string? appId)
    {
        if (!string.IsNullOrWhiteSpace(appId)) return true;
        if (string.IsNullOrWhiteSpace(target)) return false;
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme != Uri.UriSchemeFile)
            return false;
        return Path.GetExtension(target).ToLowerInvariant() is ".exe" or ".com" or ".bat" or ".cmd" or ".ps1" or ".msc" or ".cpl";
    }

    /// <summary>识别 AppsFolder 条目：真实文件是桌面应用，无路径分隔符的 AppUserModelID 才是 UWP。</summary>
    private static bool TryReadAppsFolderEntry(string path, out bool isUwp)
    {
        isUwp = false;
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (File.Exists(path)) return IsLaunchable(path, null);
        if (Directory.Exists(path)) return false;
        if (Uri.TryCreate(path, UriKind.Absolute, out _)) return false;
        if (path.StartsWith("::", StringComparison.Ordinal) ||
            path.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("://", StringComparison.Ordinal) ||
            path.IndexOfAny(new[] { '/', '\\', ' ' }) >= 0)
            return false;
        isUwp = true;
        return true;
    }

    private static bool IsUninstall(string name)
        => name.Contains("卸载", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("uninstall", StringComparison.OrdinalIgnoreCase);

    private static string TargetKey(AppEntry e)
        => e.IsUwp ? "a:" + e.Target : "t:" + e.Target;

    private static string? AppsFolderId(string args)
    {
        const string marker = "shell:AppsFolder\\";
        int i = args.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var id = args[(i + marker.Length)..].Trim().Trim('"');
        int end = id.IndexOfAny(new[] { '"', ' ' });
        if (end >= 0) id = id[..end];
        return id.Length > 0 ? id : null;
    }

    // -------------------------------------------------- 搜索
    public List<SearchHit> Search(string raw, int limit, SearchFilter filter)
    {
        if (_entries.Length == 0 || limit <= 0) return new List<SearchHit>();
        if (filter.Kind is not (ResultKind.All or ResultKind.App)) return new List<SearchHit>();
        if (filter.Time != TimeRange.Any || filter.Size != SizeRange.Any) return new List<SearchHit>();

        var terms = ParseTerms(raw);
        if (terms.Count == 0) return new List<SearchHit>();

        var found = new List<SearchHit>();
        foreach (var e in _entries)
        {
            string name = e.Name.ToLowerInvariant();
            string hay = (e.Name + " " + e.Keywords + " " + e.Pinyin + " " + e.PinyinFull)
                .ToLowerInvariant();
            if (!terms.All(t => hay.Contains(t, StringComparison.Ordinal))) continue;

            double score = 0;
            string main = terms[0];
            if (name == main) score = 3200;
            else if (name.StartsWith(main, StringComparison.Ordinal)) score = 2800 - Math.Min(name.Length, 80);
            else if (HasWordStart(name, main)) score = 2450 - Math.Min(name.Length, 80);
            else if (name.Contains(main, StringComparison.Ordinal)) score = 2100 - name.IndexOf(main, StringComparison.Ordinal);
            else if (e.Pinyin.Length > 0 && e.Pinyin.StartsWith(main, StringComparison.Ordinal)) score = 1900;
            else if (e.PinyinFull.Length > 0 && e.PinyinFull.StartsWith(main, StringComparison.Ordinal)) score = 1800;
            else score = 1500;

            // 多词命中时加一点分，避免“visual code”被单个词命中挤到后面。
            score += Math.Min(terms.Count, 4) * 20;
            found.Add(new SearchHit
            {
                Name = e.Name,
                Path = e.IsUwp ? "shell:AppsFolder\\" + e.Target : e.Target,
                Ext = e.IsUwp ? ".app" : SafeExt(e.Target),
                IsApp = true,
                IsUwp = e.IsUwp,
                LaunchTarget = e.Target,
                ShortcutPath = e.ShortcutPath,
                Score = score
            });
        }

        if (found.Count == 0) return found;
        return found
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(limit)
            .ToList();
    }

    private static List<string> ParseTerms(string raw)
    {
        var terms = new List<string>();
        foreach (var word in raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = word.IndexOf(':');
            if (colon > 0 && colon < 12)
            {
                var prefix = word[..colon].ToLowerInvariant();
                if (prefix is "folder" or "file" or "doc" or "pic" or "video" or "audio")
                    return new List<string>();
                if (prefix == "app")
                {
                    var rest = word[(colon + 1)..];
                    if (rest.Length > 0) terms.Add(rest.ToLowerInvariant());
                    continue;
                }
            }
            terms.Add(word.ToLowerInvariant());
        }
        return terms;
    }

    private static bool HasWordStart(string text, string term)
    {
        int i = text.IndexOf(term, StringComparison.Ordinal);
        while (i >= 0)
        {
            if (i == 0 || !char.IsLetterOrDigit(text[i - 1])) return true;
            i = text.IndexOf(term, i + 1, StringComparison.Ordinal);
        }
        return false;
    }

    private static string SafeExt(string path)
    {
        try { return Path.GetExtension(path).ToLowerInvariant(); }
        catch { return ""; }
    }

    // -------------------------------------------------- 启动
    public static void Launch(string target, string shortcutPath, bool isUwp)
    {
        if (!string.IsNullOrWhiteSpace(shortcutPath) && File.Exists(shortcutPath))
        {
            Process.Start(new ProcessStartInfo(shortcutPath) { UseShellExecute = true });
            return;
        }
        if (isUwp)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + target)
            {
                UseShellExecute = true
            });
            return;
        }
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }
}

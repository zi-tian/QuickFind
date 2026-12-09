using System.IO;
using TinyPinyin;

namespace QuickFind.Core;

/// <summary>应用配置，持久化到 %LOCALAPPDATA%\QuickFind\settings.json</summary>
public sealed class AppSettings
{
    public string Hotkey { get; set; } = "double_ctrl";   // double_ctrl | alt_space | both | custom
    /// <summary>自定义快捷键，形如 ctrl+alt+0x51；仅 Hotkey=custom 时生效。</summary>
    public string CustomHotkey { get; set; } = "ctrl+alt+0x4b";
    public int MaxResults { get; set; } = 40;
    /// <summary>dark | light | win11 | midnight | sand | system</summary>
    public string Theme { get; set; } = "system";
    /// <summary>选中的调色盘预设；空字符串表示不额外染色，custom 表示使用 CustomAccent。</summary>
    public string Palette { get; set; } = "";
    /// <summary>自选强调色，格式 #RRGGBB。</summary>
    public string CustomAccent { get; set; } = "#4D8DFF";
    /// <summary>全局图标风格：native | heroicons | lucide | phosphor</summary>
    public string IconTheme { get; set; } = "native";
    /// <summary>搜索框命令标签的显示方式：chinese（中文）| english（原命令）| icon（图标 + 中文）。</summary>
    public string QueryTokenDisplay { get; set; } = "chinese";
    public List<string> Roots { get; set; } = new();
    public List<string> ExcludePaths { get; set; } = new();
    /// <summary>用户自定义命令；内置命令仍由 CommandRouter 固定提供。</summary>
    public List<CommandDefinition> Commands { get; set; } = new();
    /// <summary>可配置网页搜索；缺省时使用 g / bd / zh / gh。</summary>
    public List<WebSearchDefinition>? WebSearches { get; set; }
    /// <summary>结果右键菜单里的自定义文件动作。</summary>
    public List<FileActionDefinition>? FileActions { get; set; }
    /// <summary>在资源管理器地址栏直接运行已识别的自定义命令 / 网页搜索。</summary>
    public bool ExplorerDirectCommands { get; set; } = true;
    /// <summary>在资源管理器文件列表里直接键入就唤起搜索，并以当前文件夹为范围。</summary>
    public bool ExplorerInlineSearch { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    /// <summary>失去焦点时自动隐藏；关闭后窗口可固定常驻。</summary>
    public bool AutoHide { get; set; } = true;
    /// <summary>在打开/保存/选择文件夹对话框旁显示搜索条（类 Listary）。</summary>
    public bool DialogSearch { get; set; } = true;
    /// <summary>从资源管理器选中文件夹后切回文件对话框时，自动跳到该文件夹。</summary>
    public bool AutoJumpExplorer { get; set; } = true;
    /// <summary>对话框搜索的展示方式：bar（贴边条 / 竖向面板）| drawer（从底边向下展开的抽屉）。</summary>
    public string DialogBarStyle { get; set; } = "bar";
    /// <summary>搜索条贴在对话框的哪一侧：bottom | top | left | right。</summary>
    public string DialogBarSide { get; set; } = "bottom";
    /// <summary>贴边后的对齐：start（左/上）| center（居中）| end（右/下）。</summary>
    public string DialogBarAlign { get; set; } = "center";
    /// <summary>搜索条长度：short | medium | long | full（full = 与对话框同宽）| custom。</summary>
    public string DialogBarWidth { get; set; } = "medium";
    /// <summary>自定义搜索条宽度（设备无关像素），仅 DialogBarWidth = custom 且模式为 px 时生效。</summary>
    public int DialogBarCustomWidth { get; set; } = 640;
    /// <summary>自定义宽度的调节方式：px（绝对宽度）| percent（相对对话框宽度的百分比）。</summary>
    public string DialogBarCustomMode { get; set; } = "px";
    /// <summary>自定义宽度百分比（20–100），100 即与对话框等宽。</summary>
    public int DialogBarCustomPercent { get; set; } = 60;
    /// <summary>左右贴边时竖向面板的宽度（设备无关像素，280–480）。</summary>
    public int DialogBarSideWidth { get; set; } = 340;
    /// <summary>首启引导是否已经看过。</summary>
    public bool WelcomeSeen { get; set; } = false;
    /// <summary>最近搜索过的关键词，最新在前，最多 8 条。</summary>
    public List<string> SearchHistory { get; set; } = new();
    /// <summary>最近使用过的文件夹，供文件对话框快速切换，最多 12 条。</summary>
    public List<string> RecentFolders { get; set; } = new();
    /// <summary>收藏的文件或文件夹，最新收藏在前，最多 30 条。</summary>
    public List<string> FavoritePaths { get; set; } = new();
    /// <summary>搜索范围的盘符，如 "D:\"；空字符串表示全部盘符。</summary>
    public string SearchScope { get; set; } = "";
    /// <summary>主窗左侧筛选栏是否收起，收起后只保留一条窄的展开按钮。</summary>
    public bool FilterCollapsed { get; set; } = false;
    /// <summary>设置窗口上次保存的宽度（设备无关像素）；0 表示使用默认宽度。</summary>
    public int SettingsWidth { get; set; } = 0;
    /// <summary>设置窗口上次保存的高度（设备无关像素）；0 表示使用默认高度。</summary>
    public int SettingsHeight { get; set; } = 0;

    public static bool Exists => File.Exists(SettingsPath);

    /// <summary>记录一次查询，去重后置顶。</summary>
    public void PushHistory(string query)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0 || q.Length > 60) return;
        SearchHistory.RemoveAll(x => string.Equals(x, q, StringComparison.OrdinalIgnoreCase));
        SearchHistory.Insert(0, q);
        if (SearchHistory.Count > 8) SearchHistory.RemoveRange(8, SearchHistory.Count - 8);
    }

    /// <summary>记录访问过的文件夹，去重后置顶，最多 12 条；返回是否发生变化。</summary>
    public bool PushRecentFolder(string? folder)
    {
        var p = (folder ?? "").Trim().TrimEnd('\\');
        if (p.Length < 3 || !Directory.Exists(p)) return false;
        if (RecentFolders.Count > 0 &&
            string.Equals(RecentFolders[0], p, StringComparison.OrdinalIgnoreCase))
            return false;
        RecentFolders.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, p);
        if (RecentFolders.Count > 12) RecentFolders.RemoveRange(12, RecentFolders.Count - 12);
        return true;
    }

    /// <summary>规范化收藏路径：统一绝对路径，并保留盘符根目录的结尾反斜杠。</summary>
    public static string NormalizeFavoritePath(string? path)
    {
        var p = (path ?? "").Trim();
        if (p.Length == 0) return "";
        try { p = Path.GetFullPath(p); } catch { }
        if (p.Length > 3 && p.EndsWith('\\')) p = p.TrimEnd('\\');
        return p;
    }

    public bool IsFavorite(string? path)
    {
        var p = NormalizeFavoritePath(path);
        return p.Length > 0 &&
               FavoritePaths.Any(x => string.Equals(NormalizeFavoritePath(x), p,
                                                     StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>切换收藏状态，返回切换后是否为收藏。</summary>
    public bool ToggleFavorite(string? path)
    {
        var p = NormalizeFavoritePath(path);
        if (p.Length == 0) return false;
        int index = FavoritePaths.FindIndex(x =>
            string.Equals(NormalizeFavoritePath(x), p, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            FavoritePaths.RemoveAt(index);
            return false;
        }
        if (!File.Exists(p) && !Directory.Exists(p)) return false;
        FavoritePaths.Insert(0, p);
        if (FavoritePaths.Count > 30) FavoritePaths.RemoveRange(30, FavoritePaths.Count - 30);
        return true;
    }

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickFind");

    public static string DbPath => Path.Combine(DataDir, "index.db");
    private static string SettingsPath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        var s = new AppSettings();
        try
        {
            Directory.CreateDirectory(DataDir);
            if (File.Exists(SettingsPath))
            {
                var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
                    File.ReadAllText(SettingsPath));
                if (loaded is not null) s = loaded;
            }
        }
        catch { /* 忽略损坏配置 */ }

        if (s.Roots.Count == 0) s.Roots = Drives();
        if (s.ExcludePaths.Count == 0) s.ExcludePaths = DefaultExcludes();
        s.SearchHistory ??= new List<string>();
        if (s.SearchHistory.Count > 8) s.SearchHistory.RemoveRange(8, s.SearchHistory.Count - 8);
        s.RecentFolders ??= new List<string>();
        if (s.RecentFolders.Count > 12) s.RecentFolders.RemoveRange(12, s.RecentFolders.Count - 12);
        s.FavoritePaths ??= new List<string>();
        s.FavoritePaths = s.FavoritePaths
            .Select(NormalizeFavoritePath)
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToList();
        s.Commands ??= new List<CommandDefinition>();
        var seenKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        s.Commands = s.Commands
            .Where(c => c is not null)
            .Take(80)
            .Select(c => { c.Normalize(); return c; })
            .Where(c => c.Keyword.Length > 0 && seenKeywords.Add(c.Keyword))
            .ToList();

        s.WebSearches ??= WebSearchDefinition.CreateDefaults();
        var seenWebKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        s.WebSearches = s.WebSearches
            .Where(w => w is not null)
            .Take(30)
            .Select(w => { w.Normalize(); return w; })
            .Where(w => w.IsValid(out _) && seenWebKeywords.Add(w.Keyword))
            .ToList();

        s.FileActions ??= new List<FileActionDefinition>();
        s.FileActions = s.FileActions
            .Where(a => a is not null)
            .Take(40)
            .Select(a => { a.Normalize(); return a; })
            .Where(a => a.Title.Length > 0 && a.Path.Length > 0)
            .ToList();
        // 盘符范围必须是真实存在、且仍在索引里的盘，否则退回全部
        s.SearchScope ??= "";
        if (s.SearchScope.Length > 0)
        {
            try
            {
                var ok = s.SearchScope.Length == 3 && s.SearchScope[1] == ':'
                         && s.Roots.Any(r => string.Equals(Path.GetPathRoot(r), s.SearchScope,
                                                            StringComparison.OrdinalIgnoreCase))
                         && Directory.Exists(s.SearchScope);
                if (!ok) s.SearchScope = "";
            }
            catch { s.SearchScope = ""; }
        }
        s.MaxResults = Math.Clamp(s.MaxResults, 10, 100);
        if (s.SettingsWidth > 0) s.SettingsWidth = Math.Clamp(s.SettingsWidth, 780, 3840);
        if (s.SettingsHeight > 0) s.SettingsHeight = Math.Clamp(s.SettingsHeight, 640, 2160);
        if (s.Theme is not ("dark" or "light" or "win11" or "midnight" or "sand" or "system")) s.Theme = "system";
        if (!PaletteCatalog.IsKnown(s.Palette)) s.Palette = "";
        if (!PaletteCatalog.TryParseHex(s.CustomAccent, out _)) s.CustomAccent = PaletteCatalog.DefaultAccent;
        if (s.IconTheme == "heroicons-solid") s.IconTheme = "heroicons";
        else if (s.IconTheme is not ("native" or "heroicons" or "lucide" or "phosphor")) s.IconTheme = "native";
        if (s.QueryTokenDisplay is not ("chinese" or "english" or "icon")) s.QueryTokenDisplay = "chinese";
        if (s.DialogBarStyle is not ("bar" or "drawer")) s.DialogBarStyle = "bar";
        if (s.DialogBarSide is not ("bottom" or "top" or "left" or "right")) s.DialogBarSide = "bottom";
        if (s.DialogBarAlign is not ("start" or "center" or "end")) s.DialogBarAlign = "center";
        if (s.DialogBarWidth is not ("short" or "medium" or "long" or "full" or "custom")) s.DialogBarWidth = "medium";
        s.DialogBarCustomWidth = Math.Clamp(s.DialogBarCustomWidth, 300, 1000);
        if (s.DialogBarCustomMode is not ("px" or "percent")) s.DialogBarCustomMode = "px";
        s.DialogBarCustomPercent = Math.Clamp(s.DialogBarCustomPercent, 20, 100);
        s.DialogBarSideWidth = Math.Clamp(s.DialogBarSideWidth, 280, 480);
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(this,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, SettingsPath, true);
        }
        catch { /* 忽略写入失败 */ }
    }

    public static List<string> Drives()
    {
        var list = new List<string>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.DriveType == DriveType.Fixed && d.IsReady) list.Add(d.RootDirectory.FullName); }
            catch { }
        }
        return list;
    }

    public static List<string> DefaultExcludes()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return new List<string>
        {
            windir,
            Path.Combine(programData, "Package Cache"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"),
            Path.Combine(local, "Temp"),
            Path.Combine(local, "Packages"),
            Path.Combine(local, "Microsoft", "Windows", "Explorer"),
            Path.Combine(local, "D3DSCache"),
            Path.Combine(local, "CrashDumps"),
        };
    }
}

/// <summary>拼音首字母与全拼（仅对含 CJK 字符的名称计算，结果小写）</summary>
public static class PinyinIndex
{
    public static string Initials(string name)
    {
        if (!HasCjk(name)) return string.Empty;
        try { return PinyinHelper.GetPinyinInitials(name, "").ToLowerInvariant(); }
        catch { return string.Empty; }
    }

    /// <summary>全拼：chengji → "chengji"，中英混排时保留原有英文与数字。</summary>
    public static string Full(string name)
    {
        if (!HasCjk(name)) return string.Empty;
        try { return PinyinHelper.GetPinyin(name, "").ToLowerInvariant(); }
        catch { return string.Empty; }
    }

    public static bool HasCjk(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c >= 0x3400 && c <= 0x9FFF) return true;
        }
        return false;
    }

    // -------------------------------------------------- 全拼 → 首字母
    private static HashSet<string>? _syllables;
    private static readonly object _sync = new();

    /// <summary>常见拼音音节集合（由字库反推，用于把 chengji 切回 cheng+ji）。</summary>
    private static HashSet<string> Syllables()
    {
        if (_syllables != null) return _syllables;
        lock (_sync)
        {
            if (_syllables != null) return _syllables;
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int cp = 0x4E00; cp <= 0x9FA5; cp++)
            {
                try
                {
                    var py = PinyinHelper.GetPinyin((char)cp);
                    if (!string.IsNullOrEmpty(py) && py != "unknown")
                        set.Add(py.ToLowerInvariant());
                }
                catch { }
            }
            _syllables = set;
            return set;
        }
    }

    /// <summary>把全拼查询切成音节并取首字母：chengji → cj。切不动返回 null。</summary>
    public static string? InitialsOfPinyin(string query)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length < 3 || q.Length > 40) return null;
        foreach (char c in q) if (c < 'a' || c > 'z') return null;

        var set = Syllables();
        var sb = new System.Text.StringBuilder(q.Length);
        int i = 0;
        while (i < q.Length)
        {
            int matched = 0;
            for (int len = Math.Min(6, q.Length - i); len >= 1; len--)
            {
                if (set.Contains(q.Substring(i, len))) { matched = len; break; }
            }
            if (matched == 0) return null;
            sb.Append(q[i]);
            i += matched;
        }
        var ini = sb.ToString();
        return ini.Length >= 2 && !string.Equals(ini, q, StringComparison.Ordinal) ? ini : null;
    }
}

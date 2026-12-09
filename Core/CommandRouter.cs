namespace QuickFind.Core;

public enum SearchCommandKind
{
    Web,
    Settings,
    CommandPrompt,
    CommandPromptAdmin,
    PowerShell,
    PowerShellAdmin,
    NetworkConnections,
    UninstallPrograms,
    EditHosts,
    ParentFolder,
    MakeDirectory,
    TouchFile,
    Custom,
    Shutdown,
    Reboot,
    RebuildIndex
}

public sealed record SearchCommand(
    string Prefix,
    SearchCommandKind Kind,
    string Engine,
    string Url,
    string Title,
    string WorkingDirectory = "",
    string Argument = "",
    CommandDefinition? Definition = null);

/// <summary>搜索框里的命令前缀：自定义命令优先，其次是内置命令与可配置网页搜索。</summary>
public static class CommandRouter
{
    private static readonly Dictionary<string, (SearchCommandKind Kind, string Title)> Builtins =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["opt"] = (SearchCommandKind.Settings, "打开 QuickFind 设置"),
            ["cmd"] = (SearchCommandKind.CommandPrompt, "命令提示符"),
            ["cmda"] = (SearchCommandKind.CommandPromptAdmin, "命令提示符（管理员）"),
            ["psh"] = (SearchCommandKind.PowerShell, "PowerShell"),
            ["psha"] = (SearchCommandKind.PowerShellAdmin, "PowerShell（管理员）"),
            ["connections"] = (SearchCommandKind.NetworkConnections, "网络连接"),
            ["uninstall"] = (SearchCommandKind.UninstallPrograms, "卸载应用程序"),
            ["hosts"] = (SearchCommandKind.EditHosts, "编辑 hosts"),
            [".."] = (SearchCommandKind.ParentFolder, "打开上一级文件夹"),
            ["mkdir"] = (SearchCommandKind.MakeDirectory, "新建文件夹"),
            ["touch"] = (SearchCommandKind.TouchFile, "新建空文件"),
            ["shutdown"] = (SearchCommandKind.Shutdown, "关机"),
            ["reboot"] = (SearchCommandKind.Reboot, "重启电脑"),
            ["rebuild"] = (SearchCommandKind.RebuildIndex, "重建搜索索引")
        };

    public static IReadOnlyCollection<string> BuiltinKeywords => Builtins.Keys;

    public static SearchCommand? Parse(string? query,
        IEnumerable<CommandDefinition>? customCommands = null,
        IEnumerable<WebSearchDefinition>? webSearches = null)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return null;

        int space = q.IndexOfAny([' ', '\t', '\u3000']);
        string prefix = space <= 0 ? q : q[..space];
        string term = space <= 0 ? "" : q[(space + 1)..].Trim();

        // 自定义命令优先级最高：关键字冲突时允许用户覆盖内置命令。
        var custom = customCommands?
            .FirstOrDefault(c => c.Enabled &&
                string.Equals(c.Keyword, prefix, StringComparison.OrdinalIgnoreCase));
        if (custom is not null)
        {
            return new SearchCommand(
                prefix,
                SearchCommandKind.Custom,
                "QuickFind",
                "",
                custom.Title,
                Argument: term,
                Definition: custom);
        }

        // 内置命令允许直接输入关键字；后面的词只交给 mkdir / touch 作为名称。
        if (Builtins.TryGetValue(prefix, out var builtin))
        {
            string argument = "";
            string title = builtin.Title;
            if (builtin.Kind is SearchCommandKind.MakeDirectory or SearchCommandKind.TouchFile)
            {
                if (term.Length == 0)
                    title += "（缺少名称）";
                else
                    argument = term;
            }

            return new SearchCommand(
                prefix,
                builtin.Kind,
                "QuickFind",
                "",
                title,
                Argument: argument);
        }

        if (term.Length == 0) return null;
        var web = (webSearches ?? WebSearchDefinition.CreateDefaults())
            .FirstOrDefault(w => w.Enabled &&
                string.Equals(w.Keyword, prefix, StringComparison.OrdinalIgnoreCase));
        if (web is null) return null;

        return new SearchCommand(
            prefix,
            SearchCommandKind.Web,
            web.Title,
            web.BuildUrl(term),
            $"用 {web.Title} 搜索“{term}”");
    }

    public static string Hint => "g Bing · bd 百度 · zh 知乎 · gh GitHub · opt 设置 · cmd/cmda 命令提示符 · psh/psha PowerShell · connections 网络 · uninstall 卸载 · hosts 编辑 hosts · .. 上一级 · mkdir 新建文件夹 · touch 新建文件 · shutdown 关机 · reboot 重启 · rebuild 重建索引";
}

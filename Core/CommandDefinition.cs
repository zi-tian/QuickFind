using System.Text.Json.Serialization;

namespace QuickFind.Core;

/// <summary>
/// 一条可配置命令。Keyword 后跟查询词触发，例如 "code {query}"。
/// 路径、参数、工作目录都只做占位符替换，不拼接 shell 命令。
/// </summary>
public sealed class CommandDefinition
{
    public bool Enabled { get; set; } = true;
    public string Keyword { get; set; } = "";
    public string Title { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>参数模板，支持 {query} 与 {current_folder}。按引号分词后逐项传给程序。</summary>
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool Silent { get; set; }
    public bool RunAsAdmin { get; set; }
    /// <summary>空字符串表示没有快捷键。</summary>
    public string Hotkey { get; set; } = "";
    /// <summary>any | explorer | quickfind</summary>
    public string HotkeyScope { get; set; } = "any";

    [JsonIgnore]
    public bool UsesCurrentFolder =>
        Contains(Arguments, "{current_folder}") ||
        Contains(WorkingDirectory, "{current_folder}") ||
        Contains(Path, "{current_folder}");

    [JsonIgnore]
    public bool UsesQuery => Contains(Arguments, "{query}") || Contains(Path, "{query}");

    [JsonIgnore]
    public string Summary => (Enabled ? "" : "已停用 · ") + Keyword + "  " + Title;

    public CommandDefinition Clone() => new()
    {
        Enabled = Enabled,
        Keyword = Keyword,
        Title = Title,
        Path = Path,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        Silent = Silent,
        RunAsAdmin = RunAsAdmin,
        Hotkey = Hotkey,
        HotkeyScope = HotkeyScope,
    };

    /// <summary>清理首尾空白，并给缺失的标题一个可读默认值。</summary>
    public void Normalize()
    {
        Keyword = (Keyword ?? "").Trim();
        Title = (Title ?? "").Trim();
        Path = (Path ?? "").Trim();
        Arguments = (Arguments ?? "").Trim();
        WorkingDirectory = (WorkingDirectory ?? "").Trim();
        Hotkey = (Hotkey ?? "").Trim();
        HotkeyScope = HotkeyScope is "explorer" or "quickfind" ? HotkeyScope : "any";
        if (Title.Length == 0 && Keyword.Length > 0) Title = Keyword;
    }

    public static bool IsValidKeyword(string? keyword, out string error)
    {
        var k = (keyword ?? "").Trim();
        if (k.Length == 0)
        {
            error = "关键字不能为空";
            return false;
        }
        if (k.Length > 32)
        {
            error = "关键字最多 32 个字符";
            return false;
        }
        if (k.Any(char.IsWhiteSpace) || k.Contains(':'))
        {
            error = "关键字不能包含空格或冒号";
            return false;
        }
        error = "";
        return true;
    }

    private static bool Contains(string? value, string token)
        => (value ?? "").Contains(token, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Summary;
}

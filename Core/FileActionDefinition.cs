using System.IO;
using System.Text.Json.Serialization;

namespace QuickFind.Core;

/// <summary>结果右键菜单里的自定义文件动作。程序路径 + 参数模板，参数支持文件占位符。</summary>
public sealed class FileActionDefinition
{
    public bool Enabled { get; set; } = true;
    public string Title { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>支持 {path} / {folder} / {name} / {ext} / {current_folder}。</summary>
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool Silent { get; set; }
    public bool RunAsAdmin { get; set; }
    /// <summary>any | file | folder</summary>
    public string Target { get; set; } = "any";
    /// <summary>仅文件生效的扩展名过滤，分号或逗号分隔；空表示全部。</summary>
    public string Extensions { get; set; } = "";

    [JsonIgnore]
    public string TargetLabel => Target switch
    {
        "file" => "文件",
        "folder" => "文件夹",
        _ => "文件和文件夹"
    };

    [JsonIgnore]
    public string Summary => (Enabled ? "" : "已停用 · ") + Title
        + (Target == "any" ? "" : " · " + TargetLabel)
        + (Extensions.Trim().Length == 0 ? "" : " · " + Extensions.Trim());

    public FileActionDefinition Clone() => new()
    {
        Enabled = Enabled,
        Title = Title,
        Path = Path,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        Silent = Silent,
        RunAsAdmin = RunAsAdmin,
        Target = Target,
        Extensions = Extensions,
    };

    public void Normalize()
    {
        Title = (Title ?? "").Trim();
        Path = (Path ?? "").Trim();
        Arguments = (Arguments ?? "").Trim();
        WorkingDirectory = (WorkingDirectory ?? "").Trim();
        Extensions = (Extensions ?? "").Trim();
        Target = Target is "file" or "folder" ? Target : "any";
        if (Title.Length == 0 && Path.Length > 0)
        {
            try { Title = System.IO.Path.GetFileNameWithoutExtension(Path); }
            catch { Title = Path; }
        }
    }

    public bool IsValid(out string error)
    {
        Normalize();
        if (Title.Length == 0)
        {
            error = "动作名称不能为空";
            return false;
        }
        if (Path.Length == 0)
        {
            error = "程序路径不能为空";
            return false;
        }
        if (Arguments.Contains("{path}", StringComparison.OrdinalIgnoreCase) == false &&
            Arguments.Contains("{folder}", StringComparison.OrdinalIgnoreCase) == false &&
            Arguments.Contains("{name}", StringComparison.OrdinalIgnoreCase) == false &&
            Arguments.Contains("{ext}", StringComparison.OrdinalIgnoreCase) == false)
        {
            error = "参数里至少需要一个文件占位符：{path} / {folder} / {name} / {ext}";
            return false;
        }
        error = "";
        return true;
    }

    public bool Matches(string? path, bool isDir)
    {
        if (!Enabled) return false;
        if (Target == "file" && isDir) return false;
        if (Target == "folder" && !isDir) return false;
        if (isDir || Extensions.Length == 0) return true;

        string ext;
        try { ext = System.IO.Path.GetExtension(path ?? ""); }
        catch { return false; }
        if (ext.Length == 0) return false;

        foreach (var part in Extensions.Split([';', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            string wanted = part.Trim();
            if (wanted.Length == 0) continue;
            if (!wanted.StartsWith('.')) wanted = "." + wanted;
            if (string.Equals(wanted, ext, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public override string ToString() => Summary;
}

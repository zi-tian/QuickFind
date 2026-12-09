using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace QuickFind.Core;

public readonly record struct CommandExecutionResult(bool Ok, string Message, int ProcessId = 0);

/// <summary>
/// 自定义命令执行器。参数先按 Windows 命令行引号规则分词，再替换占位符，
/// 最后用 ArgumentList 逐项传给程序，避免把查询词拼成一条 shell 命令。
/// </summary>
public static class CommandExecutor
{
    public static CommandExecutionResult Run(
        CommandDefinition source,
        string query,
        string currentFolder,
        string fallbackDirectory,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var command = source.Clone();
        command.Normalize();
        if (!CommandDefinition.IsValidKeyword(command.Keyword, out string keywordError))
            return new(false, keywordError);
        if (command.Path.Length == 0)
            return new(false, "命令路径为空");

        string folder = (currentFolder ?? "").Trim();
        if (command.UsesCurrentFolder && folder.Length == 0)
            return new(false, "需要资源管理器当前文件夹，请从资源管理器唤起 QuickFind 后再试");

        string path = ExpandText(command.Path, query, folder, variables).Trim();
        if (path.Length == 0)
            return new(false, "命令路径为空");

        string workingDirectory = ExpandText(command.WorkingDirectory, query, folder, variables).Trim();
        if (workingDirectory.Length == 0)
            workingDirectory = folder.Length > 0 && Directory.Exists(folder)
                ? folder
                : fallbackDirectory;
        if (workingDirectory.Length == 0 || !Directory.Exists(workingDirectory))
            return new(false, "工作目录不存在：" + workingDirectory);

        var args = ExpandArguments(command.Arguments, query, folder, variables);
        string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        bool batch = extension is ".bat" or ".cmd";
        bool script = extension == ".ps1";

        try
        {
            ProcessStartInfo psi;
            if (script)
            {
                psi = new ProcessStartInfo("powershell.exe")
                {
                    WorkingDirectory = workingDirectory,
                    UseShellExecute = command.RunAsAdmin,
                };
                if (command.RunAsAdmin) psi.Verb = "runas";
                if (!command.RunAsAdmin)
                {
                    psi.CreateNoWindow = command.Silent;
                    psi.WindowStyle = command.Silent ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal;
                    psi.ArgumentList.Add("-NoProfile");
                    psi.ArgumentList.Add("-ExecutionPolicy");
                    psi.ArgumentList.Add("Bypass");
                    psi.ArgumentList.Add("-File");
                    psi.ArgumentList.Add(path);
                    foreach (var arg in args) psi.ArgumentList.Add(arg);
                }
                else
                {
                    var adminArgs = new List<string>
                    {
                        "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path
                    };
                    adminArgs.AddRange(args);
                    psi.Arguments = BuildCommandLine(adminArgs);
                    if (command.Silent) psi.WindowStyle = ProcessWindowStyle.Hidden;
                }
            }
            else if (batch)
            {
                string cmd = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                psi = new ProcessStartInfo(cmd)
                {
                    WorkingDirectory = workingDirectory,
                    UseShellExecute = command.RunAsAdmin,
                };
                if (command.RunAsAdmin) psi.Verb = "runas";
                if (!command.RunAsAdmin)
                {
                    psi.CreateNoWindow = command.Silent;
                    psi.WindowStyle = command.Silent ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal;
                    psi.ArgumentList.Add("/d");
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add(path);
                    foreach (var arg in args) psi.ArgumentList.Add(arg);
                }
                else
                {
                    var adminArgs = new List<string> { "/d", "/c", path };
                    adminArgs.AddRange(args);
                    psi.Arguments = BuildCommandLine(adminArgs);
                    if (command.Silent) psi.WindowStyle = ProcessWindowStyle.Hidden;
                }
            }
            else
            {
                psi = new ProcessStartInfo(path)
                {
                    WorkingDirectory = workingDirectory,
                    UseShellExecute = command.RunAsAdmin,
                };
                if (command.RunAsAdmin) psi.Verb = "runas";
                if (!command.RunAsAdmin)
                {
                    psi.CreateNoWindow = command.Silent;
                    psi.WindowStyle = command.Silent ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal;
                    foreach (var arg in args) psi.ArgumentList.Add(arg);
                }
                else
                {
                    psi.Arguments = BuildCommandLine(args);
                    if (command.Silent) psi.WindowStyle = ProcessWindowStyle.Hidden;
                }
            }

            var process = Process.Start(psi);
            return new(true, "", process?.Id ?? 0);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new(false, "已取消管理员授权");
        }
        catch (Exception ex)
        {
            return new(false, "命令启动失败：" + ex.Message);
        }
    }

    public static string ResolveWorkingDirectory(
        CommandDefinition command, string query, string currentFolder, string fallbackDirectory,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        string folder = (currentFolder ?? "").Trim();
        string dir = ExpandText(command.WorkingDirectory, query, folder, variables).Trim();
        if (dir.Length > 0) return dir;
        if (folder.Length > 0) return folder;
        return fallbackDirectory;
    }

    /// <summary>把参数模板按引号分词，再替换占位符。</summary>
    public static List<string> ExpandArguments(string template, string query, string currentFolder,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var result = new List<string>();
        foreach (var token in Split(template))
        {
            string value = ExpandText(token, query, currentFolder, variables);
            if (value.Length == 0 && IsPlaceholder(token))
                continue;
            result.Add(value);
        }
        return result;
    }

    public static string ExpandText(string? text, string query, string currentFolder,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string value = text
            .Replace("{query}", query ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{current_folder}", currentFolder ?? "", StringComparison.OrdinalIgnoreCase);
        if (variables is not null)
        {
            foreach (var pair in variables)
                value = value.Replace("{" + pair.Key + "}", pair.Value ?? "",
                    StringComparison.OrdinalIgnoreCase);
        }
        value = Environment.ExpandEnvironmentVariables(value);
        return value;
    }

    private static bool IsPlaceholder(string token)
    {
        var t = token.Trim();
        return t.Length >= 3 && t[0] == '{' && t[^1] == '}';
    }

    private static List<string> Split(string? template)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(template)) return tokens;

        var current = new StringBuilder();
        bool inQuotes = false;
        bool started = false;
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                started = true;
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (started)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    started = false;
                }
                continue;
            }
            if (c == '\\' && i + 1 < template.Length && template[i + 1] == '"')
            {
                current.Append('"');
                started = true;
                i++;
                continue;
            }
            current.Append(c);
            started = true;
        }
        if (started) tokens.Add(current.ToString());
        return tokens;
    }

    private static string BuildCommandLine(IReadOnlyList<string> args)
        => string.Join(" ", args.Select(Quote));

    /// <summary>Windows CreateProcess 参数转义规则，供 ShellExecute/runas 使用。</summary>
    private static string Quote(string value)
    {
        if (value.Length == 0) return "\"\"";
        if (!value.Any(ch => ch is ' ' or '\t' or '\n' or '\v' or '"')) return value;

        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
                continue;
            }
            sb.Append('\\', backslashes);
            backslashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }
}

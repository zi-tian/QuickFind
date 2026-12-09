using System.IO;

namespace QuickFind.Core;

/// <summary>搜索盘符范围的公共计算：可选盘符、卷标、容量。</summary>
public static class ScopeInfo
{
    public const double Gb = 1073741824.0;

    /// <summary>可从范围抽屉里选择的盘符：已索引的根目录 + 当前已挂载的本地/可移动磁盘。</summary>
    public static List<string> Drives(IEnumerable<string> roots)
    {
        var list = new List<string>();
        void Add(string? root)
        {
            try
            {
                var d = Path.GetPathRoot(root ?? "") ?? "";
                if (d.Length == 3 && d[1] == ':' && Directory.Exists(d)
                    && !list.Contains(d, StringComparer.OrdinalIgnoreCase))
                    list.Add(d);
            }
            catch { }
        }

        foreach (var root in roots) Add(root);

        try
        {
            foreach (var di in DriveInfo.GetDrives())
            {
                if (!di.IsReady) continue;
                if (di.DriveType is DriveType.Fixed or DriveType.Removable)
                    Add(di.RootDirectory.FullName);
            }
        }
        catch { }

        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    public static string Label(string drive)
        => drive.Length == 3 && drive[1] == ':' ? $"{char.ToUpperInvariant(drive[0])} 盘" : drive.TrimEnd('\\');

    /// <summary>卷标 + 盘符，和资源管理器一致：本地磁盘 (C:)、资料 (D:)。</summary>
    public static string Title(string drive)
    {
        if (drive.Length < 2) return drive;
        char letter = char.ToUpperInvariant(drive[0]);
        string vol = "";
        try
        {
            var di = new DriveInfo(drive);
            if (di.IsReady) vol = (di.VolumeLabel ?? "").Trim();
        }
        catch { }
        if (vol.Length == 0) vol = "本地磁盘";
        return $"{vol} ({letter}:)";
    }

    public static bool TrySpace(string root, out double totalGb, out double freeGb)
    {
        totalGb = 0;
        freeGb = 0;
        try
        {
            var di = new DriveInfo(root);
            if (!di.IsReady || di.TotalSize <= 0) return false;
            totalGb = di.TotalSize / Gb;
            freeGb = di.AvailableFreeSpace / Gb;
            return true;
        }
        catch { return false; }
    }
}

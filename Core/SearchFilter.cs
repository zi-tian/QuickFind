namespace QuickFind.Core;

public enum ResultKind
{
    All,
    Folder,
    File,
    Document,
    Picture,
    Video,
    Audio,
    App
}

public enum TimeRange
{
    Any,
    Day,
    Week,
    Month
}

public enum SizeRange
{
    Any,
    Small,   // < 1 MB
    Medium,  // 1 MB – 1 GB
    Large    // >= 1 GB
}

/// <summary>主窗左侧筛选栏的轻量筛选条件，不写进搜索词。</summary>
public readonly record struct SearchFilter(ResultKind Kind, TimeRange Time, SizeRange Size = SizeRange.Any)
{
    public static SearchFilter None => new(ResultKind.All, TimeRange.Any, SizeRange.Any);

    public bool IsActive => Kind != ResultKind.All || Time != TimeRange.Any || Size != SizeRange.Any;

    public bool MatchesKind(string? ext, bool isDir)
    {
        switch (Kind)
        {
            case ResultKind.All:
                return true;
            case ResultKind.Folder:
                return isDir;
            case ResultKind.File:
                return !isDir;
            case ResultKind.Document:
                return !isDir && FileKindSets.Doc.Contains(ext ?? "");
            case ResultKind.Picture:
                return !isDir && FileKindSets.Picture.Contains(ext ?? "");
            case ResultKind.Video:
                return !isDir && FileKindSets.Video.Contains(ext ?? "");
            case ResultKind.Audio:
                return !isDir && FileKindSets.Audio.Contains(ext ?? "");
            case ResultKind.App:
                return !isDir && FileKindSets.App.Contains(ext ?? "");
            default:
                return true;
        }
    }

    public bool MatchesTime(long mtimeTicks, long nowTicks)
    {
        if (Time == TimeRange.Any) return true;
        if (mtimeTicks <= 0) return false;
        long days = Time switch
        {
            TimeRange.Day => 1,
            TimeRange.Week => 7,
            TimeRange.Month => 30,
            _ => 0
        };
        return mtimeTicks >= nowTicks - TimeSpan.FromDays(days).Ticks;
    }

    public bool MatchesSize(long sizeBytes, bool isDir)
    {
        if (Size == SizeRange.Any) return true;
        if (isDir) return false;
        return Size switch
        {
            SizeRange.Small => sizeBytes < 1024L * 1024,
            SizeRange.Medium => sizeBytes >= 1024L * 1024 && sizeBytes < 1024L * 1024 * 1024,
            SizeRange.Large => sizeBytes >= 1024L * 1024 * 1024,
            _ => true
        };
    }
}

internal static class FileKindSets
{
    public static readonly HashSet<string> Doc = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".pdf", ".txt", ".rtf", ".md", ".odt", ".wps", ".epub",
        ".xls", ".xlsx", ".csv", ".ppt", ".pptx", ".odp"
    };

    public static readonly HashSet<string> Picture = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico", ".tif", ".tiff", ".heic"
    };

    public static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".rmvb", ".ts", ".mpg", ".mpeg"
    };

    public static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".wma", ".ape", ".opus"
    };

    public static readonly HashSet<string> App = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".exe", ".bat", ".cmd", ".url", ".ps1"
    };
}

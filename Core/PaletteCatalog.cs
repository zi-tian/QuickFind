using System.Windows.Media;

namespace QuickFind.Core;

/// <summary>调色盘里的一个精选配色。Accent 决定强调色，C1–C3 用于卡片预览。</summary>
public sealed class PalettePreset
{
    public PalettePreset(string id, string name, string group,
        string accent, string c1, string c2, string c3)
    {
        Id = id;
        Name = name;
        Group = group;
        Accent = accent;
        C1 = c1;
        C2 = c2;
        C3 = c3;
    }

    public string Id { get; }
    public string Name { get; }
    public string Group { get; }
    public string Accent { get; }
    public string C1 { get; }
    public string C2 { get; }
    public string C3 { get; }
}

/// <summary>内置调色盘。颜色只覆盖强调色与底色倾向，文字、圆角和图标仍沿用当前主题。</summary>
public static class PaletteCatalog
{
    public const string CustomId = "custom";
    public const string DefaultAccent = "#4D8DFF";

    public static readonly PalettePreset[] All =
    {
        new("fresh-white", "极简白", "精品尝鲜", "#4D8DFF", "#FBFCFE", "#E8EEF6", "#D2DCEA"),
        new("fresh-blue", "经典蓝", "精品尝鲜", "#2F6BFF", "#E4ECFF", "#8FB2FF", "#3D74F0"),
        new("fresh-sea", "地海蔚蓝", "精品尝鲜", "#1E9BB8", "#DDF5F8", "#75CEE0", "#2398B2"),
        new("fresh-sakura", "樱语红粉", "精品尝鲜", "#E06093", "#FFE6EF", "#F4A1BF", "#DD6392"),
        new("fresh-spring", "触手生春", "精品尝鲜", "#3FAE7C", "#E2F8EA", "#8AD9AE", "#3FAE7C"),

        new("ink-gold", "典雅金", "水墨国风", "#A9823F", "#FAF3E1", "#DEC486", "#A9823F"),
        new("ink-lilac", "丁香紫", "水墨国风", "#8E72C9", "#F1EBFC", "#C4B1EC", "#8E72C9"),
        new("ink-bean", "芸豆青", "水墨国风", "#6F9487", "#E9F2EE", "#B0C8BE", "#6F9487"),
        new("ink-cinnabar", "辰砂色", "水墨国风", "#B34F45", "#FAE7E2", "#DE968A", "#B34F45"),

        new("mystic-orange", "心想事橙", "神秘美学", "#D97B3F", "#FDF0E2", "#F4B782", "#D97B3F"),
        new("mystic-green", "不再焦绿", "神秘美学", "#7FA84E", "#F0F7E1", "#C0D88A", "#7FA84E"),
        new("mystic-blue", "蓝以为情", "神秘美学", "#3D86C6", "#E5F2FB", "#91C4E7", "#3D86C6"),
        new("mystic-purple", "紫属于你", "神秘美学", "#7C63B8", "#F0EAFB", "#BAA7E5", "#7C63B8"),
    };

    public static PalettePreset? Find(string? id)
        => string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public static bool IsKnown(string? id)
        => string.Equals(id, CustomId, StringComparison.OrdinalIgnoreCase) || Find(id) is not null;

    public static Color Parse(string hex)
        => ColorConverter.ConvertFromString(hex) is Color c ? c : Colors.Transparent;

    public static bool TryParseHex(string? text, out Color color)
    {
        color = Colors.Transparent;
        var value = (text ?? "").Trim();
        if (value.Length == 0) return false;
        if (!value.StartsWith('#')) value = "#" + value;
        if (value.Length is not (4 or 7 or 9)) return false;
        try
        {
            if (ColorConverter.ConvertFromString(value) is not Color parsed) return false;
            color = parsed;
            return parsed.A > 0;
        }
        catch
        {
            return false;
        }
    }
}

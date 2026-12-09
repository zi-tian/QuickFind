using System.Windows.Input;

namespace QuickFind.Core;

/// <summary>
/// 自定义快捷键的编解码：存成 "ctrl+alt+0x51" 这种可读又可还原的形式。
/// </summary>
public static class HotkeySpec
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    public static string Build(ModifierKeys mods, int vk)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("win");
        parts.Add("0x" + vk.ToString("x2"));
        return string.Join("+", parts);
    }

    public static uint ModFlags(string spec)
    {
        uint f = 0;
        foreach (var p in spec.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (p.Trim().ToLowerInvariant())
            {
                case "ctrl": f |= ModControl; break;
                case "alt": f |= ModAlt; break;
                case "shift": f |= ModShift; break;
                case "win": f |= ModWin; break;
            }
        }
        return f;
    }

    public static bool TryParse(string spec, out uint modifiers, out int vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(spec)) return false;
        var parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        var last = parts[^1].Trim();
        if (!last.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return false;
        if (!int.TryParse(last[2..], System.Globalization.NumberStyles.HexNumber, null, out vk)) return false;
        if (vk is < 0x08 or > 0xFE) return false;
        modifiers = ModFlags(spec);
        // 单键（无修饰）只接受 F1–F24，避免抢走正常输入
        if (modifiers == 0 && !(vk >= 0x70 && vk <= 0x87)) return false;
        return true;
    }

    public static bool IsValid(string spec) => TryParse(spec, out _, out _);

    /// <summary>把 VK 还原成显示文本，如 Ctrl + Alt + Q。</summary>
    public static string Display(string spec)
    {
        if (!TryParse(spec, out var mods, out var vk)) return "未设置";
        var parts = new List<string>();
        if ((mods & ModControl) != 0) parts.Add("Ctrl");
        if ((mods & ModAlt) != 0) parts.Add("Alt");
        if ((mods & ModShift) != 0) parts.Add("Shift");
        if ((mods & ModWin) != 0) parts.Add("Win");
        parts.Add(KeyName(vk));
        return string.Join(" + ", parts);
    }

    public static string ShortDisplay(string spec)
    {
        var full = Display(spec);
        return full == "未设置" ? full : full.Replace(" + ", "+");
    }

    private static string KeyName(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        return vk switch
        {
            0x20 => "Space",
            0x0D => "Enter",
            0x1B => "Esc",
            0x09 => "Tab",
            0x08 => "Backspace",
            0x2E => "Delete",
            0x25 => "←",
            0x27 => "→",
            0x26 => "↑",
            0x28 => "↓",
            _ => KeyInterop.KeyFromVirtualKey(vk).ToString()
        };
    }
}

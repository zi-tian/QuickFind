using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace QuickFind.Core;

/// <summary>
/// 主题：深色 / 浅色 / Win11 / 午夜 / 暖沙 / 跟随系统。
/// 颜色统一走 Application 资源，切换时整表替换；午夜、暖沙与 Win11 在基础亮度上覆盖若干键。
/// </summary>
public static class ThemeService
{
    public static event Action? Changed;

    public static bool IsDark { get; private set; } = true;

    /// <summary>当前主题 id（跟随系统时仍保留 "system"）。</summary>
    public static string Current { get; private set; } = "system";

    public static readonly (string Id, string Name)[] Themes =
    {
        ("dark", "深色"),
        ("light", "浅色"),
        ("win11", "Win11"),
        ("midnight", "午夜"),
        ("sand", "暖沙"),
        ("system", "跟随系统"),
    };

    private static readonly (string Key, string Dark, string Light)[] BasePalette =
    {
        ("BgBrush", "#16171B", "#F4F6FA"),
        ("PanelBrush", "#1B1D23", "#FFFFFF"),
        ("PanelBorderBrush", "#232630", "#E3E7F0"),
        ("WindowBorderBrush", "#2A2D35", "#D9DFE9"),
        ("LineBrush", "#2B2E36", "#E4E8EF"),
        ("DividerBrush", "#262A33", "#E7EBF2"),
        ("TitleBarBrush", "#1A1C21", "#F7F9FC"),
        ("TextBrush", "#ECEFF3", "#1A1F29"),
        ("SubBrush", "#8B929E", "#5D6675"),
        ("MutedBrush", "#737A87", "#6B7484"),
        ("FaintBrush", "#6B727E", "#98A1B0"),
        ("IconBrush", "#98A1AE", "#7C8698"),
        ("AccentBrush", "#4D8DFF", "#2E6BE6"),
        ("AccentTextBrush", "#8CBBFF", "#2456C4"),
        ("AccentSoftBrush", "#22304B", "#E4EDFC"),
        ("HoverBrush", "#1F2229", "#F0F3F9"),
        ("ListHoverBrush", "#22252C", "#F5F7FB"),
        ("SelBrush", "#22304B", "#E7EFFD"),
        ("PressedBrush", "#1A1D24", "#E6EBF4"),
        ("PillBgBrush", "#23262E", "#EDF1F7"),
        ("PillHoverBrush", "#2C303A", "#E2E8F1"),
        ("PillPressedBrush", "#1B1E25", "#D8DFEA"),
        ("ChipBrush", "#20232B", "#EEF2F9"),
        ("ChipBorderBrush", "#2F333D", "#DCE3EE"),
        ("QueryTokenFilterBgBrush", "#1B2C44", "#E8F1FC"),
        ("QueryTokenFilterTextBrush", "#8CBBFF", "#1F5FAE"),
        ("QueryTokenWebBgBrush", "#12332D", "#E4F5F0"),
        ("QueryTokenWebTextBrush", "#6FD6C0", "#0D6E5B"),
        ("QueryTokenCommandBgBrush", "#3A2A16", "#FFF0DC"),
        ("QueryTokenCommandTextBrush", "#F0B76A", "#8A5200"),
        ("QueryTokenDirBgBrush", "#2A2340", "#F0EBFF"),
        ("QueryTokenDirTextBrush", "#C0ADFF", "#5A41B5"),
        ("EmptyCircleBrush", "#1E2431", "#E6EEFB"),
        ("MenuBgBrush", "#17191E", "#FFFFFF"),
        ("MenuBorderBrush", "#2E323B", "#DDE3EC"),
        ("DangerBrush", "#FF8A8E", "#C42B1C"),
        ("DangerBgBrush", "#31181B", "#FDECEC"),
        ("OnlineDotBrush", "#3DD68C", "#12A150"),
        ("SelectionBrush", "#2C4370", "#C9DCF7"),
        ("ScrollThumbBrush", "#3A3F4A", "#C4CCDA"),
        ("ControlBorderBrush", "#3A3F4A", "#CBD3E0"),
        ("ControlHoverBrush", "#5D6472", "#A9B4C6"),
        ("DialogFrameBrush", "#4A5362", "#9AA6B8"),
        // 玻璃底板：半透明，让 DWM 的 Mica 背景透上来；系统不支持时回落到 BgBrush
        ("PrimaryBrush", "#2E62C9", "#2E62C9"),
        ("PrimaryHoverBrush", "#3C74E2", "#3C74E2"),
        ("PrimaryPressedBrush", "#2554B0", "#2554B0"),
        ("GlassBrush", "#FE121317", "#FEF9FAFC"),
        ("GlassPanelBrush", "#FE121317", "#FEFBFCFE"),
    };

    private static readonly Dictionary<string, (bool Dark, (string Key, string Hex)[] Colors)> Variants = new()
    {
        ["midnight"] = (true, new[]
        {
            ("BgBrush", "#0C1320"),
            ("PanelBrush", "#111A29"),
            ("PanelBorderBrush", "#1B2638"),
            ("WindowBorderBrush", "#233149"),
            ("LineBrush", "#1A2435"),
            ("DividerBrush", "#18202F"),
            ("TitleBarBrush", "#0E1624"),
            ("TextBrush", "#E7EDF8"),
            ("SubBrush", "#8E9CB4"),
            ("MutedBrush", "#6C7A92"),
            ("FaintBrush", "#5D6A80"),
            ("IconBrush", "#93A2BB"),
            ("AccentBrush", "#6AA6FF"),
            ("AccentTextBrush", "#A8CBFF"),
            ("AccentSoftBrush", "#16263F"),
            ("HoverBrush", "#16202F"),
            ("ListHoverBrush", "#182434"),
            ("SelBrush", "#1A2C4A"),
            ("PressedBrush", "#131C2A"),
            ("PillBgBrush", "#16202E"),
            ("PillHoverBrush", "#1D2938"),
            ("PillPressedBrush", "#121B27"),
            ("ChipBrush", "#131D2B"),
            ("ChipBorderBrush", "#233149"),
            ("EmptyCircleBrush", "#142033"),
            ("MenuBgBrush", "#0F1826"),
            ("MenuBorderBrush", "#233149"),
            ("SelectionBrush", "#24406B"),
            ("ScrollThumbBrush", "#2A3A52"),
            ("ControlBorderBrush", "#2A3A52"),
            ("ControlHoverBrush", "#43546E"),
            ("DialogFrameBrush", "#35465F"),
            ("OnlineDotBrush", "#4ADE9B"),
            ("PrimaryBrush", "#3C6FD8"),
            ("PrimaryHoverBrush", "#4C82EE"),
            ("PrimaryPressedBrush", "#2E55AD"),
            ("GlassBrush", "#FE0A111C"),
            ("GlassPanelBrush", "#FE0A111C"),
        }),
        ["sand"] = (false, new[]
        {
            ("BgBrush", "#F7F2E9"),
            ("PanelBrush", "#FFFDF9"),
            ("PanelBorderBrush", "#E8DECC"),
            ("WindowBorderBrush", "#E2D6C1"),
            ("LineBrush", "#E7DDCB"),
            ("DividerBrush", "#EBE2D2"),
            ("TitleBarBrush", "#FBF6EC"),
            ("TextBrush", "#2B2418"),
            ("SubBrush", "#6B5E48"),
            ("MutedBrush", "#8C7F68"),
            ("FaintBrush", "#9B8F7A"),
            ("IconBrush", "#857963"),
            ("AccentBrush", "#B1663A"),
            ("AccentTextBrush", "#8A4A24"),
            ("AccentSoftBrush", "#F4E5D5"),
            ("HoverBrush", "#F4ECDF"),
            ("ListHoverBrush", "#F7F0E4"),
            ("SelBrush", "#F6E7D4"),
            ("PressedBrush", "#EFE4D2"),
            ("PillBgBrush", "#F2EADB"),
            ("PillHoverBrush", "#EADFCB"),
            ("PillPressedBrush", "#E2D6C0"),
            ("ChipBrush", "#F4ECDD"),
            ("ChipBorderBrush", "#E4D8C3"),
            ("EmptyCircleBrush", "#F6EBD9"),
            ("MenuBgBrush", "#FFFDF9"),
            ("MenuBorderBrush", "#E4D8C3"),
            ("DangerBrush", "#B23A2B"),
            ("DangerBgBrush", "#FBE9E6"),
            ("OnlineDotBrush", "#2E9E6B"),
            ("SelectionBrush", "#EBD3B6"),
            ("ScrollThumbBrush", "#D8C9AE"),
            ("ControlBorderBrush", "#D8C9AE"),
            ("ControlHoverBrush", "#B8A587"),
            ("DialogFrameBrush", "#B3A18A"),
            ("PrimaryBrush", "#B1663A"),
            ("PrimaryHoverBrush", "#C0764A"),
            ("PrimaryPressedBrush", "#8F4F27"),
            ("GlassBrush", "#FEFBF6ED"),
            ("GlassPanelBrush", "#FEFBF6ED"),
        }),
    };

    // Windows 11 原生观感：近中性灰底、白色卡片、系统蓝强调色、8px 圆角。
    private static readonly (string Key, string Hex)[] Win11Light =
    {
        ("BgBrush", "#F3F3F3"),
        ("PanelBrush", "#FFFFFF"),
        ("PanelBorderBrush", "#E5E5E5"),
        ("WindowBorderBrush", "#E0E0E0"),
        ("LineBrush", "#EBEBEB"),
        ("DividerBrush", "#E8E8E8"),
        ("TitleBarBrush", "#F3F3F3"),
        ("TextBrush", "#1B1B1B"),
        ("SubBrush", "#5C5C5C"),
        ("MutedBrush", "#6E6E6E"),
        ("FaintBrush", "#8B8B8B"),
        ("IconBrush", "#5F5F5F"),
        ("AccentBrush", "#0067C0"),
        ("AccentTextBrush", "#005FB8"),
        ("AccentSoftBrush", "#E5F1FB"),
        ("HoverBrush", "#F7F7F7"),
        ("ListHoverBrush", "#F7F7F7"),
        ("SelBrush", "#E5F1FB"),
        ("PressedBrush", "#EDEDED"),
        ("PillBgBrush", "#FBFBFB"),
        ("PillHoverBrush", "#F3F3F3"),
        ("PillPressedBrush", "#EBEBEB"),
        ("ChipBrush", "#F5F5F5"),
        ("ChipBorderBrush", "#E3E3E3"),
        ("EmptyCircleBrush", "#EAF4FC"),
        ("MenuBgBrush", "#F9F9F9"),
        ("MenuBorderBrush", "#E5E5E5"),
        ("DangerBrush", "#C42B1C"),
        ("DangerBgBrush", "#FDECEC"),
        ("OnlineDotBrush", "#0F7B0F"),
        ("SelectionBrush", "#CCE4F7"),
        ("ScrollThumbBrush", "#C6C6C6"),
        ("ControlBorderBrush", "#D1D1D1"),
        ("ControlHoverBrush", "#A6A6A6"),
        ("DialogFrameBrush", "#C8C8C8"),
        ("PrimaryBrush", "#0067C0"),
        ("PrimaryHoverBrush", "#1975C5"),
        ("PrimaryPressedBrush", "#005FB8"),
        ("GlassBrush", "#FEF3F3F3"),
        ("GlassPanelBrush", "#FEFBFBFB"),
    };

    private static readonly (string Key, string Hex)[] Win11Dark =
    {
        ("BgBrush", "#202020"),
        ("PanelBrush", "#272727"),
        ("PanelBorderBrush", "#3A3A3A"),
        ("WindowBorderBrush", "#3A3A3A"),
        ("LineBrush", "#333333"),
        ("DividerBrush", "#333333"),
        ("TitleBarBrush", "#202020"),
        ("TextBrush", "#FFFFFF"),
        ("SubBrush", "#C5C5C5"),
        ("MutedBrush", "#A0A0A0"),
        ("FaintBrush", "#8A8A8A"),
        ("IconBrush", "#C5C5C5"),
        ("AccentBrush", "#60CDFF"),
        ("AccentTextBrush", "#60CDFF"),
        ("AccentSoftBrush", "#1F3A4A"),
        ("HoverBrush", "#2D2D2D"),
        ("ListHoverBrush", "#2D2D2D"),
        ("SelBrush", "#243A4D"),
        ("PressedBrush", "#333333"),
        ("PillBgBrush", "#2D2D2D"),
        ("PillHoverBrush", "#333333"),
        ("PillPressedBrush", "#282828"),
        ("ChipBrush", "#2D2D2D"),
        ("ChipBorderBrush", "#3A3A3A"),
        ("EmptyCircleBrush", "#20303C"),
        ("MenuBgBrush", "#2C2C2C"),
        ("MenuBorderBrush", "#3A3A3A"),
        ("DangerBrush", "#FF99A4"),
        ("DangerBgBrush", "#3B1F22"),
        ("OnlineDotBrush", "#6CCB5F"),
        ("SelectionBrush", "#264F6B"),
        ("ScrollThumbBrush", "#5A5A5A"),
        ("ControlBorderBrush", "#4A4A4A"),
        ("ControlHoverBrush", "#6B6B6B"),
        ("DialogFrameBrush", "#4A4A4A"),
        ("PrimaryBrush", "#0F6CBD"),
        ("PrimaryHoverBrush", "#1A7FD4"),
        ("PrimaryPressedBrush", "#0D5A9E"),
        ("GlassBrush", "#FE202020"),
        ("GlassPanelBrush", "#FE202020"),
    };

    public static void Apply(string mode, string? paletteId = null, string? customColor = null)
    {
        Current = mode;
        bool win11 = mode == "win11";
        bool dark = win11
            ? !SystemUsesLightTheme()
            : mode switch
            {
                "light" => false,
                "dark" => true,
                "midnight" => true,
                "sand" => false,
                _ => !SystemUsesLightTheme()
            };
        IsDark = dark;

        var res = Application.Current?.Resources;
        if (res == null) return;

        foreach (var (key, darkHex, lightHex) in BasePalette)
        {
            if (ColorConverter.ConvertFromString(dark ? darkHex : lightHex) is Color color)
                res[key] = new SolidColorBrush(color);
        }

        if (win11)
        {
            ApplyColors(res, dark ? Win11Dark : Win11Light);
        }
        else if (Variants.TryGetValue(mode, out var variant))
        {
            ApplyColors(res, variant.Colors);
        }

        // 调色盘只改变强调色与表面色温，不覆盖字体、圆角和图标。
        if (string.Equals(paletteId, PaletteCatalog.CustomId, StringComparison.OrdinalIgnoreCase))
        {
            if (PaletteCatalog.TryParseHex(customColor, out var custom))
                ApplyAccent(res, custom, dark);
        }
        else if (PaletteCatalog.Find(paletteId) is { } preset)
        {
            ApplyAccent(res, PaletteCatalog.Parse(preset.Accent), dark);
        }

        // Win11 的关闭按钮平时是中性图标，悬停才变红；其他主题保持红色。
        res["CloseGlyphBrush"] = win11 ? res["IconBrush"] : res["DangerBrush"];

        // Win11 用 Segoe UI Variable + 8px 窗口/卡片圆角，其余主题保持原字体与 12px。
        res["UiFontFamily"] = new FontFamily(
            win11 ? "Segoe UI Variable Text, Microsoft YaHei UI" : "Microsoft YaHei UI");
        res["WindowCornerRadius"] = new CornerRadius(win11 ? 8 : 12);
        res["PanelCornerRadius"] = new CornerRadius(win11 ? 8 : 12);

        Changed?.Invoke();
    }

    private static void ApplyColors(ResourceDictionary res, (string Key, string Hex)[] colors)
    {
        foreach (var (key, hex) in colors)
        {
            if (ColorConverter.ConvertFromString(hex) is Color color)
                res[key] = new SolidColorBrush(color);
        }
    }

    /// <summary>
    /// 把选中的强调色揉进当前底色：浅色模式只做很轻的染色，深色模式提高一点融合比例。
    /// 文字色不跟着变，保证所有预设和自选色都有稳定对比度。
    /// </summary>
    private static void ApplyAccent(ResourceDictionary res, Color accent, bool dark)
    {
        if (accent.A == 0) return;

        Color bg = GetColor(res, "BgBrush", dark ? Color.FromRgb(0x16, 0x17, 0x1B) : Color.FromRgb(0xF4, 0xF6, 0xFA));
        Color panel = GetColor(res, "PanelBrush", dark ? Color.FromRgb(0x1B, 0x1D, 0x23) : Colors.White);
        Color title = GetColor(res, "TitleBarBrush", bg);
        Color line = GetColor(res, "LineBrush", dark ? Color.FromRgb(0x2B, 0x2E, 0x36) : Color.FromRgb(0xE4, 0xE8, 0xEF));
        Color hover = GetColor(res, "HoverBrush", bg);
        Color pressed = GetColor(res, "PressedBrush", bg);
        Color chip = GetColor(res, "ChipBrush", panel);
        Color menu = GetColor(res, "MenuBgBrush", panel);

        double onBg = dark ? 0.10 : 0.035;
        double onPanel = dark ? 0.055 : 0.018;
        double onLine = dark ? 0.16 : 0.10;

        res["BgBrush"] = Brush(Mix(bg, accent, onBg));
        res["PanelBrush"] = Brush(Mix(panel, accent, onPanel));
        res["TitleBarBrush"] = Brush(Mix(title, accent, dark ? 0.08 : 0.025));
        res["PanelBorderBrush"] = Brush(Mix(GetColor(res, "PanelBorderBrush", line), accent, dark ? 0.18 : 0.13));
        res["WindowBorderBrush"] = Brush(Mix(GetColor(res, "WindowBorderBrush", line), accent, dark ? 0.22 : 0.16));
        res["LineBrush"] = Brush(Mix(line, accent, onLine));
        res["DividerBrush"] = Brush(Mix(GetColor(res, "DividerBrush", line), accent, dark ? 0.12 : 0.08));
        res["HoverBrush"] = Brush(Mix(hover, accent, dark ? 0.18 : 0.06));
        res["ListHoverBrush"] = Brush(Mix(GetColor(res, "ListHoverBrush", hover), accent, dark ? 0.16 : 0.045));
        res["PressedBrush"] = Brush(Mix(pressed, accent, dark ? 0.22 : 0.08));
        res["PillBgBrush"] = Brush(Mix(GetColor(res, "PillBgBrush", chip), accent, dark ? 0.14 : 0.06));
        res["PillHoverBrush"] = Brush(Mix(GetColor(res, "PillHoverBrush", chip), accent, dark ? 0.20 : 0.09));
        res["PillPressedBrush"] = Brush(Mix(GetColor(res, "PillPressedBrush", chip), accent, dark ? 0.12 : 0.05));
        res["ChipBrush"] = Brush(Mix(chip, accent, dark ? 0.10 : 0.045));
        res["ChipBorderBrush"] = Brush(Mix(GetColor(res, "ChipBorderBrush", line), accent, dark ? 0.20 : 0.13));
        res["MenuBgBrush"] = Brush(Mix(menu, accent, dark ? 0.08 : 0.02));
        res["MenuBorderBrush"] = Brush(Mix(GetColor(res, "MenuBorderBrush", line), accent, dark ? 0.22 : 0.14));
        res["EmptyCircleBrush"] = Brush(Mix(GetColor(res, "EmptyCircleBrush", bg), accent, dark ? 0.22 : 0.10));
        res["ScrollThumbBrush"] = Brush(Mix(GetColor(res, "ScrollThumbBrush", line), accent, dark ? 0.22 : 0.18));
        res["ControlBorderBrush"] = Brush(Mix(GetColor(res, "ControlBorderBrush", line), accent, dark ? 0.22 : 0.16));
        res["ControlHoverBrush"] = Brush(Mix(GetColor(res, "ControlHoverBrush", line), accent, dark ? 0.26 : 0.22));
        res["DialogFrameBrush"] = Brush(Mix(GetColor(res, "DialogFrameBrush", line), accent, dark ? 0.24 : 0.16));

        // 强调色本身与它的软背景、选中态。
        res["AccentBrush"] = Brush(accent);
        res["AccentTextBrush"] = Brush(dark ? Lighten(accent, 0.38) : Darken(accent, 0.24));
        res["AccentSoftBrush"] = Brush(Mix(bg, accent, dark ? 0.30 : 0.13));
        res["SelBrush"] = Brush(Mix(bg, accent, dark ? 0.34 : 0.16));
        res["SelectionBrush"] = Brush(Mix(bg, accent, dark ? 0.46 : 0.28));
        res["PrimaryBrush"] = Brush(accent);
        res["PrimaryHoverBrush"] = Brush(dark ? Lighten(accent, 0.10) : Lighten(accent, 0.07));
        res["PrimaryPressedBrush"] = Brush(Darken(accent, 0.15));

        // 玻璃底板保持原有透明度，只换 RGB，避免把窗口染成实心。
        res["GlassBrush"] = Brush(WithAlpha(Mix(bg, accent, dark ? 0.06 : 0.02), 0xFE));
        res["GlassPanelBrush"] = Brush(WithAlpha(Mix(panel, accent, dark ? 0.05 : 0.015), 0xFE));
    }

    private static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color GetColor(ResourceDictionary res, string key, Color fallback)
        => res[key] is SolidColorBrush brush ? brush.Color : fallback;

    private static Color Mix(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            0xFF,
            (byte)Math.Round(a.R + (b.R - a.R) * amount),
            (byte)Math.Round(a.G + (b.G - a.G) * amount),
            (byte)Math.Round(a.B + (b.B - a.B) * amount));
    }

    private static Color Darken(Color c, double amount) => Mix(c, Colors.Black, amount);

    private static Color Lighten(Color c, double amount) => Mix(c, Colors.White, amount);

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }
}

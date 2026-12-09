using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using QuickFind.Core;
using QuickFind.Platform;

namespace QuickFind;

public partial class SettingsWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out WinRect rect);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const int WM_NCHITTEST = 0x0084;
    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left, Top, Right, Bottom; }

    private readonly App _app;
    private readonly ObservableCollection<string> _roots = new();
    private readonly ObservableCollection<string> _excludes = new();
    private readonly ObservableCollection<CommandDefinition> _commands = new();
    private readonly ObservableCollection<FileActionDefinition> _actions = new();
    private FileActionDefinition? _editingAction;
    private bool _syncingAction;
    private readonly ObservableCollection<WebSearchDefinition> _webSearches = new();
    private WebSearchDefinition? _editingWebSearch;
    private bool _syncingWebSearch;
    private string _pendingHotkey = "ctrl+alt+0x4b";
    private bool _capturing;
    private bool _saved;
    private CommandDefinition? _editingCommand;
    private bool _syncingCommand;
    private bool _capturingCommandHotkey;
    private string _pendingCommandHotkey = "";
    private string _pickedPalette = "";
    private string _customAccent = PaletteCatalog.DefaultAccent;
    private double _hue = 210;
    private double _sat = 0.62;
    private double _val = 0.90;
    private bool _colorDraggingField;
    private bool _colorDraggingHue;
    private bool _updatingColor;
    private readonly List<(string Id, Border Card, TextBlock Check, bool Light)> _paletteCards = new();

    public SettingsWindow(App app)
    {
        InitializeComponent();
        _app = app;
        RootsList.ItemsSource = _roots;
        ExcludesList.ItemsSource = _excludes;
        CommandsList.ItemsSource = _commands;
        ActionsList.ItemsSource = _actions;
        WebSearchesList.ItemsSource = _webSearches;
        LoadSettings();
        BuildPaletteCards();
        RestoreWindowSize();

        SourceInitialized += (_, __) =>
        {
            GlassEffects.Apply(this, RootCard, ThemeService.IsDark, "GlassPanelBrush");
            if (PresentationSource.FromVisual(this) is HwndSource source)
                source.AddHook(WndProc);
        };
        ThemeService.Changed += OnThemeChanged;
        _app.IndexUpdated += OnIndexUpdated;
        Closed += (_, __) =>
        {
            ThemeService.Changed -= OnThemeChanged;
            _app.IndexUpdated -= OnIndexUpdated;
            if (!_saved) ThemeService.Apply(_app.Settings.Theme, _app.Settings.Palette, _app.Settings.CustomAccent);
            if (!_saved) IconTheme.Apply(_app.Settings.IconTheme);
        };

        Loaded += (_, __) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            RootCard.Opacity = 0;
            CardSlide.Y = 10;
            CardScale.ScaleX = 0.985;
            CardScale.ScaleY = 0.985;
            RootCard.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            CardSlide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            UpdateBarBubble();
        };
    }

    private void OnThemeChanged()
        => Dispatcher.BeginInvoke(new Action(() => GlassEffects.Apply(this, RootCard, ThemeService.IsDark, "GlassPanelBrush")));

    private void OnIndexUpdated()
        => Dispatcher.BeginInvoke(new Action(UpdateSideStats));

    private void UpdateSideStats()
    {
        long total = _app.Searcher.Total;
        SideStats.Text = total > 0 ? $"索引 {total:N0} 项" : "索引 · 加载中…";
        IndexStatLine.Text = total > 0 ? $"当前索引 {total:N0} 项" : "当前索引 · 加载中…";
    }

    private void RestoreWindowSize()
    {
        var s = _app.Settings;
        // 高 DPI 下 880×860 会超出可用工作区，设置窗必须始终能被完整看到。
        double maxWidth = Math.Max(680, SystemParameters.WorkArea.Width - 24);
        double maxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 24);
        MinWidth = Math.Min(700, maxWidth);
        MinHeight = Math.Min(460, maxHeight);
        double width = s.SettingsWidth > 0 ? s.SettingsWidth : 880;
        double height = s.SettingsHeight > 0 ? s.SettingsHeight : 720;
        Width = Math.Clamp(width, MinWidth, maxWidth);
        Height = Math.Clamp(height, MinHeight, maxHeight);
    }

    private void LoadSettings()
    {
        var s = _app.Settings;
        IconTheme.Apply(s.IconTheme);
        RbThemeDark.IsChecked = s.Theme == "dark";
        RbThemeLight.IsChecked = s.Theme == "light";
        RbThemeWin11.IsChecked = s.Theme == "win11";
        RbThemeMidnight.IsChecked = s.Theme == "midnight";
        RbThemeSand.IsChecked = s.Theme == "sand";
        RbThemeSystem.IsChecked = s.Theme == "system";
        _pickedPalette = s.Palette;
        _customAccent = s.CustomAccent;
        if (PaletteCatalog.TryParseHex(_customAccent, out var custom))
            SetCustomColorState(custom);
        UpdatePaletteSelection();
        RbIconNative.IsChecked = s.IconTheme == IconTheme.Native;
        RbIconHero.IsChecked = s.IconTheme is IconTheme.Heroicons or "heroicons-solid";
        RbIconLucide.IsChecked = s.IconTheme == IconTheme.Lucide;
        RbIconPhosphor.IsChecked = s.IconTheme == IconTheme.Phosphor;
        UpdateIconPackPreview();
        RbTagChinese.IsChecked = s.QueryTokenDisplay == "chinese";
        RbTagEnglish.IsChecked = s.QueryTokenDisplay == "english";
        RbTagIcon.IsChecked = s.QueryTokenDisplay == "icon";
        RbDouble.IsChecked = s.Hotkey == "double_ctrl";
        RbAlt.IsChecked = s.Hotkey == "alt_space";
        RbBoth.IsChecked = s.Hotkey == "both";
        RbCustom.IsChecked = s.Hotkey == "custom";
        _pendingHotkey = string.IsNullOrWhiteSpace(s.CustomHotkey) ? "ctrl+alt+0x4b" : s.CustomHotkey;
        HotkeyBox.Text = HotkeySpec.Display(_pendingHotkey);
        HotkeyBox.IsEnabled = s.Hotkey == "custom";
        HotkeyBox.Opacity = HotkeyBox.IsEnabled ? 1 : 0.5;
        MaxBox.Text = s.MaxResults.ToString();
        ChkStartup.IsChecked = s.StartWithWindows;
        ChkAutoHide.IsChecked = s.AutoHide;
        ChkExplorerDirect.IsChecked = s.ExplorerDirectCommands;
        ChkExplorerInline.IsChecked = s.ExplorerInlineSearch;
        ChkDialogSearch.IsChecked = s.DialogSearch;
        ChkAutoJump.IsChecked = s.AutoJumpExplorer;
        RbStyleBar.IsChecked = s.DialogBarStyle != "drawer";
        RbStyleDrawer.IsChecked = s.DialogBarStyle == "drawer";
        RbSideBottom.IsChecked = s.DialogBarSide == "bottom";
        RbSideTop.IsChecked = s.DialogBarSide == "top";
        RbSideLeft.IsChecked = s.DialogBarSide == "left";
        RbSideRight.IsChecked = s.DialogBarSide == "right";
        RbAlignStart.IsChecked = s.DialogBarAlign == "start";
        RbAlignCenter.IsChecked = s.DialogBarAlign == "center";
        RbAlignEnd.IsChecked = s.DialogBarAlign == "end";
        UpdateBarSideUi();
        _customPx = Math.Clamp(s.DialogBarCustomWidth, 300, 1000);
        _customPct = Math.Clamp(s.DialogBarCustomPercent, 20, 100);
        _sideWidth = Math.Clamp(s.DialogBarSideWidth, 280, 480);
        _syncingSideWidth = true;
        SideWidthSlider.Value = _sideWidth;
        SideWidthBox.Text = _sideWidth.ToString();
        _syncingSideWidth = false;
        UpdateAlignPreview();
        bool barPctMode = s.DialogBarCustomMode == "percent";
        switch (s.DialogBarWidth)
        {
            case "short": _customPx = 480; break;
            case "medium": _customPx = 600; break;
            case "long": _customPx = 720; break;
            case "full": _customPct = 100; barPctMode = true; break;
        }
        RbBarModePct.IsChecked = barPctMode;
        RbBarModePx.IsChecked = !barPctMode;
        _roots.Clear();
        foreach (var r in s.Roots) _roots.Add(r);
        _excludes.Clear();
        foreach (var e in s.ExcludePaths) _excludes.Add(e);
        _commands.Clear();
        foreach (var command in s.Commands) _commands.Add(command.Clone());
        UpdateCommandsEmptyState();
        if (_commands.Count > 0)
        {
            CommandsList.SelectedIndex = 0;
            LoadCommandEditor(_commands[0]);
        }
        else
        {
            LoadCommandEditor(null);
        }

        _actions.Clear();
        foreach (var action in s.FileActions ?? new List<FileActionDefinition>())
            _actions.Add(action.Clone());
        UpdateActionsEmptyState();
        if (_actions.Count > 0)
        {
            ActionsList.SelectedIndex = 0;
            LoadActionEditor(_actions[0]);
        }
        else
        {
            LoadActionEditor(null);
        }

        _webSearches.Clear();
        foreach (var search in s.WebSearches ?? WebSearchDefinition.CreateDefaults())
            _webSearches.Add(search.Clone());
        UpdateWebSearchesEmptyState();
        if (_webSearches.Count > 0)
        {
            WebSearchesList.SelectedIndex = 0;
            LoadWebSearchEditor(_webSearches[0]);
        }
        else
        {
            LoadWebSearchEditor(null);
        }
        UpdateSideStats();
    }

    private void Title_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    /// <summary>透明无边框窗口没有原生非客户区，手动把四周 7px 映射成缩放热区。</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_NCHITTEST || ResizeMode != ResizeMode.CanResize)
            return IntPtr.Zero;
        if (!GetWindowRect(hwnd, out var r)) return IntPtr.Zero;

        long lp = lParam.ToInt64();
        int x = (short)(lp & 0xFFFF);
        int y = (short)((lp >> 16) & 0xFFFF);
        uint dpi = GetDpiForWindow(hwnd);
        int edge = Math.Max(6, (int)Math.Round(7 * (dpi > 0 ? dpi : 96) / 96.0));

        bool left = x >= r.Left && x < r.Left + edge;
        bool right = x <= r.Right && x > r.Right - edge;
        bool top = y >= r.Top && y < r.Top + edge;
        bool bottom = y <= r.Bottom && y > r.Bottom - edge;

        int hit = 0;
        if (top && left) hit = HTTOPLEFT;
        else if (top && right) hit = HTTOPRIGHT;
        else if (bottom && left) hit = HTBOTTOMLEFT;
        else if (bottom && right) hit = HTBOTTOMRIGHT;
        else if (left) hit = HTLEFT;
        else if (right) hit = HTRIGHT;
        else if (top) hit = HTTOP;
        else if (bottom) hit = HTBOTTOM;

        if (hit == 0) return IntPtr.Zero;
        handled = true;
        return new IntPtr(hit);
    }

    // -------------------------------------------------- 左侧导航切换
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelAppearance == null || PanelGeneral == null || PanelIndex == null ||
            PanelCommands == null || PanelActions == null || PanelWebSearch == null ||
            PanelPalette == null || PageTitle == null) return;

        string key = (sender as System.Windows.Controls.RadioButton)?.Tag as string ?? "appearance";
        (string Key, string Title, FrameworkElement Panel)[] pages =
        {
            ("palette", "调色盘", PanelPalette),
            ("appearance", "外观", PanelAppearance),
            ("general", "常规", PanelGeneral),
            ("index", "索引范围", PanelIndex),
            ("commands", "命令", PanelCommands),
            ("actions", "动作", PanelActions),
            ("websearch", "网络搜索", PanelWebSearch)
        };

        foreach (var page in pages)
        {
            bool on = page.Key == key;
            page.Panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) continue;
            PageTitle.Text = page.Title;
            AnimatePage(page.Panel);
        }
        BodyScroll?.ScrollToTop();
        if (key == "palette")
            Dispatcher.BeginInvoke(new Action(() => UpdateColorPicker(false)));
    }

    private static void AnimatePage(FrameworkElement panel)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform(0, 7);
        panel.RenderTransform = slide;
        panel.Opacity = 0;
        panel.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    // -------------------------------------------------- 自定义快捷键录制
    private void RbCustom_Checked(object sender, RoutedEventArgs e)
    {
        if (HotkeyBox == null) return;
        HotkeyBox.IsEnabled = true;
        HotkeyBox.Opacity = 1;
        HotkeyTip.Text = "点一下，再按下组合键";
        if (IsLoaded) HotkeyBox.Focus();
    }

    private void RbCustom_Unchecked(object sender, RoutedEventArgs e)
    {
        if (HotkeyBox == null) return;
        _capturing = false;
        HotkeyBox.IsEnabled = false;
        HotkeyBox.Opacity = 0.5;
        HotkeyBox.Text = HotkeySpec.Display(_pendingHotkey);
        HotkeyTip.Text = "点一下，再按下组合键";
    }

    private void BeginCapture()
    {
        if (RbCustom.IsChecked != true) return;
        _capturing = true;
        HotkeyBox.Text = "请按下组合键…";
        HotkeyTip.Text = "支持 Ctrl / Alt / Shift / Win + 任意键";
    }

    private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        => BeginCapture();

    private void HotkeyBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RbCustom.IsChecked != true) return;
        HotkeyBox.Focus();
        BeginCapture();
    }

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_capturing) return;
        _capturing = false;
        HotkeyBox.Text = HotkeySpec.Display(_pendingHotkey);
        HotkeyTip.Text = "点一下，再按下组合键";
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturing) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return;

        var mods = Keyboard.Modifiers;
        // 单键只允许 F1–F24，其余必须带修饰键，避免把普通输入抢成全局热键
        if (mods == ModifierKeys.None && !(vk >= 0x70 && vk <= 0x87))
        {
            HotkeyBox.Text = "需要搭配 Ctrl / Alt / Shift / Win";
            return;
        }

        _pendingHotkey = HotkeySpec.Build(mods, vk);
        HotkeyBox.Text = HotkeySpec.Display(_pendingHotkey);
        HotkeyTip.Text = "已记录，保存后生效";
        _capturing = false;
    }

    private string? PickFolder()
    {
        var dlg = new OpenFolderDialog { Title = "选择目录", Multiselect = false };
        return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
    }

    private void AddRoot_Click(object sender, RoutedEventArgs e)
    {
        var dir = PickFolder();
        if (dir != null && !_roots.Contains(dir)) _roots.Add(dir);
    }

    private void RemoveRoot_Click(object sender, RoutedEventArgs e)
    {
        if (RootsList.SelectedItem is string s)
        {
            if (_roots.Count <= 1)
            {
                RebuildStatus.Text = "至少保留一个索引目录";
                return;
            }
            _roots.Remove(s);
        }
    }

    /// <summary>恢复默认：索引范围回到所有盘符，排除目录、结果数、快捷键、主题一并复位。</summary>
    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                "将索引目录恢复为全部磁盘，并重置排除目录、结果数、快捷键、主题与菜单图标。\n确定恢复默认设置吗？",
                "恢复默认设置", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        var d = new AppSettings();
        _roots.Clear();
        foreach (var r in AppSettings.Drives()) _roots.Add(r);
        _excludes.Clear();
        foreach (var x in AppSettings.DefaultExcludes()) _excludes.Add(x);

        RbThemeSystem.IsChecked = true;
        RbIconNative.IsChecked = true;
        IconTheme.Apply(IconTheme.Native);
        UpdateIconPackPreview();
        RbDouble.IsChecked = true;
        _pendingHotkey = d.CustomHotkey;
        HotkeyBox.Text = HotkeySpec.Display(_pendingHotkey);
        MaxBox.Text = d.MaxResults.ToString();
        ChkStartup.IsChecked = d.StartWithWindows;
        ChkAutoHide.IsChecked = d.AutoHide;
        ChkExplorerDirect.IsChecked = d.ExplorerDirectCommands;
        ChkExplorerInline.IsChecked = d.ExplorerInlineSearch;
        ChkDialogSearch.IsChecked = d.DialogSearch;
        ChkAutoJump.IsChecked = d.AutoJumpExplorer;
        RbStyleBar.IsChecked = true;
        RbSideBottom.IsChecked = true;
        RbAlignCenter.IsChecked = true;
        UpdateBarSideUi();
        _customPx = 600;
        _customPct = 60;
        RbBarModePx.IsChecked = true;
        ApplyBarMode();
        _sideWidth = 340;
        _syncingSideWidth = true;
        SideWidthSlider.Value = _sideWidth;
        SideWidthBox.Text = _sideWidth.ToString();
        _syncingSideWidth = false;
        RebuildStatus.Text = "已恢复默认，保存后重建索引生效";
    }

    private void AddExclude_Click(object sender, RoutedEventArgs e)
    {
        var dir = PickFolder();
        if (dir != null && !_excludes.Contains(dir)) _excludes.Add(dir);
    }

    private void RemoveExclude_Click(object sender, RoutedEventArgs e)
    {
        if (ExcludesList.SelectedItem is string s) _excludes.Remove(s);
    }

    // -------------------------------------------------- 自定义命令
    private void UpdateCommandsEmptyState()
    {
        if (CommandsEmptyHint != null)
            CommandsEmptyHint.Visibility = _commands.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (DeleteCommandBtn != null)
            DeleteCommandBtn.IsEnabled = _commands.Count > 0;
    }

    private void LoadCommandEditor(CommandDefinition? command)
    {
        _syncingCommand = true;
        _editingCommand = command;
        _capturingCommandHotkey = false;
        _pendingCommandHotkey = command?.Hotkey ?? "";

        bool has = command != null;
        CommandKeywordBox.IsEnabled = has;
        CommandTitleBox.IsEnabled = has;
        CommandPathBox.IsEnabled = has;
        CommandArgsBox.IsEnabled = has;
        CommandWorkDirBox.IsEnabled = has;
        CommandHotkeyBox.IsEnabled = has;
        ChkCommandEnabled.IsEnabled = has;
        ChkCommandSilent.IsEnabled = has;
        ChkCommandAdmin.IsEnabled = has;
        RbCommandScopeAny.IsEnabled = has;
        RbCommandScopeExplorer.IsEnabled = has;
        RbCommandScopeQuickFind.IsEnabled = has;

        CommandKeywordBox.Text = command?.Keyword ?? "";
        CommandTitleBox.Text = command?.Title ?? "";
        CommandPathBox.Text = command?.Path ?? "";
        CommandArgsBox.Text = command?.Arguments ?? "";
        CommandWorkDirBox.Text = command?.WorkingDirectory ?? "";
        ChkCommandEnabled.IsChecked = command?.Enabled ?? false;
        ChkCommandSilent.IsChecked = command?.Silent ?? false;
        ChkCommandAdmin.IsChecked = command?.RunAsAdmin ?? false;
        RbCommandScopeAny.IsChecked = (command?.HotkeyScope ?? "any") == "any";
        RbCommandScopeExplorer.IsChecked = command?.HotkeyScope == "explorer";
        RbCommandScopeQuickFind.IsChecked = command?.HotkeyScope == "quickfind";
        CommandHotkeyBox.Text = string.IsNullOrWhiteSpace(command?.Hotkey)
            ? "未设置"
            : HotkeySpec.Display(command!.Hotkey);
        CommandEditorNote.Text = has
            ? "参数会在启动前替换：{query} 是关键字后的查询词，{current_folder} 是资源管理器当前目录。程序路径可写环境变量。"
            : "选择左侧命令开始编辑，或点“新建”。";
        _syncingCommand = false;
    }

    private void CommandField_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingCommand || _editingCommand == null) return;
        _editingCommand.Keyword = CommandKeywordBox.Text;
        _editingCommand.Title = CommandTitleBox.Text;
        _editingCommand.Path = CommandPathBox.Text;
        _editingCommand.Arguments = CommandArgsBox.Text;
        _editingCommand.WorkingDirectory = CommandWorkDirBox.Text;
        CommandsList.Items.Refresh();
    }

    private void CommandField_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingCommand || _editingCommand == null) return;
        _editingCommand.Enabled = ChkCommandEnabled.IsChecked == true;
        _editingCommand.Silent = ChkCommandSilent.IsChecked == true;
        _editingCommand.RunAsAdmin = ChkCommandAdmin.IsChecked == true;
        CommandsList.Items.Refresh();
    }

    private void CommandScope_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingCommand || _editingCommand == null) return;
        _editingCommand.HotkeyScope = RbCommandScopeExplorer.IsChecked == true ? "explorer"
            : RbCommandScopeQuickFind.IsChecked == true ? "quickfind" : "any";
    }

    private void CommandsList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_syncingCommand) return;
        LoadCommandEditor(CommandsList.SelectedItem as CommandDefinition);
    }

    private string NextCommandKeyword()
    {
        for (int i = 1; i < 1000; i++)
        {
            string candidate = "cmd" + i;
            if (_commands.All(c => !string.Equals(c.Keyword, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return "cmd";
    }

    private void AddCommand_Click(object sender, RoutedEventArgs e)
    {
        var command = new CommandDefinition
        {
            Keyword = NextCommandKeyword(),
            Title = "新命令",
            Path = "notepad.exe",
            Arguments = "{query}",
            HotkeyScope = "any",
        };
        _commands.Add(command);
        _syncingCommand = true;
        CommandsList.SelectedItem = command;
        _syncingCommand = false;
        LoadCommandEditor(command);
        UpdateCommandsEmptyState();
        CommandKeywordBox.Focus();
        CommandKeywordBox.SelectAll();
        CommandStatusText.Text = "新命令已添加，填写路径后保存";
    }

    private void DeleteCommand_Click(object sender, RoutedEventArgs e)
    {
        if (CommandsList.SelectedItem is not CommandDefinition command) return;
        if (MessageBox.Show(this, $"删除命令“{command.Keyword}”？", "QuickFind",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        int index = _commands.IndexOf(command);
        _commands.Remove(command);
        _syncingCommand = true;
        if (_commands.Count > 0)
            CommandsList.SelectedIndex = Math.Clamp(index, 0, _commands.Count - 1);
        else
            CommandsList.SelectedIndex = -1;
        _syncingCommand = false;
        LoadCommandEditor(CommandsList.SelectedItem as CommandDefinition);
        UpdateCommandsEmptyState();
        CommandStatusText.Text = "命令已删除，保存后生效";
    }

    private void BrowseCommandPath_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要运行的程序",
            Filter = "程序|*.exe;*.com;*.bat;*.cmd;*.ps1|所有文件|*.*",
            CheckFileExists = true,
        };
        string current = CommandExecutor.ExpandText(CommandPathBox.Text, "", "");
        if (File.Exists(current))
            dlg.FileName = current;
        if (dlg.ShowDialog(this) == true)
        {
            CommandPathBox.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(CommandTitleBox.Text) ||
                CommandTitleBox.Text == "新命令")
                CommandTitleBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
        }
    }

    private void BrowseCommandWorkDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择工作目录", Multiselect = false };
        string current = CommandExecutor.ExpandText(CommandWorkDirBox.Text, "", "");
        if (Directory.Exists(current)) dlg.FolderName = current;
        if (dlg.ShowDialog(this) == true) CommandWorkDirBox.Text = dlg.FolderName;
    }

    private void CommandHotkeyBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_editingCommand == null) return;
        CommandHotkeyBox.Focus();
        BeginCommandHotkeyCapture();
    }

    private void CommandHotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_editingCommand == null) return;
        BeginCommandHotkeyCapture();
    }

    private void BeginCommandHotkeyCapture()
    {
        if (_editingCommand == null) return;
        _capturingCommandHotkey = true;
        CommandHotkeyBox.Text = "请按组合键…";
    }

    private void CommandHotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_capturingCommandHotkey) return;
        _capturingCommandHotkey = false;
        CommandHotkeyBox.Text = string.IsNullOrWhiteSpace(_pendingCommandHotkey)
            ? "未设置"
            : HotkeySpec.Display(_pendingCommandHotkey);
    }

    private void CommandHotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturingCommandHotkey || _editingCommand == null) return;
        e.Handled = true;

        if (e.Key is Key.Back or Key.Delete or Key.Escape)
        {
            _pendingCommandHotkey = "";
            _editingCommand.Hotkey = "";
            CommandHotkeyBox.Text = "未设置";
            _capturingCommandHotkey = false;
            CommandStatusText.Text = "已清除命令快捷键";
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && !(vk >= 0x70 && vk <= 0x87))
        {
            CommandHotkeyBox.Text = "需搭配修饰键";
            return;
        }

        _pendingCommandHotkey = HotkeySpec.Build(mods, vk);
        _editingCommand.Hotkey = _pendingCommandHotkey;
        CommandHotkeyBox.Text = HotkeySpec.Display(_pendingCommandHotkey);
        _capturingCommandHotkey = false;
        CommandStatusText.Text = "快捷键已记录，保存后注册";
    }

    private void ClearCommandHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (_editingCommand == null) return;
        _editingCommand.Hotkey = "";
        _pendingCommandHotkey = "";
        CommandHotkeyBox.Text = "未设置";
        CommandStatusText.Text = "已清除命令快捷键";
    }

    private bool ValidateCommands(out string error)
    {
        string globalHotkey = RbCustom.IsChecked == true ? _pendingHotkey
            : RbAlt.IsChecked == true || RbBoth.IsChecked == true ? "alt+0x20" : "";
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hotkeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in _commands)
        {
            command.Normalize();
            if (!CommandDefinition.IsValidKeyword(command.Keyword, out string keywordError))
            {
                error = $"“{(string.IsNullOrWhiteSpace(command.Title) ? "未命名命令" : command.Title)}”：{keywordError}";
                return false;
            }
            if (!keywords.Add(command.Keyword))
            {
                error = $"关键字“{command.Keyword}”重复";
                return false;
            }
            if (command.Path.Trim().Length == 0)
            {
                error = $"命令“{command.Keyword}”缺少程序路径";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(command.Hotkey))
            {
                if (!HotkeySpec.IsValid(command.Hotkey))
                {
                    error = $"命令“{command.Keyword}”的快捷键格式无效";
                    return false;
                }
                if (string.Equals(command.Hotkey, globalHotkey, StringComparison.OrdinalIgnoreCase))
                {
                    error = $"命令“{command.Keyword}”的快捷键与唤起 QuickFind 的快捷键冲突";
                    return false;
                }
                if (!hotkeys.Add(command.Hotkey))
                {
                    error = $"命令“{command.Keyword}”的快捷键与其他命令重复";
                    return false;
                }
            }
        }
        error = "";
        return true;
    }

    private static bool CommandsEqual(IReadOnlyList<CommandDefinition> a, IReadOnlyList<CommandDefinition> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x.Enabled != y.Enabled || !string.Equals(x.Keyword, y.Keyword, StringComparison.Ordinal) ||
                !string.Equals(x.Title, y.Title, StringComparison.Ordinal) ||
                !string.Equals(x.Path, y.Path, StringComparison.Ordinal) ||
                !string.Equals(x.Arguments, y.Arguments, StringComparison.Ordinal) ||
                !string.Equals(x.WorkingDirectory, y.WorkingDirectory, StringComparison.Ordinal) ||
                x.Silent != y.Silent || x.RunAsAdmin != y.RunAsAdmin ||
                !string.Equals(x.Hotkey, y.Hotkey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(x.HotkeyScope, y.HotkeyScope, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    // -------------------------------------------------- 文件动作
    private void UpdateActionsEmptyState()
    {
        if (ActionsEmptyHint != null)
            ActionsEmptyHint.Visibility = _actions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (DeleteActionBtn != null)
            DeleteActionBtn.IsEnabled = _actions.Count > 0;
    }

    private void LoadActionEditor(FileActionDefinition? action)
    {
        _syncingAction = true;
        _editingAction = action;
        bool has = action != null;
        ActionTitleBox.IsEnabled = has;
        ActionPathBox.IsEnabled = has;
        ActionArgsBox.IsEnabled = has;
        ActionWorkDirBox.IsEnabled = has;
        ActionExtensionsBox.IsEnabled = has;
        ChkActionEnabled.IsEnabled = has;
        ChkActionSilent.IsEnabled = has;
        ChkActionAdmin.IsEnabled = has;
        RbActionAny.IsEnabled = has;
        RbActionFile.IsEnabled = has;
        RbActionFolder.IsEnabled = has;

        ActionTitleBox.Text = action?.Title ?? "";
        ActionPathBox.Text = action?.Path ?? "";
        ActionArgsBox.Text = action?.Arguments ?? "";
        ActionWorkDirBox.Text = action?.WorkingDirectory ?? "";
        ActionExtensionsBox.Text = action?.Extensions ?? "";
        ChkActionEnabled.IsChecked = action?.Enabled ?? false;
        ChkActionSilent.IsChecked = action?.Silent ?? false;
        ChkActionAdmin.IsChecked = action?.RunAsAdmin ?? false;
        RbActionAny.IsChecked = (action?.Target ?? "any") == "any";
        RbActionFile.IsChecked = action?.Target == "file";
        RbActionFolder.IsChecked = action?.Target == "folder";
        ActionEditorNote.Text = has
            ? "参数里的 {path} 是完整路径，{folder} 是所在目录，{name} 是文件名，{ext} 是扩展名。动作会出现在结果右键菜单。"
            : "选择左侧动作开始编辑，或点“新建”。";
        _syncingAction = false;
    }

    private void ActionField_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingAction || _editingAction == null) return;
        _editingAction.Title = ActionTitleBox.Text;
        _editingAction.Path = ActionPathBox.Text;
        _editingAction.Arguments = ActionArgsBox.Text;
        _editingAction.WorkingDirectory = ActionWorkDirBox.Text;
        _editingAction.Extensions = ActionExtensionsBox.Text;
        ActionsList.Items.Refresh();
    }

    private void ActionField_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingAction || _editingAction == null) return;
        _editingAction.Enabled = ChkActionEnabled.IsChecked == true;
        _editingAction.Silent = ChkActionSilent.IsChecked == true;
        _editingAction.RunAsAdmin = ChkActionAdmin.IsChecked == true;
        ActionsList.Items.Refresh();
    }

    private void ActionTarget_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingAction || _editingAction == null) return;
        _editingAction.Target = RbActionFile.IsChecked == true ? "file"
            : RbActionFolder.IsChecked == true ? "folder" : "any";
        ActionsList.Items.Refresh();
    }

    private void ActionsList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_syncingAction) return;
        LoadActionEditor(ActionsList.SelectedItem as FileActionDefinition);
    }

    private void AddAction_Click(object sender, RoutedEventArgs e)
    {
        var action = new FileActionDefinition
        {
            Title = NextActionTitle(),
            Path = "notepad.exe",
            Arguments = "\"{path}\"",
            Target = "any",
            Enabled = true,
        };
        _actions.Add(action);
        _syncingAction = true;
        ActionsList.SelectedItem = action;
        _syncingAction = false;
        LoadActionEditor(action);
        UpdateActionsEmptyState();
        ActionTitleBox.Focus();
        ActionTitleBox.SelectAll();
        ActionStatusText.Text = "新动作已添加，填写程序和参数后保存";
    }

    private string NextActionTitle()
    {
        for (int i = 1; i < 1000; i++)
        {
            string candidate = "新动作 " + i;
            if (_actions.All(a => !string.Equals(a.Title, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return "新动作";
    }

    private void DeleteAction_Click(object sender, RoutedEventArgs e)
    {
        if (ActionsList.SelectedItem is not FileActionDefinition action) return;
        if (MessageBox.Show(this, $"删除动作“{action.Title}”？", "QuickFind",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        int index = _actions.IndexOf(action);
        _actions.Remove(action);
        _syncingAction = true;
        if (_actions.Count > 0)
            ActionsList.SelectedIndex = Math.Clamp(index, 0, _actions.Count - 1);
        else
            ActionsList.SelectedIndex = -1;
        _syncingAction = false;
        LoadActionEditor(ActionsList.SelectedItem as FileActionDefinition);
        UpdateActionsEmptyState();
        ActionStatusText.Text = "动作已删除，保存后生效";
    }

    private void BrowseActionPath_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择动作要运行的程序",
            Filter = "程序|*.exe;*.com;*.bat;*.cmd;*.ps1|所有文件|*.*",
            CheckFileExists = true,
        };
        string current = CommandExecutor.ExpandText(ActionPathBox.Text, "", "");
        if (File.Exists(current)) dlg.FileName = current;
        if (dlg.ShowDialog(this) == true)
        {
            ActionPathBox.Text = dlg.FileName;
            ActionPathBox.CaretIndex = ActionPathBox.Text.Length;
        }
    }

    private void BrowseActionWorkDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = PickFolder();
        if (dir is null) return;
        ActionWorkDirBox.Text = dir;
        ActionWorkDirBox.CaretIndex = ActionWorkDirBox.Text.Length;
    }

    private bool ValidateActions(out string error)
    {
        if (_actions.Count > 40)
        {
            error = "自定义动作最多保留 40 条";
            return false;
        }

        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in _actions)
        {
            if (!action.IsValid(out string actionError))
            {
                error = $"“{(action.Title.Length == 0 ? "未命名动作" : action.Title)}”：{actionError}";
                return false;
            }
            if (!titles.Add(action.Title))
            {
                error = $"动作名称“{action.Title}”重复";
                return false;
            }
        }
        error = "";
        return true;
    }

    private static bool ActionsEqual(IReadOnlyList<FileActionDefinition> a, IReadOnlyList<FileActionDefinition> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x.Enabled != y.Enabled ||
                !string.Equals(x.Title, y.Title, StringComparison.Ordinal) ||
                !string.Equals(x.Path, y.Path, StringComparison.Ordinal) ||
                !string.Equals(x.Arguments, y.Arguments, StringComparison.Ordinal) ||
                !string.Equals(x.WorkingDirectory, y.WorkingDirectory, StringComparison.Ordinal) ||
                x.Silent != y.Silent || x.RunAsAdmin != y.RunAsAdmin ||
                !string.Equals(x.Target, y.Target, StringComparison.Ordinal) ||
                !string.Equals(x.Extensions, y.Extensions, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    // -------------------------------------------------- 网页搜索
    private void UpdateWebSearchesEmptyState()
    {
        if (WebSearchesEmptyHint != null)
            WebSearchesEmptyHint.Visibility = _webSearches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (DeleteWebSearchBtn != null)
            DeleteWebSearchBtn.IsEnabled = _webSearches.Count > 0;
    }

    private void LoadWebSearchEditor(WebSearchDefinition? search)
    {
        _syncingWebSearch = true;
        _editingWebSearch = search;
        bool has = search != null;
        WebSearchKeywordBox.IsEnabled = has;
        WebSearchTitleBox.IsEnabled = has;
        WebSearchUrlBox.IsEnabled = has;
        ChkWebSearchEnabled.IsEnabled = has;

        WebSearchKeywordBox.Text = search?.Keyword ?? "";
        WebSearchTitleBox.Text = search?.Title ?? "";
        WebSearchUrlBox.Text = search?.UrlTemplate ?? "";
        ChkWebSearchEnabled.IsChecked = search?.Enabled ?? false;
        WebSearchEditorNote.Text = has
            ? "关键字后跟搜索词触发，例如 g 天气预报。网址模板里的 {query} 会替换成网址编码后的搜索词。"
            : "选择左侧搜索开始编辑，或点“新建”。";
        _syncingWebSearch = false;
    }

    private void WebSearchField_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingWebSearch || _editingWebSearch == null) return;
        _editingWebSearch.Keyword = WebSearchKeywordBox.Text;
        _editingWebSearch.Title = WebSearchTitleBox.Text;
        _editingWebSearch.UrlTemplate = WebSearchUrlBox.Text;
        WebSearchesList.Items.Refresh();
    }

    private void WebSearchField_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingWebSearch || _editingWebSearch == null) return;
        _editingWebSearch.Enabled = ChkWebSearchEnabled.IsChecked == true;
        WebSearchesList.Items.Refresh();
    }

    private void WebSearchesList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_syncingWebSearch) return;
        LoadWebSearchEditor(WebSearchesList.SelectedItem as WebSearchDefinition);
    }

    private string NextWebSearchKeyword()
    {
        for (int i = 1; i < 1000; i++)
        {
            string candidate = "web" + i;
            if (_webSearches.All(w => !string.Equals(w.Keyword, candidate, StringComparison.OrdinalIgnoreCase)) &&
                !CommandRouter.BuiltinKeywords.Contains(candidate, StringComparer.OrdinalIgnoreCase) &&
                _commands.All(c => !string.Equals(c.Keyword, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return "web";
    }

    private void AddWebSearch_Click(object sender, RoutedEventArgs e)
    {
        var search = new WebSearchDefinition
        {
            Keyword = NextWebSearchKeyword(),
            Title = "新搜索",
            UrlTemplate = "https://www.bing.com/search?q={query}",
            Enabled = true,
        };
        _webSearches.Add(search);
        _syncingWebSearch = true;
        WebSearchesList.SelectedItem = search;
        _syncingWebSearch = false;
        LoadWebSearchEditor(search);
        UpdateWebSearchesEmptyState();
        WebSearchKeywordBox.Focus();
        WebSearchKeywordBox.SelectAll();
        WebSearchStatusText.Text = "新搜索已添加，填写关键字和网址后保存";
    }

    private void DeleteWebSearch_Click(object sender, RoutedEventArgs e)
    {
        if (WebSearchesList.SelectedItem is not WebSearchDefinition search) return;
        if (MessageBox.Show(this, $"删除网页搜索“{search.Keyword}”？", "QuickFind",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        int index = _webSearches.IndexOf(search);
        _webSearches.Remove(search);
        _syncingWebSearch = true;
        if (_webSearches.Count > 0)
            WebSearchesList.SelectedIndex = Math.Clamp(index, 0, _webSearches.Count - 1);
        else
            WebSearchesList.SelectedIndex = -1;
        _syncingWebSearch = false;
        LoadWebSearchEditor(WebSearchesList.SelectedItem as WebSearchDefinition);
        UpdateWebSearchesEmptyState();
        WebSearchStatusText.Text = "网页搜索已删除，保存后生效";
    }

    private bool ValidateWebSearches(out string error)
    {
        if (_webSearches.Count > 30)
        {
            error = "网页搜索最多保留 30 条";
            return false;
        }

        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var builtinKeywords = new HashSet<string>(CommandRouter.BuiltinKeywords, StringComparer.OrdinalIgnoreCase);
        foreach (var search in _webSearches)
        {
            search.Normalize();
            if (!search.IsValid(out string searchError))
            {
                error = $"“{(search.Title.Length == 0 ? "未命名搜索" : search.Title)}”：{searchError}";
                return false;
            }
            if (!keywords.Add(search.Keyword))
            {
                error = $"网页搜索关键字“{search.Keyword}”重复";
                return false;
            }
            if (builtinKeywords.Contains(search.Keyword))
            {
                error = $"网页搜索关键字“{search.Keyword}”与内置命令冲突";
                return false;
            }
            if (_commands.Any(c => string.Equals(c.Keyword, search.Keyword, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"网页搜索关键字“{search.Keyword}”与自定义命令冲突";
                return false;
            }
        }
        error = "";
        return true;
    }

    private static bool WebSearchesEqual(IReadOnlyList<WebSearchDefinition> a, IReadOnlyList<WebSearchDefinition> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x.Enabled != y.Enabled ||
                !string.Equals(x.Keyword, y.Keyword, StringComparison.Ordinal) ||
                !string.Equals(x.Title, y.Title, StringComparison.Ordinal) ||
                !string.Equals(x.UrlTemplate, y.UrlTemplate, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private async void Rebuild_Click(object sender, RoutedEventArgs e)
    {
        if (_roots.Count == 0)
        {
            MessageBox.Show(this, "至少保留一个索引目录，否则重建后搜不到任何内容。",
                "索引范围不能为空", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RebuildBtn.IsEnabled = false;
        RebuildStatus.Text = "正在重建索引…";
        _app.Settings.Roots = _roots.ToList();
        _app.Settings.ExcludePaths = _excludes.ToList();
        _app.Settings.Save();
        try
        {
            await _app.RebuildIndexAsync();
            RebuildStatus.Text = $"完成 · {_app.Searcher.Total:N0} 项";
        }
        catch (Exception ex)
        {
            RebuildStatus.Text = "失败：" + ex.Message;
        }
        finally
        {
            RebuildBtn.IsEnabled = true;
        }
    }

    private bool _syncingBarWidth;
    private bool _syncingSideWidth;
    private int _customPx = 640;
    private int _customPct = 60;
    private int _sideWidth = 340;
    private bool IsPctMode => RbBarModePct?.IsChecked == true;

    private void BarStyle_Checked(object sender, RoutedEventArgs e)
    {
        UpdateBarSideUi();
    }

    private void BarSide_Checked(object sender, RoutedEventArgs e)
    {
        UpdateBarSideUi();
    }

    private void BarAlign_Checked(object sender, RoutedEventArgs e)
    {
        UpdateAlignPreview();
    }

    private void UpdateBarSideUi()
    {
        bool drawer = RbStyleDrawer?.IsChecked == true;
        bool vertical = !drawer && (RbSideLeft?.IsChecked == true || RbSideRight?.IsChecked == true);
        if (RbAlignStart != null) RbAlignStart.Content = vertical ? "上" : "左";
        if (RbAlignEnd != null) RbAlignEnd.Content = vertical ? "下" : "右";
        if (BarSideRow != null) BarSideRow.Visibility = Visibility.Visible;
        if (BarPosLabel != null) BarPosLabel.Visibility = drawer ? Visibility.Collapsed : Visibility.Visible;
        if (BarPosWrap != null) BarPosWrap.Visibility = drawer ? Visibility.Collapsed : Visibility.Visible;
        if (BarAlignLabel != null)
            BarAlignLabel.Margin = drawer ? new Thickness(0) : new Thickness(0, 10, 0, 0);
        if (BarAlignWrap != null)
            BarAlignWrap.Margin = drawer ? new Thickness(0) : new Thickness(0, 10, 0, 0);
        if (BarAlignLabel != null)
            BarAlignLabel.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        if (BarAlignWrap != null)
            BarAlignWrap.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        if (SideWidthRow != null)
            SideWidthRow.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        if (BarLengthRow != null)
            BarLengthRow.Visibility = vertical || drawer ? Visibility.Collapsed : Visibility.Visible;
        if (BarLengthNote != null)
        {
            BarLengthNote.Visibility = vertical || drawer ? Visibility.Visible : Visibility.Collapsed;
            BarLengthNote.Text = drawer
                ? "抽屉从对话框底边向下展开，宽度按对话框比例自适应。"
                : "左右贴边时高度与文件对话框一致，宽度可在上方调节。";
        }
        UpdateAlignPreview();
    }

    private void UpdateAlignPreview()
    {
        if (AlignPreviewCanvas == null || PreviewBar == null || PreviewDrawer == null) return;
        bool drawer = RbStyleDrawer?.IsChecked == true;
        bool vertical = !drawer && (RbSideLeft?.IsChecked == true || RbSideRight?.IsChecked == true);
        bool start = RbAlignStart?.IsChecked == true;
        bool end = RbAlignEnd?.IsChecked == true;

        PreviewDrawer.Visibility = drawer ? Visibility.Visible : Visibility.Collapsed;
        PreviewBar.Visibility = drawer ? Visibility.Collapsed : Visibility.Visible;

        if (drawer)
        {
            PreviewDrawer.Width = 58;
            PreviewDrawer.Height = 22;
            System.Windows.Controls.Canvas.SetLeft(PreviewDrawer, start ? 20 : end ? 46 : 33);
            System.Windows.Controls.Canvas.SetTop(PreviewDrawer, 50);
        }
        else if (vertical)
        {
            double barW = 10 + (Math.Clamp(_sideWidth, 280, 480) - 340) / 140.0 * 6;
            barW = Math.Clamp(barW, 8, 16);
            PreviewBar.Width = barW;
            PreviewBar.Height = 40;
            bool left = RbSideLeft?.IsChecked == true;
            System.Windows.Controls.Canvas.SetLeft(PreviewBar, left ? 10 - (barW - 10) : 104);
            System.Windows.Controls.Canvas.SetTop(PreviewBar, 10);
        }
        else
        {
            PreviewBar.Width = 56;
            PreviewBar.Height = 6;
            bool top = RbSideTop?.IsChecked == true;
            System.Windows.Controls.Canvas.SetLeft(PreviewBar, start ? 20 : end ? 48 : 34);
            System.Windows.Controls.Canvas.SetTop(PreviewBar, top ? 4 : 54);
        }
    }

    private void BarMode_Checked(object sender, RoutedEventArgs e)
    {
        ApplyBarMode();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(UpdateBarBubble));
    }

    private void ApplyBarMode()
    {
        if (BarWidthSlider == null || BarWidthBox == null || RbBarModePct == null || BarWidthUnit == null) return;
        bool pct = RbBarModePct.IsChecked == true;
        _syncingBarWidth = true;
        BarWidthSlider.Minimum = pct ? 20 : 300;
        BarWidthSlider.Maximum = pct ? 100 : 1000;
        int v = pct ? Math.Clamp(_customPct, 20, 100) : Math.Clamp(_customPx, 300, 1000);
        if (pct) _customPct = v; else _customPx = v;
        BarWidthSlider.Value = v;
        BarWidthBox.Text = v.ToString();
        BarWidthUnit.Text = pct ? "%" : "px";
        _syncingBarWidth = false;
        UpdateBarBubble();
    }

    private void BarWidthSlider_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBarBubble();
    }

    private void UpdateBarBubble()
    {
        if (BarBubbleCanvas == null || BarWidthSlider == null || BarValueBubble == null) return;
        double w = BarWidthSlider.ActualWidth;
        if (w <= 0) return;

        bool pct = RbBarModePct?.IsChecked == true;
        double min = BarWidthSlider.Minimum;
        double max = BarWidthSlider.Maximum;
        double v = Math.Clamp(BarWidthSlider.Value, min, max);
        BarBubbleText.Text = pct ? $"{v:0}%" : $"{v:0} px";

        BarValueBubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = BarValueBubble.DesiredSize.Width;
        double x = (v - min) / (max - min) * w;
        System.Windows.Controls.Canvas.SetLeft(BarValueBubble,
            Math.Max(0, Math.Min(w - bw, x - bw / 2)));
    }

    private void BarWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingBarWidth || BarWidthBox == null) return;
        int v = (int)Math.Round(e.NewValue);
        if (IsPctMode) _customPct = Math.Clamp(v, 20, 100);
        else _customPx = Math.Clamp(v, 300, 1000);
        _syncingBarWidth = true;
        BarWidthBox.Text = v.ToString();
        _syncingBarWidth = false;
        UpdateBarBubble();
    }

    private void BarWidthBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingBarWidth || BarWidthSlider == null) return;
        if (!int.TryParse(BarWidthBox.Text, out var w)) return;
        int v = IsPctMode ? Math.Clamp(w, 20, 100) : Math.Clamp(w, 300, 1000);
        if (IsPctMode) _customPct = v; else _customPx = v;
        _syncingBarWidth = true;
        BarWidthSlider.Value = v;
        _syncingBarWidth = false;
        UpdateBarBubble();
    }

    private void BarWidthBox_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsDigit);
    }

    private void SideWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSideWidth || SideWidthBox == null) return;
        int v = Math.Clamp((int)Math.Round(e.NewValue), 280, 480);
        _sideWidth = v;
        _syncingSideWidth = true;
        SideWidthBox.Text = v.ToString();
        _syncingSideWidth = false;
        UpdateAlignPreview();
    }

    private void SideWidthBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingSideWidth || SideWidthSlider == null) return;
        if (!int.TryParse(SideWidthBox.Text, out var w)) return;
        int v = Math.Clamp(w, 280, 480);
        _sideWidth = v;
        _syncingSideWidth = true;
        SideWidthSlider.Value = v;
        _syncingSideWidth = false;
        UpdateAlignPreview();
    }

    private void SideWidthBox_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsDigit);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_roots.Count == 0)
        {
            MessageBox.Show(this,
                "至少保留一个索引目录，否则搜索不到任何内容。\n可以点“恢复默认”把所有磁盘加回来。",
                "索引范围不能为空", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(MaxBox.Text.Trim(), out var max))
        {
            MessageBox.Show(this, "结果数量需要是 10 到 100 之间的整数。", "QuickFind",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var s = _app.Settings;
        string theme = PickedTheme();
        s.Theme = theme;
        s.Palette = _pickedPalette;
        s.CustomAccent = _customAccent;
        s.IconTheme = PickedIconPack();
        s.QueryTokenDisplay = RbTagIcon.IsChecked == true ? "icon"
            : RbTagEnglish.IsChecked == true ? "english" : "chinese";
        string hotkey = RbCustom.IsChecked == true ? "custom"
            : RbAlt.IsChecked == true ? "alt_space"
            : RbBoth.IsChecked == true ? "both" : "double_ctrl";
        if (hotkey == "custom" && !HotkeySpec.IsValid(_pendingHotkey))
        {
            MessageBox.Show(this, "请先录制一个有效的组合键（至少带 Ctrl / Alt / Shift / Win 之一）。",
                "QuickFind", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        bool hotkeyChanged = s.Hotkey != hotkey
            || (hotkey == "custom" && s.CustomHotkey != _pendingHotkey);
        bool indexChanged = !_roots.SequenceEqual(s.Roots) || !_excludes.SequenceEqual(s.ExcludePaths);
        if (!ValidateCommands(out string commandError))
        {
            MessageBox.Show(this, commandError, "命令设置有误",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!ValidateActions(out string actionError))
        {
            MessageBox.Show(this, actionError, "动作设置有误",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!ValidateWebSearches(out string webSearchError))
        {
            MessageBox.Show(this, webSearchError, "网页搜索设置有误",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        bool commandsChanged = !CommandsEqual(s.Commands, _commands);

        s.Hotkey = hotkey;
        s.CustomHotkey = _pendingHotkey;
        s.MaxResults = Math.Clamp(max, 10, 100);
        s.StartWithWindows = ChkStartup.IsChecked == true;
        s.AutoHide = ChkAutoHide.IsChecked == true;
        s.ExplorerDirectCommands = ChkExplorerDirect.IsChecked == true;
        s.ExplorerInlineSearch = ChkExplorerInline.IsChecked == true;
        s.DialogSearch = ChkDialogSearch.IsChecked == true;
        s.AutoJumpExplorer = ChkAutoJump.IsChecked == true;
        s.DialogBarStyle = RbStyleDrawer.IsChecked == true ? "drawer" : "bar";
        s.DialogBarSide = RbSideTop.IsChecked == true ? "top"
            : RbSideLeft.IsChecked == true ? "left"
            : RbSideRight.IsChecked == true ? "right" : "bottom";
        s.DialogBarAlign = RbAlignStart.IsChecked == true ? "start"
            : RbAlignEnd.IsChecked == true ? "end" : "center";
        bool barPct = RbBarModePct.IsChecked == true;
        if (int.TryParse(BarWidthBox.Text.Trim(), out var barV))
        {
            if (barPct) _customPct = Math.Clamp(barV, 20, 100);
            else _customPx = Math.Clamp(barV, 300, 1000);
        }
        s.DialogBarWidth = barPct && _customPct >= 100 ? "full"
            : !barPct && _customPx == 480 ? "short"
            : !barPct && _customPx == 600 ? "medium"
            : !barPct && _customPx == 720 ? "long"
            : "custom";
        s.DialogBarCustomMode = barPct ? "percent" : "px";
        s.DialogBarCustomWidth = _customPx;
        s.DialogBarCustomPercent = _customPct;
        if (int.TryParse(SideWidthBox.Text.Trim(), out var sideV))
            _sideWidth = Math.Clamp(sideV, 280, 480);
        s.DialogBarSideWidth = _sideWidth;
        BarWidthBox.Text = (barPct ? _customPct : _customPx).ToString();
        SideWidthBox.Text = _sideWidth.ToString();
        s.Roots = _roots.ToList();
        s.ExcludePaths = _excludes.ToList();
        s.Commands = _commands.Select(c => c.Clone()).ToList();
        s.FileActions = _actions.Select(a => a.Clone()).ToList();
        s.WebSearches = _webSearches.Select(w => w.Clone()).ToList();
        s.SettingsWidth = Math.Max((int)Math.Round(ActualWidth), (int)MinWidth);
        s.SettingsHeight = Math.Max((int)Math.Round(ActualHeight), (int)MinHeight);

        bool rebuild = false;
        if (indexChanged)
        {
            rebuild = MessageBox.Show(this,
                "索引范围已修改，是否现在重建索引？\n选择“否”会继续使用旧索引。", "QuickFind",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        _app.ApplySettingsChange(hotkeyChanged, rebuild, commandsChanged);

        // 组合键被系统或其他软件占用时，别悄悄关窗，直接告诉用户换一个
        if (hotkeyChanged && !string.IsNullOrEmpty(_app.HotkeyError))
        {
            SaveBtn.IsEnabled = true;
            SaveBtn.Content = "保存";
            MessageBox.Show(this, _app.HotkeyError + "\n\n请重新录制一个组合键再保存。",
                "快捷键没有生效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (commandsChanged && !string.IsNullOrEmpty(_app.CommandHotkeyError))
        {
            SaveBtn.IsEnabled = true;
            SaveBtn.Content = "保存";
            MessageBox.Show(this, _app.CommandHotkeyError + "\n\n命令设置已保存，但部分快捷键没有注册；可换一个组合键再保存。",
                "命令快捷键没有生效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SaveBtn.IsEnabled = false;
        SaveBtn.Content = "已保存";
        _saved = true;
        await Task.Delay(480);
        Close();
    }

    /// <summary>点图标包即时预览，不必等保存（关窗未保存则回滚）。</summary>
    private void IconPack_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        IconTheme.Apply(PickedIconPack());
        UpdateIconPackPreview();
    }

    private string PickedIconPack()
        => RbIconHero.IsChecked == true ? IconTheme.Heroicons
        : RbIconLucide.IsChecked == true ? IconTheme.Lucide
        : RbIconPhosphor.IsChecked == true ? IconTheme.Phosphor
        : IconTheme.Native;

    private void UpdateIconPackPreview()
    {
        if (IconPackPreview is null || IconPackAllPreview is null) return;
        IconPackPreview.Children.Clear();
        IconPackAllPreview.Children.Clear();

        var states = new (string Key, string Label, bool Selected)[]
        {
            ("IconFolder", "文件夹", false),
            ("IconFolder", "文件夹 · 选中", true),
            ("IconStar", "收藏", false),
            ("IconStar", "收藏 · 选中", true),
        };
        foreach (var (key, label, selected) in states)
            IconPackPreview.Children.Add(CreateIconPreviewChip(key, label, selected));

        // 整套图标都在这里过一遍，切换图标包时能直接看到全部差异。
        var all = new (string Key, string Label)[]
        {
            ("IconFolder", "文件夹"),
            ("IconFolderOpen", "打开文件夹"),
            ("IconFolderPlus", "新建文件夹"),
            ("IconOpen", "文件"),
            ("IconFileText", "文本文件"),
            ("IconFilePlus", "新建文件"),
            ("IconDrive", "盘符"),
            ("IconAllDrives", "所有盘符"),
            ("IconHome", "主目录"),
            ("IconBack", "返回"),
            ("IconUp", "上一级"),
            ("IconUpDown", "上下选择"),
            ("IconChevronRight", "路径分隔"),
            ("IconSearch", "搜索"),
            ("IconCompass", "浏览"),
            ("IconGrid", "应用"),
            ("IconImage", "图片"),
            ("IconVideo", "视频"),
            ("IconAudio", "音频"),
            ("IconTerminal", "终端"),
            ("IconCode", "代码"),
            ("IconChat", "对话"),
            ("IconWifi", "网络"),
            ("IconSettings", "设置"),
            ("IconPalette", "调色盘"),
            ("IconSun", "浅色"),
            ("IconMoon", "深色"),
            ("IconMonitor", "跟随系统"),
            ("IconStar", "收藏"),
            ("IconRefresh", "刷新"),
            ("IconClock", "时间"),
            ("IconRuler", "大小"),
            ("IconCopy", "复制"),
            ("IconCut", "剪切"),
            ("IconDelete", "删除"),
            ("IconEdit", "编辑"),
            ("IconShare", "分享"),
            ("IconShield", "管理员"),
            ("IconClose", "关闭"),
            ("IconPower", "退出"),
            ("QueryIconWebGeometry", "网页结果"),
            ("QueryIconCommandGeometry", "命令结果"),
            ("IconCalc", "计算器"),
            ("QueryIconFilterGeometry", "筛选"),
        };
        var rendered = 0;
        foreach (var (key, label) in all)
        {
            var data = IconTheme.Resolve(key);
            if (data is null) continue;
            IconPackAllPreview.Children.Add(CreateIconPreviewTile(key, label, data));
            rendered++;
        }
        if (IconAllTitle != null) IconAllTitle.Text = $"全部图标（{rendered} 个）";
    }

    private Border CreateIconPreviewTile(string key, string label, Geometry data)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = data,
            Width = 17,
            Height = 17,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "IconBrush");
        var tile = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 6, 6),
            ToolTip = $"{label} · {key}",
            Child = path,
        };
        tile.SetResourceReference(Border.BackgroundProperty, "ChipBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return tile;
    }

    private Border CreateIconPreviewChip(string key, string label, bool selected)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = IconTheme.Resolve(key, selected),
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "IconBrush");
        var text = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(path);
        row.Children.Add(text);
        var chip = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 0, 8, 8),
            Child = row,
        };
        chip.SetResourceReference(Border.BackgroundProperty, "ChipBrush");
        chip.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return chip;
    }

    /// <summary>点主题即时预览，不必等保存（关窗未保存则回滚）。</summary>
    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ThemeService.Apply(PickedTheme(), _pickedPalette, _customAccent);
    }

    private string PickedTheme()
        => RbThemeDark.IsChecked == true ? "dark"
        : RbThemeLight.IsChecked == true ? "light"
        : RbThemeWin11.IsChecked == true ? "win11"
        : RbThemeMidnight.IsChecked == true ? "midnight"
        : RbThemeSand.IsChecked == true ? "sand" : "system";

    // -------------------------------------------------- 调色盘
    private void BuildPaletteCards()
    {
        if (PaletteGroupFresh == null) return;
        _paletteCards.Clear();
        PaletteGroupFresh.Children.Clear();
        PaletteGroupInk.Children.Clear();
        PaletteGroupMystic.Children.Clear();

        foreach (var preset in PaletteCatalog.All)
        {
            var card = CreatePaletteCard(preset);
            switch (preset.Group)
            {
                case "水墨国风": PaletteGroupInk.Children.Add(card); break;
                case "神秘美学": PaletteGroupMystic.Children.Add(card); break;
                default: PaletteGroupFresh.Children.Add(card); break;
            }
        }

        // 两组国风 / 神秘都放一张自选卡，和参考的「自选颜色」保持一致。
        PaletteGroupInk.Children.Add(CreateCustomPaletteCard());
        PaletteGroupMystic.Children.Add(CreateCustomPaletteCard());

        BuildCustomSwatches();
        UpdatePaletteSelection();
        UpdateColorPicker(false);
    }

    private Border CreatePaletteCard(PalettePreset preset)
    {
        var c1 = PaletteCatalog.Parse(preset.C1);
        var c2 = PaletteCatalog.Parse(preset.C2);
        var c3 = PaletteCatalog.Parse(preset.C3);
        bool lightCard = Luminance(c2) > 0.54;
        var textColor = lightCard ? Color.FromRgb(0x1A, 0x1F, 0x29) : Colors.White;

        var border = new Border
        {
            Width = 106,
            Height = 84,
            CornerRadius = new CornerRadius(13),
            Margin = new Thickness(0, 0, 8, 8),
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Background = CreateGradient(preset.C1, preset.C2, preset.C3),
            Cursor = Cursors.Hand,
            ToolTip = preset.Name,
            Tag = preset.Id,
        };
        border.Effect = new DropShadowEffect
        {
            BlurRadius = lightCard ? 16 : 12,
            ShadowDepth = lightCard ? 0 : 2,
            Opacity = lightCard ? 0.06 : 0.13,
            Color = Colors.Black,
        };

        var grid = new Grid();
        grid.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 58,
            Height = 58,
            Fill = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -18, -16, 0),
            IsHitTestVisible = false,
        });
        grid.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 34,
            Height = 34,
            Fill = new SolidColorBrush(Color.FromArgb(0x16, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(-12, 0, 0, -12),
            IsHitTestVisible = false,
        });

        var presetIcon = new System.Windows.Shapes.Path
        {
            Fill = new SolidColorBrush(textColor),
            Width = 17,
            Height = 17,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(11, 10, 0, 0),
            Opacity = 0.86,
            IsHitTestVisible = false,
        };
        presetIcon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "IconPalette");
        grid.Children.Add(presetIcon);

        var labels = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(11, 0, 8, 8),
        };
        labels.Children.Add(new TextBlock
        {
            Text = preset.Name,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(textColor),
            Effect = lightCard ? null : new DropShadowEffect
            {
                BlurRadius = 5,
                ShadowDepth = 1,
                Opacity = 0.22,
                Color = Colors.Black,
            },
        });
        labels.Children.Add(new TextBlock
        {
            Text = preset.Group,
            FontSize = 8,
            Foreground = new SolidColorBrush(Color.FromArgb(lightCard ? (byte)150 : (byte)190, textColor.R, textColor.G, textColor.B)),
            Margin = new Thickness(0, 2, 0, 0),
        });
        grid.Children.Add(labels);

        var checkText = new TextBlock
        {
            Text = "✓",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(lightCard ? Colors.White : Color.FromRgb(0x1A, 0x1F, 0x29)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var check = new Border
        {
            Width = 19,
            Height = 19,
            CornerRadius = new CornerRadius(9.5),
            Background = new SolidColorBrush(lightCard ? Color.FromRgb(0x1A, 0x1F, 0x29) : Colors.White),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0),
            Child = checkText,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        grid.Children.Add(check);
        border.Child = grid;
        border.MouseLeftButtonUp += (_, e) =>
        {
            ApplyPalette(preset.Id);
            e.Handled = true;
        };

        _paletteCards.Add((preset.Id, border, checkText, lightCard));
        return border;
    }

    private Border CreateCustomPaletteCard()
    {
        var border = new Border
        {
            Width = 106,
            Height = 84,
            CornerRadius = new CornerRadius(13),
            Margin = new Thickness(0, 0, 8, 8),
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Background = CreateGradient("#FFD86F", "#FC6D8E", "#7B61D8"),
            Cursor = Cursors.Hand,
            ToolTip = "自选颜色",
            Tag = PaletteCatalog.CustomId,
        };
        border.Effect = new DropShadowEffect
        {
            BlurRadius = 12,
            ShadowDepth = 2,
            Opacity = 0.15,
            Color = Colors.Black,
        };

        var grid = new Grid();
        grid.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 56,
            Height = 56,
            Fill = new SolidColorBrush(Color.FromArgb(0x2A, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -16, -14, 0),
            IsHitTestVisible = false,
        });

        var customIcon = new System.Windows.Shapes.Path
        {
            Fill = Brushes.White,
            Width = 17,
            Height = 17,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(11, 10, 0, 0),
            Opacity = 0.9,
            IsHitTestVisible = false,
        };
        customIcon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "IconPalette");
        grid.Children.Add(customIcon);

        var labels = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(11, 0, 8, 8),
        };
        labels.Children.Add(new TextBlock
        {
            Text = "自选颜色",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
        });
        labels.Children.Add(new TextBlock
        {
            Text = "调出你的色调",
            FontSize = 8,
            Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
            Margin = new Thickness(0, 2, 0, 0),
        });
        grid.Children.Add(labels);

        var checkText = new TextBlock
        {
            Text = "✓",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1F, 0x29)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var check = new Border
        {
            Width = 19,
            Height = 19,
            CornerRadius = new CornerRadius(9.5),
            Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0),
            Child = checkText,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        grid.Children.Add(check);
        border.Child = grid;
        border.MouseLeftButtonUp += (_, e) =>
        {
            _pickedPalette = PaletteCatalog.CustomId;
            ApplyPalette(PaletteCatalog.CustomId);
            FocusCustomColor();
            e.Handled = true;
        };

        _paletteCards.Add((PaletteCatalog.CustomId, border, checkText, false));
        return border;
    }

    private void ApplyPalette(string id)
    {
        _pickedPalette = id ?? "";
        ThemeService.Apply(PickedTheme(), _pickedPalette, _customAccent);
        UpdatePaletteSelection();
    }

    private static Color SelectedBorderOnLight()
    {
        var accent = (Application.Current.Resources["AccentBrush"] as SolidColorBrush)?.Color
                     ?? Color.FromRgb(0x4D, 0x8D, 0xFF);
        static byte Blend(byte a, byte b) => (byte)Math.Round(a + (b - a) * 0.62);
        return Color.FromRgb(Blend(0x1A, accent.R), Blend(0x1F, accent.G), Blend(0x29, accent.B));
    }

    private void UpdatePaletteSelection()
    {
        foreach (var entry in _paletteCards)
        {
            bool selected = string.Equals(entry.Id, _pickedPalette, StringComparison.OrdinalIgnoreCase);
            entry.Card.BorderBrush = selected
                ? new SolidColorBrush(entry.Light ? SelectedBorderOnLight() : Colors.White)
                : null;
            entry.Check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }

        if (PalettePreviewSwatch == null) return;
        if (PaletteCatalog.Find(_pickedPalette) is { } preset)
        {
            PalettePreviewSwatch.Background = CreateGradient(preset.C1, preset.C2, preset.C3);
        }
        else if (string.Equals(_pickedPalette, PaletteCatalog.CustomId, StringComparison.OrdinalIgnoreCase)
                 && PaletteCatalog.TryParseHex(_customAccent, out var custom))
        {
            PalettePreviewSwatch.Background = CreateGradient(
                ToHex(Lighten(custom, 0.55)), ToHex(custom), ToHex(Darken(custom, 0.28)));
        }
        else
        {
            var accent = (Application.Current.Resources["AccentBrush"] as SolidColorBrush)?.Color
                         ?? Color.FromRgb(0x4D, 0x8D, 0xFF);
            PalettePreviewSwatch.Background = CreateGradient(
                ToHex(Lighten(accent, 0.55)), ToHex(accent), ToHex(Darken(accent, 0.25)));
        }
    }

    private static LinearGradientBrush CreateGradient(string c1, string c2, string c3)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        brush.GradientStops.Add(new GradientStop(PaletteCatalog.Parse(c1), 0));
        brush.GradientStops.Add(new GradientStop(PaletteCatalog.Parse(c2), 0.56));
        brush.GradientStops.Add(new GradientStop(PaletteCatalog.Parse(c3), 1));
        brush.Freeze();
        return brush;
    }

    private void PaletteModeSystem_Click(object sender, RoutedEventArgs e) => SwitchPaletteMode("system");
    private void PaletteModeLight_Click(object sender, RoutedEventArgs e) => SwitchPaletteMode("light");
    private void PaletteModeDark_Click(object sender, RoutedEventArgs e) => SwitchPaletteMode("dark");

    private void SwitchPaletteMode(string mode)
    {
        var target = mode switch
        {
            "light" => RbThemeLight,
            "dark" => RbThemeDark,
            _ => RbThemeSystem,
        };
        if (target.IsChecked == true)
        {
            ThemeService.Apply(mode, _pickedPalette, _customAccent);
            UpdatePaletteSelection();
        }
        else
        {
            target.IsChecked = true;
        }
    }

    private void PaletteModeCustom_Click(object sender, RoutedEventArgs e)
    {
        _pickedPalette = PaletteCatalog.CustomId;
        ThemeService.Apply(PickedTheme(), PaletteCatalog.CustomId, _customAccent);
        UpdatePaletteSelection();
        FocusCustomColor();
    }

    private void ResetPalette_Click(object sender, RoutedEventArgs e) => ApplyPalette("");

    private void FocusCustomColor()
    {
        CustomColorCard?.BringIntoView();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            CustomHexBox?.Focus();
            CustomHexBox?.SelectAll();
        }));
    }

    private void BuildCustomSwatches()
    {
        if (CustomQuickSwatches == null) return;
        CustomQuickSwatches.Children.Clear();
        var swatches = new (string Name, string Hex)[]
        {
            ("雾蓝", "#4D8DFF"), ("薄荷", "#3FAE7C"), ("杏桃", "#E08A5B"), ("藕粉", "#D97FA8"),
            ("藤紫", "#8B6FC8"), ("苔绿", "#7A9A6A"), ("琥珀", "#B9823F"), ("石墨", "#5B6472"),
        };
        foreach (var (name, hex) in swatches)
        {
            var dot = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Margin = new Thickness(0, 0, 7, 7),
                Background = new SolidColorBrush(PaletteCatalog.Parse(hex)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = name,
                Tag = hex,
            };
            dot.MouseLeftButtonUp += (_, e) =>
            {
                if (PaletteCatalog.TryParseHex(hex, out var color))
                    SetCustomColor(color, true);
                e.Handled = true;
            };
            CustomQuickSwatches.Children.Add(dot);
        }
    }

    private void SetCustomColorState(Color color)
    {
        var (h, s, v) = ColorToHsv(color);
        _hue = h;
        _sat = s;
        _val = v;
        _customAccent = ToHex(color);
        UpdateColorPicker(true);
    }

    private void SetCustomColor(Color color, bool apply)
    {
        SetCustomColorState(color);
        if (!apply) return;
        _pickedPalette = PaletteCatalog.CustomId;
        ThemeService.Apply(PickedTheme(), PaletteCatalog.CustomId, _customAccent);
        UpdatePaletteSelection();
    }

    private void ApplyCustomColor_Click(object sender, RoutedEventArgs e)
    {
        if (!PaletteCatalog.TryParseHex(CustomHexBox.Text, out var color))
        {
            CustomColorTip.Text = "HEX 格式不对，试试 #4D8DFF 或 #4D8DFFCC。";
            CustomColorTip.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
            return;
        }
        CustomColorTip.SetResourceReference(TextBlock.ForegroundProperty, "FaintBrush");
        CustomColorTip.Text = "颜色只影响强调色和底色，不会改变文字可读性。";
        SetCustomColor(color, true);
    }

    private void CustomHexBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyCustomColor_Click(CustomHexBox, new RoutedEventArgs());
        e.Handled = true;
    }

    private void UpdateColorPicker(bool updateHex)
    {
        if (ColorFieldHue == null || ColorFieldThumb == null || HueThumb == null) return;
        _updatingColor = true;
        var hueColor = ColorFromHsv(_hue, 1, 1);
        ColorFieldHue.Fill = new SolidColorBrush(hueColor);

        const double fieldWidth = 260;
        const double fieldHeight = 132;
        Canvas.SetLeft(ColorFieldThumb, _sat * fieldWidth - 7.5);
        Canvas.SetTop(ColorFieldThumb, (1 - _val) * fieldHeight - 7.5);
        Canvas.SetLeft(HueThumb, _hue / 360 * fieldWidth - 7.5);
        Canvas.SetTop(HueThumb, 0);

        var current = ColorFromHsv(_hue, _sat, _val);
        CustomPreview.Background = new SolidColorBrush(current);
        _customAccent = ToHex(current);
        if (updateHex && !CustomHexBox.IsKeyboardFocusWithin)
            CustomHexBox.Text = _customAccent;
        _updatingColor = false;
    }

    private void ColorField_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _colorDraggingField = true;
        ColorField.CaptureMouse();
        UpdateColorFromField(e);
        e.Handled = true;
    }

    private void ColorField_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_colorDraggingField || e.LeftButton != MouseButtonState.Pressed) return;
        UpdateColorFromField(e);
    }

    private void ColorField_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _colorDraggingField = false;
        ColorField.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void UpdateColorFromField(MouseEventArgs e)
    {
        if (_updatingColor) return;
        var p = e.GetPosition(ColorField);
        _sat = Math.Clamp(p.X / 260, 0, 1);
        _val = Math.Clamp(1 - p.Y / 132, 0, 1);
        UpdateColorPicker(true);
    }

    private void HueBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _colorDraggingHue = true;
        HueBar.CaptureMouse();
        UpdateHueFromBar(e);
        e.Handled = true;
    }

    private void HueBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_colorDraggingHue || e.LeftButton != MouseButtonState.Pressed) return;
        UpdateHueFromBar(e);
    }

    private void HueBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _colorDraggingHue = false;
        HueBar.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void UpdateHueFromBar(MouseEventArgs e)
    {
        var p = e.GetPosition(HueBar);
        _hue = Math.Clamp(p.X / 260, 0, 1) * 360;
        UpdateColorPicker(true);
    }

    private static (double H, double S, double V) ColorToHsv(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double h = 0;
        if (delta > 0.00001)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
            if (h < 0) h += 360;
        }
        double s = max <= 0 ? 0 : delta / max;
        return (h, s, max);
    }

    private static Color ColorFromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static Color Darken(Color color, double amount) => Blend(color, Colors.Black, amount);
    private static Color Lighten(Color color, double amount) => Blend(color, Colors.White, amount);

    private static Color Blend(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * amount),
            (byte)Math.Round(a.G + (b.G - a.G) * amount),
            (byte)Math.Round(a.B + (b.B - a.B) * amount));
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            double v = value / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}

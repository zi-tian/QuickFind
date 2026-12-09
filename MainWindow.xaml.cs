using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QuickFind.Core;
using QuickFind.Platform;

namespace QuickFind;

public sealed class ResultItem : INotifyPropertyChanged
{
    private bool _isFavorite;

    public string Name { get; set; } = "";
    public string Dir { get; set; } = "";
    public string Path { get; set; } = "";
    public string Ext { get; set; } = "";
    public bool IsDir { get; set; }
    public bool IsCalc { get; set; }
    public string SizeText { get; set; } = "";
    public string DateText { get; set; } = "";
    /// <summary>浏览文件夹时不需要每行都重复显示所在路径。</summary>
    public bool ShowDir { get; set; } = true;
    public long MtimeTicks { get; set; }
    public long SizeBytes { get; set; }
    public string Query { get; set; } = "";
    public bool CanDelete { get; set; }
    public bool IsCommand { get; set; }
    public bool IsWeb { get; set; }
    public string CommandUrl { get; set; } = "";
    public string CommandHint { get; set; } = "";
    /// <summary>url / settings / cmd / psh / cmda / psha / connections / uninstall / hosts / parent / mkdir / touch</summary>
    public string CommandAction { get; set; } = "url";
    public string CommandKeyword { get; set; } = "";
    public string CommandArgument { get; set; } = "";
    public string CommandWorkingDirectory { get; set; } = "";
    /// <summary>自定义命令的定义；仅 CommandAction=custom 时使用。</summary>
    public CommandDefinition? CustomCommand { get; set; }
    /// <summary>应用启动索引的结果；不参与文件剪切/删除/收藏等文件操作。</summary>
    public bool IsApp { get; set; }
    public bool IsUwp { get; set; }
    public string LaunchTarget { get; set; } = "";
    public string ShortcutPath { get; set; } = "";

    private ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value)) return;
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private readonly App _app;
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _helpShow = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer _helpHide = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly DispatcherTimer _tokenCloseHide = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private const double QueryTokenCloseReveal = 34;
    private double _queryTokenBaseWidth;
    private bool _queryTokenCloseExpanded;
    private int _queryTokenLength;

    private enum QueryTokenKind
    {
        Filter,
        Web,
        Command,
        Directory
    }

    private static readonly Dictionary<string, string> QueryFilterPrefixes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["folder:"] = "文件夹",
            ["file:"] = "文件",
            ["doc:"] = "文档",
            ["pic:"] = "图片",
            ["video:"] = "视频",
            ["audio:"] = "音频",
            ["app:"] = "应用"
        };

    private static readonly Dictionary<string, (QueryTokenKind Kind, string Label)> QueryExactTokens =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["opt"] = (QueryTokenKind.Command, "设置"),
            ["cmd"] = (QueryTokenKind.Command, "命令"),
            ["cmda"] = (QueryTokenKind.Command, "管理员"),
            ["psh"] = (QueryTokenKind.Command, "终端"),
            ["psha"] = (QueryTokenKind.Command, "管理员"),
            ["connections"] = (QueryTokenKind.Command, "网络连接"),
            ["uninstall"] = (QueryTokenKind.Command, "卸载程序"),
            ["hosts"] = (QueryTokenKind.Command, "域名解析"),
            ["shutdown"] = (QueryTokenKind.Command, "关机"),
            ["reboot"] = (QueryTokenKind.Command, "重启"),
            ["rebuild"] = (QueryTokenKind.Command, "重建索引"),
            [".."] = (QueryTokenKind.Directory, "上级"),
            ["mkdir"] = (QueryTokenKind.Directory, "新建目录"),
            ["touch"] = (QueryTokenKind.Directory, "新建文件")
        };
    private int _searchGen;
    private long _shownAt;
    private bool _breathing;
    private bool _emptyVisible;
    private bool _recentMode;
    private bool _favoritesMode;
    private string? _initialsHint;
    private int _histIndex = -1;
    private bool _histSetting;
    private int _thumbGen;
    private string _scope = "";
    private bool _browseMode;
    private string _browsePath = "";
    private readonly List<string> _browseBack = new();
    private bool _inlineScopeActive;
    private string _inlineScopeLabel = "";
    private ResultKind _kindFilter = ResultKind.All;
    private TimeRange _timeFilter = TimeRange.Any;
    private SizeRange _sizeFilter = SizeRange.Any;
    private bool _filterUi;
    private bool _filterCollapsed;
    private bool _filterSuppressed;
    private bool _filterIndicatorReady;
    private bool _filterIndicatorQueued;
    private readonly List<(string Value, Button Btn)> _scopeRows = new();
    private readonly List<(ScaleTransform Fill, int Index)> _scopeBars = new();
    private int _scopeIndex;
    private bool _previewVisible = true;
    private bool _tokenCaretBlinking;
    private (int Length, QueryTokenKind Kind, string Label, string Token)? _activeQueryToken;
    private bool _syncingQueryToken;
    private const double QueryTokenGap = 8;

    // 结果列表的滚轮平滑：把每一次滚轮增量收进目标值，再用短促的指数缓动追过去。
    private ScrollViewer? _resultsScroll;
    private DispatcherTimer? _smoothScrollTimer;
    private double _smoothScrollTarget;
    private double _smoothScrollLastTick;
    private const double SmoothScrollTau = 0.05;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _debounce.Tick += (_, __) => { _debounce.Stop(); _ = ExecuteSearchAsync(); };
        _helpShow.Tick += (_, __) => { _helpShow.Stop(); SearchHelpCard.Visibility = Visibility.Visible; DecorateHelpChips(); };
        _helpHide.Tick += (_, __) => { _helpHide.Stop(); SearchHelpCard.Visibility = Visibility.Collapsed; };
        _tokenCloseHide.Tick += (_, __) => { _tokenCloseHide.Stop(); HideQueryTokenClose(); };
        _app.StatusChanged += OnStatus;
        _app.IndexUpdated += OnIndexUpdated;
        _app.SettingsChanged += OnSettingsChanged;
        _app.AppIndexUpdated += OnAppIndexUpdated;
        ThemeService.Changed += OnThemeChanged;
        IconTheme.Changed += OnIconThemeChanged;
        SourceInitialized += (_, __) => ApplyWindowStyle();
        UpdateHotkeyHint();
        InitScope();
        UpdateFilterKindIcons();
        _filterCollapsed = _app.Settings.FilterCollapsed;
        ApplyFilterRail();
        Loaded += (_, __) => { InitSmoothScroll(); QueueFilterIndicators(false); ScheduleQueryTokenUpdate(); };
        _app.SearchScopeChanged += OnSearchScopeChanged;
        Closed += (_, __) => { IconTheme.Changed -= OnIconThemeChanged; _smoothScrollTimer?.Stop(); };
    }

    private void OnThemeChanged()
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            ApplyWindowStyle();
            UpdateQueryToken();
        }));

    private void OnIconThemeChanged()
        => Dispatcher.BeginInvoke(new Action(RefreshThemedIcons));

    /// <summary>图标风格变化后，代码生成的命令/结果图标需要重新取值。</summary>
    private void RefreshThemedIcons()
    {
        if (!IsLoaded) return;
        UpdateQueryToken();
        UpdateFilterKindIcons();
        RefreshHelpChipIcons(SearchHelpCard);
        if (ResultsList.ItemsSource is List<ResultItem> items)
        {
            foreach (var item in items)
            {
                if (item.IsWeb) item.Icon = IconProvider.WebIcon();
                else if (item.IsCommand) item.Icon = IconProvider.CommandIcon();
                else if (item.IsCalc) item.Icon = IconProvider.CalcIcon();
            }
        }
        UpdatePreview();
    }

    /// <summary>类型筛选行的图标走代码取值，避免原生资源里缺少键时空白。</summary>
    private void UpdateFilterKindIcons()
    {
        if (KindAllIcon is null) return;
        KindAllIcon.Data = IconTheme.Resolve("IconAllDrives");
        KindFolderIcon.Data = IconTheme.Resolve("IconFolder");
        KindFileIcon.Data = IconTheme.Resolve("IconOpen");
        KindDocIcon.Data = IconTheme.Resolve("IconFileText");
        KindPicIcon.Data = IconTheme.Resolve("IconImage");
        KindVideoIcon.Data = IconTheme.Resolve("IconVideo");
        KindAudioIcon.Data = IconTheme.Resolve("IconAudio");
        KindAppIcon.Data = IconTheme.Resolve("IconGrid");
    }

    private void OnAppIndexUpdated()
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible || _recentMode || _favoritesMode) return;
            var q = EffectiveQueryText().Trim();
            if (q.Length == 0 || CommandRouter.Parse(q, _app.Settings.Commands, _app.Settings.WebSearches) != null) return;
            _debounce.Stop();
            _debounce.Start();
        }));

    private void OnSettingsChanged()        => Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateHotkeyHint();
            UpdateFavoritesUi();
            UpdateQueryToken();
            if (_favoritesMode && string.IsNullOrEmpty(EffectiveQueryText())) LoadFavorites();
            // 对话框搜索条和主窗共享 SearchScope，设置变化时同步回来
            var saved = _app.Settings.SearchScope ?? "";
            if (saved.Length > 0 && !ScopeDrives().Any(d => string.Equals(d, saved, StringComparison.OrdinalIgnoreCase)))
                saved = "";
            if (!string.Equals(_scope, saved, StringComparison.OrdinalIgnoreCase))
            {
                _scope = saved;
                UpdateScopeUi();
            }
            else
            {
                // 索引目录改过之后，原来的盘符范围可能已经不在索引里
                if (_scope.Length > 0 && !ScopeDrives().Any(d => string.Equals(d, _scope, StringComparison.OrdinalIgnoreCase)))
                    _scope = "";
                UpdateScopeUi();
            }
            if (!string.IsNullOrEmpty(EffectiveQueryText())) _ = ExecuteSearchAsync();
        }));

    private void OnSearchScopeChanged() => Dispatcher.BeginInvoke(new Action(() =>
        {
            var saved = _app.Settings.SearchScope ?? "";
            if (saved.Length > 0 && !ScopeDrives().Any(d => string.Equals(d, saved, StringComparison.OrdinalIgnoreCase)))
                saved = "";
            if (string.Equals(_scope, saved, StringComparison.OrdinalIgnoreCase)) return;
            _scope = saved;
            UpdateScopeUi();
            ReloadIdleView();
        }));

    // -------------------------------------------------- 搜索范围（盘符）
    private void InitScope()
    {
        _scope = _app.Settings.SearchScope ?? "";
        if (_scope.Length > 0 && !Directory.Exists(_scope)) _scope = "";
        UpdateScopeUi();
        UpdateFavoritesUi();
    }

    /// <summary>内置 cmd / psh 的启动目录：优先资源管理器当前目录，其次当前盘符，最后用户目录。</summary>
    private string CommandWorkingDirectory()
    {
        var explorer = CommandExplorerFolder();
        if (explorer.Length > 0) return explorer;
        if (!string.IsNullOrWhiteSpace(_scope) && Directory.Exists(_scope)) return _scope;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(profile) ? profile : Environment.CurrentDirectory;
    }

    /// <summary>Explorer 当前文件夹；只用于 .. / mkdir / touch。</summary>
    private string CommandExplorerFolder()
    {
        var folder = _app.CurrentExplorerFolder;
        return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) ? folder : "";
    }

    private string CommandFolderLabel(string path)
        => path.Length == 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/')
            ? DriveLabel(path)
            : path;

    /// <summary>可以从索引目录里选的具体盘符，形如 C:\。</summary>
    private List<string> ScopeDrives() => ScopeInfo.Drives(_app.Settings.Roots);

    private static string DriveLabel(string drive) => ScopeInfo.Label(drive);

    /// <summary>卷标 + 盘符，和资源管理器一致：本地磁盘 (C:)、资料 (D:)。</summary>
    private static string DriveTitle(string drive) => ScopeInfo.Title(drive);

    private void UpdateScopeUi()
    {
        if (_favoritesMode)
        {
            ScopeBadge.Visibility = Visibility.Collapsed;
            GlyphAll.Visibility = Visibility.Collapsed;
            GlyphScoped.Visibility = Visibility.Collapsed;
            GlyphFavorites.Visibility = Visibility.Visible;
            ScopeGlyphBtn.ToolTip = "当前查看：收藏夹（点击切换范围，Ctrl+D）";
            Placeholder.Text = "搜索文件、文件夹或应用…";
            return;
        }

        bool all = _scope.Length == 0;
        bool inline = !all && _inlineScopeActive;
        ScopeBadge.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
        GlyphAll.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
        GlyphScoped.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
        GlyphFavorites.Visibility = Visibility.Collapsed;
        ScopeBadgeText.Text = all ? "" : inline ? "夹" : char.ToUpperInvariant(_scope[0]).ToString();
        ScopeGlyphBtn.ToolTip = all
            ? "搜索范围：全部盘符（点击切换，Ctrl+D）"
            : inline
                ? $"搜索范围：当前文件夹 · {_scope.TrimEnd('\\')}（点击切换，Ctrl+D）"
                : $"搜索范围：{DriveTitle(_scope)}（点击切换，Ctrl+D）";
        Placeholder.Text = all
            ? "搜索文件、文件夹或应用…"
            : inline
                ? $"在 {_inlineScopeLabel} 中搜索…"
                : $"在 {DriveLabel(_scope)}内搜索…";
    }

    /// <summary>点搜索图标时的小回弹，暗示这里是可点的入口。</summary>
    private void AnimateGlyphPulse()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        GlyphScale.ScaleX = 0.86;
        GlyphScale.ScaleY = 0.86;
        GlyphScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = ease });
        GlyphScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = ease });
    }

    /// <summary>下拉展开：从图标下方轻轻落下，缩放 + 淡入。</summary>
    private void ScopePopup_Opened(object sender, EventArgs e)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ScopeCard.Opacity = 0;
        ScopeCardScale.ScaleX = 0.965;
        ScopeCardScale.ScaleY = 0.965;
        ScopeCardSlide.Y = -5;
        ScopeCard.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
        ScopeCardScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(165)) { EasingFunction = ease });
        ScopeCardScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(165)) { EasingFunction = ease });
        ScopeCardSlide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-5, 0, TimeSpan.FromMilliseconds(175)) { EasingFunction = ease });

        // 行逐条淡入，让下拉有“展开”的感觉
        for (int i = 0; i < _scopeRows.Count; i++)
        {
            var btn = _scopeRows[i].Btn;
            btn.Opacity = 0;
            var slide = new TranslateTransform(-5, 0);
            btn.RenderTransform = slide;
            var delay = TimeSpan.FromMilliseconds(20 + i * 24);
            btn.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
                { BeginTime = delay, EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-5, 0, TimeSpan.FromMilliseconds(180))
                { BeginTime = delay, EasingFunction = ease });
        }

        // 容量条随行依次“长”出来
        foreach (var (fill, index) in _scopeBars)
        {
            fill.ScaleX = 0;
            fill.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380))
                {
                    BeginTime = TimeSpan.FromMilliseconds(70 + index * 34),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
    }

    private void Scope_Click(object sender, RoutedEventArgs e)
    {
        if (ScopePopup.IsOpen) { ScopePopup.IsOpen = false; return; }
        AnimateGlyphPulse();
        BuildScopeMenu();
        ScopePopup.IsOpen = true;
    }

    private void ScopeSettings_Click(object sender, RoutedEventArgs e)
    {
        ScopePopup.IsOpen = false;
        _app.OpenSettings();
    }

    private void EmptyAll_Click(object sender, RoutedEventArgs e) => SelectScope("");

    private void BuildScopeMenu()
    {
        ScopeList.Children.Clear();
        _scopeRows.Clear();
        _scopeBars.Clear();

        var drives = ScopeDrives();
        double totalAll = 0, freeAll = 0;
        foreach (var d in drives)
        {
            if (!TryDriveSpace(d, out var t, out var f)) continue;
            totalAll += t;
            freeAll += f;
        }

        var favoriteCount = _app.Settings.FavoritePaths.Count(p =>
            File.Exists(p) || Directory.Exists(p));
        var favorites = MakeScopeRow("收藏夹", "@favorites", _favoritesMode, 0, 0, false,
            "IconStar", $"{favoriteCount} 项");
        ScopeList.Children.Add(favorites);
        _scopeRows.Add(("@favorites", favorites));

        ScopeList.Children.Add(new Border
        {
            Height = 1,
            Background = (Brush)FindResource("DividerBrush"),
            Margin = new Thickness(6, 5, 6, 5)
        });

        var all = MakeScopeRow("全部盘符", "", _scope.Length == 0 && !_favoritesMode, totalAll, freeAll, true);
        ScopeList.Children.Add(all);
        _scopeRows.Add(("", all));

        foreach (var d in drives)
        {
            try
            {
                TryDriveSpace(d, out var total, out var free);
                var row = MakeScopeRow(DriveTitle(d), d,
                    !_favoritesMode && string.Equals(d, _scope, StringComparison.OrdinalIgnoreCase), total, free, false);
                ScopeList.Children.Add(row);
                _scopeRows.Add((d, row));
            }
            catch { }
        }

        var selectedValue = _favoritesMode ? "@favorites" : _scope;
        _scopeIndex = Math.Max(0, _scopeRows.FindIndex(r =>
            string.Equals(r.Value, selectedValue, StringComparison.OrdinalIgnoreCase)));
        HighlightScopeRow();
    }

    private void HighlightScopeRow()
    {
        for (int i = 0; i < _scopeRows.Count; i++)
            _scopeRows[i].Btn.Background = i == _scopeIndex
                ? (Brush)FindResource("ChipBrush")
                : System.Windows.Media.Brushes.Transparent;
    }

    private void MoveScope(int delta)
    {
        if (_scopeRows.Count == 0) return;
        _scopeIndex = (_scopeIndex + delta + _scopeRows.Count) % _scopeRows.Count;
        HighlightScopeRow();
    }

    private static bool TryDriveSpace(string root, out double totalGb, out double freeGb)
        => ScopeInfo.TrySpace(root, out totalGb, out freeGb);

    private Button MakeScopeRow(string label, string value, bool selected, double totalGb, double freeGb,
        bool isAll, string? iconKey = null, string? note = null)
    {
        Brush accent = (Brush)FindResource("AccentBrush");
        Brush iconBrush = selected ? accent : (Brush)FindResource("IconBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (totalGb > 0)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 盘符图标：全部盘符用 2×2 方块，具体盘符用目录线框
        var iconScale = new ScaleTransform(1, 1);
        var iconHost = new Grid
        {
            Width = 22,
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = iconScale
        };
        if (!string.IsNullOrEmpty(iconKey))
        {
            var path = new System.Windows.Shapes.Path { Fill = iconBrush };
            path.SetResourceReference(System.Windows.Shapes.Path.DataProperty,
                selected ? iconKey + "Solid" : iconKey);
            iconHost.Children.Add(new Viewbox
            {
                Width = 18,
                Height = 18,
                Child = path
            });
        }
        else if (isAll)
        {
            var path = new System.Windows.Shapes.Path { Fill = iconBrush };
            path.SetResourceReference(System.Windows.Shapes.Path.DataProperty,
                selected ? "IconAllDrivesSolid" : "IconAllDrives");
            iconHost.Children.Add(new Viewbox
            {
                Width = 18,
                Height = 18,
                Child = path
            });
        }
        else
        {
            var path = new System.Windows.Shapes.Path { Fill = iconBrush };
            path.SetResourceReference(System.Windows.Shapes.Path.DataProperty,
                selected ? "IconDriveSolid" : "IconDrive");
            iconHost.Children.Add(new Viewbox
            {
                Width = 19,
                Height = 19,
                Child = path
            });
        }
        Grid.SetColumn(iconHost, 0);
        Grid.SetRowSpan(iconHost, totalGb > 0 ? 2 : 1);
        grid.Children.Add(iconHost);

        var name = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = (Brush)FindResource(selected ? "AccentTextBrush" : "TextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(name, 1);
        Grid.SetRow(name, 0);
        grid.Children.Add(name);

        if (totalGb > 0)
        {
            var stats = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(18, 0, 4, 0)
            };
            stats.Children.Add(new TextBlock
            {
                Text = $"可用 {freeGb:F0} GB",
                FontSize = 9.5,
                Foreground = (Brush)FindResource("FaintBrush")
            });
            stats.Children.Add(new TextBlock
            {
                Text = $" / {totalGb:F0} GB",
                FontSize = 9.5,
                Foreground = (Brush)FindResource("MutedBrush")
            });
            Grid.SetColumn(stats, 2);
            Grid.SetRow(stats, 0);
            grid.Children.Add(stats);

            // 容量条：已用比例填充，接近写满时转危险色
            double usedRatio = Math.Clamp((totalGb - freeGb) / totalGb, 0.0, 1.0);
            var fillScale = new ScaleTransform(0, 1);
            var fill = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = usedRatio >= 0.9 ? (Brush)FindResource("DangerBrush") : accent,
                HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = fillScale
            };
            var track = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = (Brush)FindResource("ChipBrush"),
                Margin = new Thickness(0, 5, 3, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = fill
            };
            track.SizeChanged += (_, __) =>
            {
                if (track.ActualWidth > 0)
                    fill.Width = Math.Max(2, track.ActualWidth * usedRatio);
            };
            Grid.SetColumn(track, 1);
            Grid.SetColumnSpan(track, 2);
            Grid.SetRow(track, 1);
            grid.Children.Add(track);
            _scopeBars.Add((fillScale, _scopeBars.Count));
        }
        else if (!string.IsNullOrEmpty(note))
        {
            var noteText = new TextBlock
            {
                Text = note,
                FontSize = 9.5,
                Foreground = (Brush)FindResource("FaintBrush"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 4, 0)
            };
            Grid.SetColumn(noteText, 2);
            Grid.SetRow(noteText, 0);
            grid.Children.Add(noteText);
        }

        var btn = new Button
        {
            Style = (Style)FindResource("ScopeItem"),
            Content = grid,
            Tag = value,
            Background = selected
                ? (Brush)FindResource("ChipBrush")
                : System.Windows.Media.Brushes.Transparent,
            ToolTip = totalGb > 0
                ? $"共 {totalGb:F0} GB · 已用 {totalGb - freeGb:F0} GB · 可用 {freeGb:F0} GB"
                : null
        };
        btn.Click += (_, __) => SelectScope(value);
        btn.MouseEnter += (_, __) => AnimateIconScale(iconScale, selected ? 1.06 : 1.14);
        btn.MouseLeave += (_, __) => AnimateIconScale(iconScale, 1.0);
        return btn;
    }

    private static void AnimateIconScale(ScaleTransform t, double to)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        t.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        t.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
    }

    private async void SelectScope(string value)
    {
        ScopePopup.IsOpen = false;
        if (string.Equals(value, "@favorites", StringComparison.Ordinal))
        {
            ShowFavorites();
            return;
        }

        _favoritesMode = false;
        _inlineScopeActive = false;
        _inlineScopeLabel = "";
        _scope = value ?? "";
        _app.Settings.SearchScope = _scope;
        _app.Settings.Save();
        if (_scope.Length == 3)
            await _app.EnsureRootIndexedAsync(_scope);
        UpdateScopeUi();
        UpdateFavoritesUi();
        _app.NotifySearchScopeChanged();
        if (string.IsNullOrEmpty(EffectiveQueryText())) LoadRecent();
        else _ = ExecuteSearchAsync();
        QueryBox.Focus();
    }

    private void UpdateHotkeyHint()
    {
        HotkeyHint.Text = _app.Settings.Hotkey switch
        {
            "alt_space" => "Alt+Space 唤起",
            "both" => "双击 Ctrl / Alt+Space",
            "custom" => HotkeySpec.ShortDisplay(_app.Settings.CustomHotkey) + " 唤起",
            _ => "双击 Ctrl 唤起"
        };
    }

    // -------------------------------------------------- 显示 / 隐藏
    public void ShowAtCursor()
    {
        // 使用 DIP 单位的工作区（与 WPF 的 Left/Top 一致），避免高 DPI 下偏移
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        Top = wa.Top + wa.Height * 0.15;

        Show();
        Activate();
        AnimateIn();
        _shownAt = Environment.TickCount64;
        ForceForeground();
        Topmost = true;
        QueryBox.Focus();
        QueryBox.SelectAll();
        _ = EnsureFocusAsync();
        ReloadIdleView();
        UpdatePreview();
        if (EmptyState.Visibility == Visibility.Visible && !_breathing) ShowEmptyAnimated();
    }

    /// <summary>唤起时的淡入 + 轻微上浮 + 从 98.5% 弹到 100%，让弹窗更“有质感”。</summary>
    private void AnimateIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        RootBorder.Opacity = 0;
        Slide.Y = 12;
        PopupScale.ScaleX = 0.985;
        PopupScale.ScaleY = 0.985;
        RootBorder.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        Slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        PopupScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
        PopupScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ClearQuery();
        _histIndex = -1;
    }

    /// <summary>当前真正用于搜索的文本：独立命令块 + 后面的关键词。</summary>
    private string EffectiveQueryText()
    {
        if (_activeQueryToken is not { } token) return QueryBox.Text ?? "";
        var keyword = (QueryBox.Text ?? "").Trim();
        return keyword.Length == 0 ? token.Token : $"{token.Token} {keyword}";
    }

    /// <summary>把输入框开头的命令 token 摘出来，变成独立的只读块；后面的文字自然右移。</summary>
    private void TryExtractLeadingQueryToken()
    {
        if (_syncingQueryToken || _activeQueryToken is not null) return;

        var text = QueryBox.Text ?? "";
        // 中文输入法常把命令后的冒号打成全角，命令识别时统一按半角处理。
        var normalized = text.Replace('：', ':');
        var match = FindQueryToken(normalized);
        if (match is null) return;

        var token = match.Value;
        var rest = normalized[token.Length..];
        if (token.Kind != QueryTokenKind.Filter && rest.Length > 0 && !char.IsWhiteSpace(rest[0]))
            return;

        rest = rest.TrimStart();
        _activeQueryToken = token;
        _syncingQueryToken = true;
        QueryBox.Text = rest;
        QueryBox.CaretIndex = rest.Length;
        _syncingQueryToken = false;

        UpdateQueryToken();
        UpdateQueryPlaceholder();
    }

    private void ResetActiveQueryToken(bool updateVisual = true)
    {
        _activeQueryToken = null;
        _queryTokenLength = 0;
        if (updateVisual)
        {
            HideQueryToken();
            UpdateQueryPlaceholder();
        }
    }

    private void ClearQuery()
    {
        ResetActiveQueryToken(false);
        QueryBox.Clear();
        HideQueryToken();
        UpdateQueryPlaceholder();
        QueryBox.Focus();
    }

    private void ReplaceQueryText(string text)
    {
        ResetActiveQueryToken(false);
        QueryBox.Text = text ?? "";
        QueryBox.CaretIndex = QueryBox.Text.Length;
        QueryBox.Focus();
    }

    private void UpdateQueryPlaceholder()
    {
        if (Placeholder is null || QueryBox is null) return;
        bool hasToken = _activeQueryToken is not null;
        Placeholder.Text = hasToken ? "输入关键词…" : "搜索文件、文件夹或应用…";
        double left = QueryBox.Padding.Left + 2;
        Placeholder.Margin = new Thickness(left, 0, 0, 0);
        Placeholder.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearBtn.Visibility = hasToken || QueryBox.Text.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyQueryTextOffset(double left, bool animate)
    {
        if (QueryBox is null) return;
        var p = QueryBox.Padding;
        var to = new Thickness(left, p.Top, p.Right, p.Bottom);
        if (animate)
        {
            var anim = new ThicknessAnimation(new Thickness(p.Left, p.Top, p.Right, p.Bottom),
                to, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            QueryBox.BeginAnimation(Control.PaddingProperty, anim);
        }
        else
        {
            QueryBox.BeginAnimation(Control.PaddingProperty, null);
            QueryBox.Padding = to;
        }

        if (Placeholder is not null)
        {
            double target = left + 2;
            Placeholder.Margin = new Thickness(target, 0, 0, 0);
        }
    }

    /// <summary>点击语法提示里的胶囊：填入前缀或命令，并把光标放到末尾。</summary>
    private void HelpChip_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { Tag: string tag } || string.IsNullOrWhiteSpace(tag)) return;

        _helpShow.Stop();
        _helpHide.Stop();
        SearchHelpCard.Visibility = Visibility.Collapsed;

        string text = tag switch
        {
            "folder:" or "file:" or "doc:" or "pic:" or "video:" or "audio:" or "app:" => tag + " ",
            "g" or "bd" or "zh" or "gh" => tag + " ",
            "mkdir" or "touch" => tag + " ",
            _ => tag
        };

        ReplaceQueryText(text);
        e.Handled = true;
    }

    private void QueryBox_MouseEnter(object sender, MouseEventArgs e)
    {
        _helpHide.Stop();
        if (SearchHelpCard.Visibility == Visibility.Visible) return;
        _helpShow.Start();
    }

    private void QueryBox_MouseLeave(object sender, MouseEventArgs e)
    {
        var p = Mouse.GetPosition(QueryBox);
        if (p.X >= 0 && p.Y >= 0 && p.X <= QueryBox.ActualWidth && p.Y <= QueryBox.ActualHeight) return;
        // 标签/提示卡生成时可能给输入框补发一次 MouseLeave，指针还在框内就不收起。
        if (SearchHelpCard.Visibility == Visibility.Visible) _helpHide.Start();
    }

    private void QueryBox_MouseMove(object sender, MouseEventArgs e)
    {
        _helpHide.Stop();
        if (SearchHelpCard.Visibility == Visibility.Visible) return;
        if (!_helpShow.IsEnabled) _helpShow.Start();
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (QueryToken is { Visibility: Visibility.Visible })
        {
            var tp = e.GetPosition(QueryToken);
            var overToken = tp.X >= 0 && tp.Y >= 0 &&
                            tp.X <= QueryToken.ActualWidth && tp.Y <= QueryToken.ActualHeight;
            if (overToken)
            {
                _tokenCloseHide.Stop();
                ShowQueryTokenClose();
            }
            else if (_queryTokenCloseExpanded)
            {
                HideQueryTokenClose();
            }
        }

        var p = e.GetPosition(QueryBox);
        var overQuery = p.X >= 0 && p.Y >= 0 && p.X <= QueryBox.ActualWidth && p.Y <= QueryBox.ActualHeight;
        if (overQuery)
        {
            _helpHide.Stop();
            if (SearchHelpCard.Visibility != Visibility.Visible && !_helpShow.IsEnabled) _helpShow.Start();
            return;
        }

        _helpShow.Stop();
        if (SearchHelpCard.Visibility == Visibility.Visible && !SearchHelpCard.IsMouseOver) _helpHide.Start();
    }

    private void SearchHelpCard_MouseEnter(object sender, MouseEventArgs e) => _helpHide.Stop();

    private void SearchHelpCard_MouseLeave(object sender, MouseEventArgs e) => _helpHide.Start();

    // -------------------------------------------------- 首启引导
    public void ShowWelcome()
    {
        WelcomeOverlay.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        WelcomeCard.Opacity = 0;
        WelcomeSlide.Y = 14;
        WelcomeScale.ScaleX = 0.97;
        WelcomeScale.ScaleY = 0.97;
        WelcomeCard.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        WelcomeSlide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        WelcomeScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        WelcomeScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
    }

    private void HideWelcome()
    {
        if (WelcomeOverlay.Visibility != Visibility.Visible) return;
        WelcomeOverlay.Visibility = Visibility.Collapsed;
        if (!_app.Settings.WelcomeSeen)
        {
            _app.Settings.WelcomeSeen = true;
            _app.Settings.Save();
        }
        QueryBox.Focus();
    }

    private void WelcomeStart_Click(object sender, RoutedEventArgs e) => HideWelcome();

    private void WelcomeSettings_Click(object sender, RoutedEventArgs e)
    {
        HideWelcome();
        _app.OpenSettings();
    }

    private void EmptyScope_Click(object sender, RoutedEventArgs e) => _app.OpenSettings();

    private void EmptyInitials_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_initialsHint)) return;
        ReplaceQueryText(_initialsHint);
        QueryBox.CaretIndex = QueryBox.Text.Length;
    }

    /// <summary>上/下键召回历史查询：上键从最新一条往前翻，下键往回走，翻过最新一条即清空。</summary>
    private void CycleHistory(int dir)
    {
        var hist = _app.Settings.SearchHistory;
        if (hist.Count == 0) return;
        int idx;
        if (_histIndex < 0)
        {
            if (dir > 0) return;
            idx = 0;
        }
        else idx = _histIndex - dir;

        if (idx >= hist.Count) idx = hist.Count - 1;
        if (idx < 0)
        {
            _histIndex = -1;
            ClearQuery();
            return;
        }
        _histIndex = idx;
        _histSetting = true;
        ReplaceQueryText(hist[idx]);
        _histSetting = false;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => HideWindow();

    /// <summary>从资源管理器文件列表键入时调用：带入首字符，并把范围切到当前文件夹。</summary>
    public void StartInlineSearch(string seed, string? folder)
    {
        if (string.IsNullOrEmpty(seed)) return;

        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
        {
            string normalized = folder.TrimEnd('\\');
            _inlineScopeActive = true;
            _inlineScopeLabel = Path.GetFileName(normalized);
            if (string.IsNullOrEmpty(_inlineScopeLabel)) _inlineScopeLabel = normalized;
            _scope = normalized + "\\";
        }
        else
        {
            _inlineScopeActive = false;
            _inlineScopeLabel = "";
            _scope = _app.Settings.SearchScope ?? "";
            if (_scope.Length > 0 && !Directory.Exists(_scope)) _scope = "";
        }

        UpdateScopeUi();
        ShowAtCursor();
        SetQuery(seed);
    }

    /// <summary>供调试与自动化使用：直接填入查询并搜索。</summary>
    public void SetQuery(string text)
    {
        ResetActiveQueryToken(false);
        QueryBox.Text = text;
        QueryBox.CaretIndex = QueryBox.Text.Length;
        QueryBox.Focus();
        _ = ExecuteSearchAsync();

        // 索引尚未载入时先记下，等加载完成再补搜一次
        if (_app.Searcher.Total == 0)
        {
            void Retry()
            {
                _app.IndexUpdated -= Retry;
                Dispatcher.BeginInvoke(new Action(() => SetQuery(text)));
            }
            _app.IndexUpdated += Retry;
        }
    }

    /// <summary>反复尝试抢焦点，最多 3 次（应对系统前台锁）。</summary>
    private async Task EnsureFocusAsync()
    {
        for (int i = 0; i < 3; i++)
        {
            if (IsActive) break;
            await Task.Delay(160);
            ForceForeground();
            QueryBox.Focus();
        }
    }

    /// <summary>热键唤起时必须强制抢前台焦点，否则输入会落到别的窗口。</summary>
    private void ForceForeground()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var fg = GetForegroundWindow();
            uint fgPid;
            uint fgThread = GetWindowThreadProcessId(fg, out fgPid);
            uint myThread = GetCurrentThreadId();
            if (fgThread != 0 && fgThread != myThread)
                AttachThreadInput(fgThread, myThread, true);
            SetForegroundWindow(hwnd);
            if (fgThread != 0 && fgThread != myThread)
                AttachThreadInput(fgThread, myThread, false);
        }
        catch { }
    }

    private void HideWindow()
    {
        PauseBreathing();
        if (_inlineScopeActive)
        {
            _inlineScopeActive = false;
            _inlineScopeLabel = "";
            _scope = _app.Settings.SearchScope ?? "";
            if (_scope.Length > 0 && !Directory.Exists(_scope)) _scope = "";
            UpdateScopeUi();
        }
        Hide();
    }

    private void PauseBreathing()
    {
        if (!_breathing) return;
        _breathing = false;
        EmptyIconCircle.BeginAnimation(UIElement.OpacityProperty, null);
        EmptyIconCircle.Opacity = 1;
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        // 调试开关：QUICKFIND_NO_AUTOHIDE=1 时不自动隐藏，便于界面联调
        if (Environment.GetEnvironmentVariable("QUICKFIND_NO_AUTOHIDE") == "1") return;
        if (!_app.Settings.AutoHide) return;
        // 刚唤起时给抢焦点留出时间，避免一闪而过就被隐藏
        if (Environment.TickCount64 - _shownAt < 900) return;
        if (!IsActive) HideWindow();
    }

    private void ApplyWindowStyle()
    {
        // DWM 圆角 + 深色标题 + Mica 玻璃底板（不支持时自动回落到不透明底色）
        GlassEffects.Apply(this, RootBorder, ThemeService.IsDark);
    }

    private void OnStatus(string text)
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            StatusText.Text = text;
            StatusText.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(140))
                { EasingFunction = EaseOut() });
        }));

    // -------------------------------------------------- 动效
    private static CubicEase EaseOut() => new() { EasingMode = EasingMode.EaseOut };

    private void AnimateFocusLine(double to, double ms)
        => FocusLineScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut() });

    private void QueryBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        AnimateFocusLine(1, 240);
        ScheduleQueryTokenUpdate();
    }

    private void QueryBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        AnimateFocusLine(0, 160);
        ScheduleQueryTokenUpdate();
    }

    /// <summary>结果列表逐条浮现：位移 + 淡入，延迟封顶，避免长列表拖沓。</summary>
    private void StaggerResults(int count)
    {
        if (!IsVisible) return;
        ResultsList.UpdateLayout();
        var gen = ResultsList.ItemContainerGenerator;

        for (int i = 0; i < ResultsList.Items.Count; i++)
        {
            if (gen.ContainerFromIndex(i) is not ListBoxItem c) continue;
            c.BeginAnimation(UIElement.OpacityProperty, null);
            c.Opacity = 1;
            if (c.RenderTransform is TranslateTransform old)
            {
                old.BeginAnimation(TranslateTransform.YProperty, null);
                old.Y = 0;
            }
        }

        int stagger = Math.Min(count, 10);
        for (int i = 0; i < stagger; i++)
        {
            if (gen.ContainerFromIndex(i) is not ListBoxItem c) break;
            var slide = new TranslateTransform(0, 9);
            c.RenderTransform = slide;
            c.Opacity = 0;
            double delay = Math.Min(i * 14, 110);
            c.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = EaseOut()
                });
            slide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(9, 0, TimeSpan.FromMilliseconds(190))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = EaseOut()
                });
        }
    }

    private void ShowEmptyAnimated()
    {
        EmptyState.Visibility = Visibility.Visible;
        if (_emptyVisible && _breathing) return;
        _emptyVisible = true;

        EmptyState.RenderTransform = new TranslateTransform(0, 10);
        EmptyState.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut() });
        ((TranslateTransform)EmptyState.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = EaseOut() });

        if (_breathing) return;
        _breathing = true;
        EmptyIconCircle.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.62, 0.96, TimeSpan.FromSeconds(3.4))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
    }

    private void HideEmpty()
    {
        _emptyVisible = false;
        if (_breathing)
        {
            _breathing = false;
            EmptyIconCircle.BeginAnimation(UIElement.OpacityProperty, null);
            EmptyIconCircle.Opacity = 1;
        }
        EmptyState.Visibility = Visibility.Collapsed;
        HistoryBlock.Visibility = Visibility.Collapsed;
        EmptyActions.Visibility = Visibility.Collapsed;
    }

    private void OnIndexUpdated()
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            ReloadIdleView();
        }));

    // -------------------------------------------------- 搜索
    private SearchFilter CurrentFilter => new(_kindFilter, _timeFilter, _sizeFilter);

    /// <summary>筛选栏的选中底色由共享滑块提供，切换时在选项之间平滑移动。</summary>
    private void QueueFilterIndicators(bool animate)
    {
        if (_filterIndicatorQueued) return;
        _filterIndicatorQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _filterIndicatorQueued = false;
            if (!IsLoaded || !FilterRail.IsVisible) return;
            _filterIndicatorReady = true;
            UpdateAllFilterIndicators(animate);
        }));
    }

    private void UpdateAllFilterIndicators(bool animate)
    {
        MoveFilterIndicator(FindCheckedRadio(KindFilterHost), KindFilterIndicatorLayer, KindFilterIndicator, animate);
        MoveFilterIndicator(FindCheckedRadio(TimeFilterHost), TimeFilterIndicatorLayer, TimeFilterIndicator, animate);
        MoveFilterIndicator(FindCheckedRadio(SizeFilterHost), SizeFilterIndicatorLayer, SizeFilterIndicator, animate);
    }

    private static RadioButton? FindCheckedRadio(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is RadioButton { IsChecked: true } rb) return rb;
            var found = FindCheckedRadio(child);
            if (found != null) return found;
        }
        return null;
    }

    private void UpdateFilterIndicator(RadioButton radio, bool animate)
    {
        if (radio.Tag is not string tag) return;
        if (tag.StartsWith("kind:", StringComparison.Ordinal))
            MoveFilterIndicator(radio, KindFilterIndicatorLayer, KindFilterIndicator, animate);
        else if (tag.StartsWith("time:", StringComparison.Ordinal))
            MoveFilterIndicator(radio, TimeFilterIndicatorLayer, TimeFilterIndicator, animate);
        else if (tag.StartsWith("size:", StringComparison.Ordinal))
            MoveFilterIndicator(radio, SizeFilterIndicatorLayer, SizeFilterIndicator, animate);
    }

    private void MoveFilterIndicator(RadioButton? radio, Canvas layer, Border indicator, bool animate)
    {
        if (radio == null || !radio.IsLoaded || !layer.IsLoaded)
        {
            indicator.Opacity = 0;
            return;
        }

        layer.UpdateLayout();
        var point = radio.TranslatePoint(new Point(0, 0), layer);
        double width = radio.ActualWidth;
        double height = radio.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            indicator.Opacity = 0;
            return;
        }

        double oldLeft = Canvas.GetLeft(indicator);
        double oldTop = Canvas.GetTop(indicator);
        indicator.BeginAnimation(Canvas.LeftProperty, null);
        indicator.BeginAnimation(Canvas.TopProperty, null);
        indicator.Width = width;
        indicator.Height = height;

        if (animate && _filterIndicatorReady && !double.IsNaN(oldLeft) && !double.IsNaN(oldTop))
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(190);
            indicator.BeginAnimation(Canvas.LeftProperty,
                new DoubleAnimation(oldLeft, point.X, duration) { EasingFunction = ease });
            indicator.BeginAnimation(Canvas.TopProperty,
                new DoubleAnimation(oldTop, point.Y, duration) { EasingFunction = ease });
        }
        else
        {
            Canvas.SetLeft(indicator, point.X);
            Canvas.SetTop(indicator, point.Y);
        }

        indicator.Opacity = 1;
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is RadioButton { IsChecked: true } checkedRadio)
            UpdateFilterIndicator(checkedRadio, _filterIndicatorReady);

        if (_filterUi) return;
        if (sender is not RadioButton { IsChecked: true } rb || rb.Tag is not string tag)
            return;

        var parts = tag.Split(':');
        if (parts.Length != 2) return;
        if (parts[0] == "kind")
        {
            _kindFilter = parts[1] switch
            {
                "all" => ResultKind.All,
                "folder" => ResultKind.Folder,
                "file" => ResultKind.File,
                "doc" => ResultKind.Document,
                "pic" => ResultKind.Picture,
                "video" => ResultKind.Video,
                "audio" => ResultKind.Audio,
                "app" => ResultKind.App,
                _ => _kindFilter
            };
        }
        else if (parts[0] == "time")
        {
            _timeFilter = parts[1] switch
            {
                "any" => TimeRange.Any,
                "day" => TimeRange.Day,
                "week" => TimeRange.Week,
                "month" => TimeRange.Month,
                _ => _timeFilter
            };
        }
        else if (parts[0] == "size")
        {
            _sizeFilter = parts[1] switch
            {
                "any" => SizeRange.Any,
                "small" => SizeRange.Small,
                "medium" => SizeRange.Medium,
                "large" => SizeRange.Large,
                _ => _sizeFilter
            };
        }
        else
        {
            return;
        }

        FilterResetBtn.Visibility = CurrentFilter.IsActive ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilterChange();
    }

    private void FilterReset_Click(object sender, RoutedEventArgs e)
    {
        _kindFilter = ResultKind.All;
        _timeFilter = TimeRange.Any;
        _sizeFilter = SizeRange.Any;
        _filterUi = true;
        FilterKindAll.IsChecked = true;
        FilterTimeAny.IsChecked = true;
        FilterSizeAny.IsChecked = true;
        _filterUi = false;
        FilterResetBtn.Visibility = Visibility.Collapsed;
        ApplyFilterChange();
    }

    private void FilterCollapse_Click(object sender, RoutedEventArgs e) => SetFilterCollapsed(true);

    private void FilterExpand_Click(object sender, RoutedEventArgs e) => SetFilterCollapsed(false);

    private void SetFilterCollapsed(bool collapsed)
    {
        _filterCollapsed = collapsed;
        _app.Settings.FilterCollapsed = collapsed;
        _app.Settings.Save();
        ApplyFilterRail();
    }

    /// <summary>命令模式隐藏整条筛选栏；普通模式按用户上次的收起状态显示。</summary>
    private void ApplyFilterRail()
    {
        if (_filterSuppressed)
        {
            FilterRail.Visibility = Visibility.Collapsed;
            CollapsedFilterRail.Visibility = Visibility.Collapsed;
            return;
        }
        FilterRail.Visibility = _filterCollapsed ? Visibility.Collapsed : Visibility.Visible;
        CollapsedFilterRail.Visibility = _filterCollapsed ? Visibility.Visible : Visibility.Collapsed;
        if (FilterRail.Visibility == Visibility.Visible) QueueFilterIndicators(false);
    }

    private void ApplyFilterChange()
    {
        if (string.IsNullOrEmpty(EffectiveQueryText()))
        {
            if (_favoritesMode) LoadFavorites();
            else LoadRecent();
        }
        else _ = ExecuteSearchAsync();
    }

    private string FilterLabel()
    {
        string kind = _kindFilter switch
        {
            ResultKind.Folder => "文件夹",
            ResultKind.File => "文件",
            ResultKind.Document => "文档",
            ResultKind.Picture => "图片",
            ResultKind.Video => "视频",
            ResultKind.Audio => "音频",
            ResultKind.App => "应用",
            _ => ""
        };
        string time = _timeFilter switch
        {
            TimeRange.Day => "最近 1 天",
            TimeRange.Week => "最近 7 天",
            TimeRange.Month => "最近 30 天",
            _ => ""
        };
        string size = _sizeFilter switch
        {
            SizeRange.Small => "小于 1 MB",
            SizeRange.Medium => "1 MB–1 GB",
            SizeRange.Large => "大于 1 GB",
            _ => ""
        };
        var parts = new[] { kind, time, size }.Where(x => x.Length > 0);
        return string.Join(" · ", parts);
    }

    private string FilterNote()
    {
        var label = FilterLabel();
        return label.Length > 0 ? label + " · " : "";
    }

    private List<ResultItem> FilterItems(IEnumerable<ResultItem> items)
    {
        if (!CurrentFilter.IsActive) return items.ToList();
        long nowTicks = DateTime.UtcNow.Ticks;
        return items.Where(i => i.IsCalc ||
            (CurrentFilter.MatchesKind(i.Ext, i.IsDir) &&
             CurrentFilter.MatchesTime(i.MtimeTicks, nowTicks) &&
             CurrentFilter.MatchesSize(i.SizeBytes, i.IsDir))).ToList();
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingQueryToken)
        {
            UpdateQueryPlaceholder();
            return;
        }

        if (SearchHelpCard is not null)
        {
            _helpShow.Stop();
            _helpHide.Stop();
            SearchHelpCard.Visibility = Visibility.Collapsed;
        }
        if (!_histSetting) _histIndex = -1;

        TryExtractLeadingQueryToken();
        UpdateQueryPlaceholder();
        ScheduleQueryTokenUpdate();
        _debounce.Stop();
        _debounce.Start();
    }

    private void QueryBox_SelectionChanged(object sender, RoutedEventArgs e)
        => ScheduleQueryTokenUpdate();

    private void QueryBox_ScrollChanged(object sender, ScrollChangedEventArgs e)
        => ScheduleQueryTokenUpdate();

    private void QueryBox_SizeChanged(object sender, SizeChangedEventArgs e)
        => ScheduleQueryTokenUpdate();

    private void ScheduleQueryTokenUpdate()
    {
        if (QueryToken is null) return;
        Dispatcher.BeginInvoke(new Action(UpdateQueryToken), DispatcherPriority.Render);
    }

    private void UpdateQueryToken()
    {
        if (QueryToken is null || QueryTokenText is null || QueryTokenIcon is null ||
            QueryTokenClose is null || QueryBox is null)
            return;

        if (_activeQueryToken is not { } match)
        {
            HideQueryToken();
            return;
        }

        _queryTokenLength = match.Length;
        string display = _app.Settings.QueryTokenDisplay;
        bool iconMode = display == "icon";
        bool englishMode = display == "english";

        string label = englishMode ? match.Token : match.Label;
        QueryTokenText.FontSize =
            !englishMode && !iconMode && label.Length <= 2 ? 13 : 15;
        QueryTokenText.Text = label;
        QueryTokenText.Visibility = iconMode ? Visibility.Collapsed : Visibility.Visible;
        QueryTokenIcon.Visibility = iconMode ? Visibility.Visible : Visibility.Collapsed;

        double width;
        if (iconMode)
        {
            var custom = CommandIconCatalog.Get(match.Token);
            if (custom is not null)
            {
                QueryTokenIconPath.Data = custom;
            }
            else
            {
                QueryTokenIconPath.SetResourceReference(
                    System.Windows.Shapes.Path.DataProperty, QueryTokenIconKey(match.Kind));
            }
            width = 48;
        }
        else
        {
            QueryTokenText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double textWidth = englishMode
                ? Math.Max(26, QueryTokenText.DesiredSize.Width)
                : QueryTokenText.DesiredSize.Width;
            width = Math.Max(44, textWidth + 24);
        }

        double top = Math.Max(0, (QueryBox.ActualHeight - 32) / 2);
        bool tokenWasVisible = QueryToken.Visibility == Visibility.Visible &&
                               _queryTokenBaseWidth > 0;
        bool keepExpanded = _queryTokenCloseExpanded ||
                            QueryToken.IsMouseOver || QueryTokenClose.IsMouseOver;
        double expandedWidth = width + QueryTokenCloseReveal;
        _queryTokenBaseWidth = width;

        QueryToken.Margin = new Thickness(0, top, 0, 0);
        QueryTokenContent.HorizontalAlignment = HorizontalAlignment.Left;
        QueryTokenContent.Width = width;
        SetQueryTokenContentShift(0);

        var (backgroundKey, foregroundKey) = QueryTokenPalette(match.Kind);
        QueryToken.Background = (Brush)FindResource(backgroundKey);
        var foreground = (Brush)FindResource(foregroundKey);
        QueryTokenText.Foreground = foreground;
        QueryTokenIconPath.Fill = foreground;
        QueryTokenClose.Foreground = foreground;
        QueryToken.Visibility = Visibility.Visible;

        // 标签占左侧独立空间，关键词整体向右让位；悬停展开时继续右移。
        if (!tokenWasVisible)
        {
            QueryToken.BeginAnimation(FrameworkElement.WidthProperty, null);
            QueryToken.Width = width;
            _queryTokenCloseExpanded = false;
            QueryTokenClose.BeginAnimation(UIElement.OpacityProperty, null);
            QueryTokenClose.Opacity = 1;
            QueryTokenClose.Visibility = Visibility.Collapsed;
            ApplyQueryTextOffset(width + QueryTokenGap, false);
        }
        else if (_queryTokenCloseExpanded)
        {
            // 已经在展开状态：只更新宽度基准，不再重启动画。
            if (!QueryToken.HasAnimatedProperties) QueryToken.Width = expandedWidth;
            QueryTokenClose.Opacity = 1;
            ApplyQueryTextOffset(expandedWidth + QueryTokenGap, false);
        }
        else if (keepExpanded)
        {
            QueryToken.Width = width;
            ApplyQueryTextOffset(width + QueryTokenGap, false);
            ShowQueryTokenClose();
        }
        else
        {
            QueryToken.BeginAnimation(FrameworkElement.WidthProperty, null);
            QueryToken.Width = width;
            ApplyQueryTextOffset(width + QueryTokenGap, false);
            HideQueryTokenClose(true);
        }

        PositionQueryTokenClose();
        HideQueryTokenCaret();
        UpdateQueryPlaceholder();
    }

    private void QueryToken_MouseEnter(object sender, MouseEventArgs e)
    {
        ShowQueryTokenClose();
    }

    private void QueryToken_MouseLeave(object sender, MouseEventArgs e)
    {
        // 由 Window_PreviewMouseMove 统一判断指针是否真的离开胶囊；
        // 胶囊展开时布局变化会补发 MouseLeave，不能据此直接收起。
    }

    private bool IsPointerOverQueryToken()
    {
        if (QueryToken is null) return false;
        if (QueryToken.IsMouseOver || QueryTokenClose?.IsMouseOver == true) return true;
        var p = Mouse.GetPosition(QueryToken);
        return p.X >= 0 && p.Y >= 0 &&
               p.X <= QueryToken.ActualWidth && p.Y <= QueryToken.ActualHeight;
    }

    private void QueryToken_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 关闭叉在胶囊内部，点叉时不能先被标签的只读处理吞掉。
        if (QueryTokenClose?.IsMouseOver == true) return;
        // 命令标签是只读块，点击它只把焦点交还给后面的关键词。
        QueryBox.Focus();
        QueryBox.CaretIndex = 0;
        e.Handled = true;
    }

    private void QueryTokenClose_MouseEnter(object sender, MouseEventArgs e)
    {
        _tokenCloseHide.Stop();
        ShowQueryTokenClose();
    }

    private void QueryTokenClose_MouseLeave(object sender, MouseEventArgs e)
    {
        // 指针从叉移回胶囊内部时保持展开；真正移出由窗口级鼠标移动处理。
    }

    private void QueryTokenClose_Click(object sender, RoutedEventArgs e)
    {
        // 标签是独立只读块：关闭只移除标签，后面的关键词保留，并整体左移复位。
        ResetActiveQueryToken(false);
        QueryBox.CaretIndex = 0;
        QueryBox.Focus();
        ApplyQueryTextOffset(2, false);
        HideQueryToken();
        UpdateQueryPlaceholder();
        _debounce.Stop();
        _debounce.Start();
    }

    private void ShowQueryTokenClose()
    {
        if (QueryTokenClose is null || QueryToken is null ||
            QueryToken.Visibility != Visibility.Visible)
            return;

        _tokenCloseHide.Stop();
        double baseWidth = _queryTokenBaseWidth > 0
            ? _queryTokenBaseWidth
            : QueryToken.Width;
        double targetWidth = baseWidth + QueryTokenCloseReveal;
        PositionQueryTokenClose();

        if (_queryTokenCloseExpanded &&
            QueryTokenClose.Visibility == Visibility.Visible)
            return;

        _queryTokenCloseExpanded = true;
        QueryTokenClose.Visibility = Visibility.Visible;
        QueryTokenClose.Opacity = 1;
        // 只做胶囊宽度这一条动画：关闭叉放在胶囊内部，随圆角展开被自然露出来。
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        ApplyQueryTextOffset(targetWidth + QueryTokenGap, true);
        QueryToken.BeginAnimation(FrameworkElement.WidthProperty,
            new DoubleAnimation(QueryToken.Width, targetWidth, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = easeOut
            });
    }

    private void HideQueryTokenClose(bool immediate = false)
    {
        if (QueryTokenClose is null) return;
        if (!immediate && IsPointerOverQueryToken()) return;
        _tokenCloseHide.Stop();
        _queryTokenCloseExpanded = false;

        if (immediate)
        {
            if (QueryToken is not null)
            {
                QueryToken.BeginAnimation(FrameworkElement.WidthProperty, null);
                QueryToken.Width = _queryTokenBaseWidth;
            }
            SetQueryTokenContentShift(0);
            ApplyQueryTextOffset(_queryTokenBaseWidth + QueryTokenGap, false);
            QueryTokenClose.BeginAnimation(UIElement.OpacityProperty, null);
            QueryTokenClose.Opacity = 1;
            QueryTokenClose.Visibility = Visibility.Collapsed;
            return;
        }

        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        if (QueryToken is not null)
        {
            var widthAnim = new DoubleAnimation(QueryToken.Width, _queryTokenBaseWidth,
                TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = easeIn
            };
            widthAnim.Completed += (_, __) =>
            {
                if (_queryTokenCloseExpanded) return;
                QueryTokenClose.Visibility = Visibility.Collapsed;
            };
            QueryToken.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
        }
        ApplyQueryTextOffset(_queryTokenBaseWidth + QueryTokenGap, true);
    }

    private void ShiftQueryTokenContent(double target, int milliseconds)
    {
        if (QueryTokenContentShift is null) return;
        QueryTokenContentShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase
                {
                    EasingMode = target == 0 ? EasingMode.EaseIn : EasingMode.EaseOut
                }
            });
    }

    private void SetQueryTokenContentShift(double value)
    {
        if (QueryTokenContentShift is null) return;
        QueryTokenContentShift.BeginAnimation(TranslateTransform.XProperty, null);
        QueryTokenContentShift.X = value;
    }

    private void PositionQueryTokenClose()
    {
        if (QueryTokenClose is null || QueryToken is null) return;
        double baseWidth = _queryTokenBaseWidth > 0
            ? _queryTokenBaseWidth
            : QueryToken.Width;
        double closeWidth = QueryTokenClose.Width > 0 ? QueryTokenClose.Width : 20;

        // 图标/文字固定在基础胶囊的中心，关闭叉在展开后的镜像位置；
        // 展开后两者到胶囊中心距离相等。关闭叉现在是胶囊内部子元素，
        // 坐标从胶囊自身左上角算，不再叠加 QueryToken 的外部 Margin。
        double left = baseWidth / 2 + QueryTokenCloseReveal - closeWidth / 2;
        double top = (QueryToken.Height - QueryTokenClose.Height) / 2;
        QueryTokenClose.Margin = new Thickness(left, top, 0, 0);
    }

    private void SearchHelpCard_Loaded(object sender, RoutedEventArgs e)
        => DecorateHelpChips();

    /// <summary>给提示卡的每个命令胶囊补一个独立图标；模板只生成一次。</summary>
    private void DecorateHelpChips()
    {
        if (SearchHelpCard is null) return;
        SearchHelpCard.ApplyTemplate();
        AttachHelpChipIcons(SearchHelpCard);
    }

    private void AttachHelpChipIcons(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border { Tag: string token } border &&
                border.Child is TextBlock text &&
                !string.IsNullOrWhiteSpace(token))
            {
                var panel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                panel.Children.Add(CreateHelpChipIcon(token));
                border.Child = null;
                panel.Children.Add(text);
                border.Child = panel;
                continue;
            }
            AttachHelpChipIcons(child);
        }
    }

    private static FrameworkElement CreateHelpChipIcon(string token)
    {
        var geometry = CommandIconCatalog.Get(token);
        if (geometry is null) return new Border { Width = 0 };

        var path = new System.Windows.Shapes.Path
        {
            Data = geometry,
            Stretch = Stretch.Uniform,
            Tag = token
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentTextBrush");
        return new Viewbox
        {
            Width = 13,
            Height = 13,
            Child = path,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static void RefreshHelpChipIcons(DependencyObject? root)
    {
        if (root is null) return;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Shapes.Path { Tag: string token } path)
            {
                path.Data = CommandIconCatalog.Get(token);
                continue;
            }
            RefreshHelpChipIcons(child);
        }
    }

    private static string QueryTokenIconKey(QueryTokenKind kind) => kind switch
    {
        QueryTokenKind.Filter => "QueryIconFilterGeometry",
        QueryTokenKind.Web => "QueryIconWebGeometry",
        QueryTokenKind.Command => "QueryIconCommandGeometry",
        _ => "QueryIconDirectoryGeometry"
    };

    private void HideQueryToken()
    {
        if (QueryToken is not null) QueryToken.Visibility = Visibility.Collapsed;
        HideQueryTokenClose(true);
        HideQueryTokenCaret();
        ApplyQueryTextOffset(2, false);
    }

    private void ShowQueryTokenCaret()
    {
        if (QueryTokenCaret is null) return;
        QueryTokenCaret.Visibility = Visibility.Visible;
        if (_tokenCaretBlinking) return;

        _tokenCaretBlinking = true;
        QueryTokenCaret.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(520))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    private void HideQueryTokenCaret()
    {
        if (QueryTokenCaret is not null)
        {
            QueryTokenCaret.Visibility = Visibility.Collapsed;
            QueryTokenCaret.BeginAnimation(UIElement.OpacityProperty, null);
            QueryTokenCaret.Opacity = 1;
        }
        _tokenCaretBlinking = false;
    }

    private (int Length, QueryTokenKind Kind, string Label, string Token)? FindQueryToken(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        foreach (var prefix in QueryFilterPrefixes)
        {
            if (text.StartsWith(prefix.Key, StringComparison.OrdinalIgnoreCase))
                return (prefix.Key.Length, QueryTokenKind.Filter, prefix.Value, prefix.Key);
        }

        int end = 0;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
        if (end == 0) return null;

        string key = text[..end];
        var custom = _app.Settings.Commands.FirstOrDefault(c =>
            c.Enabled && string.Equals(c.Keyword, key, StringComparison.OrdinalIgnoreCase));
        if (custom is not null)
            return (end, QueryTokenKind.Command, custom.Title.Length > 0 ? custom.Title : custom.Keyword, key.ToLowerInvariant());

        var web = _app.Settings.WebSearches?
            .FirstOrDefault(w => w.Enabled &&
                string.Equals(w.Keyword, key, StringComparison.OrdinalIgnoreCase));
        if (web is not null)
            return (end, QueryTokenKind.Web, web.Title.Length > 0 ? web.Title : web.Keyword, key.ToLowerInvariant());

        if (QueryExactTokens.TryGetValue(key, out var token))
            return (end, token.Kind, token.Label, key.ToLowerInvariant());
        return null;
    }

    private static (string Background, string Foreground) QueryTokenPalette(QueryTokenKind kind)
        => kind switch
        {
            QueryTokenKind.Filter => ("QueryTokenFilterBgBrush", "QueryTokenFilterTextBrush"),
            QueryTokenKind.Web => ("QueryTokenWebBgBrush", "QueryTokenWebTextBrush"),
            QueryTokenKind.Command => ("QueryTokenCommandBgBrush", "QueryTokenCommandTextBrush"),
            _ => ("QueryTokenDirBgBrush", "QueryTokenDirTextBrush")
        };


    private async Task ExecuteSearchAsync()
    {
        _recentMode = false;
        var q = EffectiveQueryText().Trim();
        if (q.Length == 0)
        {
            if (_favoritesMode) LoadFavorites();
            else LoadRecent();
            return;
        }

        _favoritesMode = false;
        UpdateScopeUi();
        UpdateFavoritesUi();

        // 命令：网页命令只生成浏览器动作；内置命令与自定义命令生成可执行动作
        var command = CommandRouter.Parse(q, _app.Settings.Commands, _app.Settings.WebSearches);
        if (command != null)
        {
            _searchGen++;
            _initialsHint = null;
            bool isWeb = command.Kind == SearchCommandKind.Web;
            bool isCustom = command.Kind == SearchCommandKind.Custom;
            bool isTerminal = command.Kind is
                SearchCommandKind.CommandPrompt or SearchCommandKind.CommandPromptAdmin or
                SearchCommandKind.PowerShell or SearchCommandKind.PowerShellAdmin;
            bool needsExplorer = command.Kind is
                SearchCommandKind.ParentFolder or SearchCommandKind.MakeDirectory or SearchCommandKind.TouchFile ||
                (isCustom && command.Definition?.UsesCurrentFolder == true);
            string explorerFolder = needsExplorer ? CommandExplorerFolder() : "";
            string workingDir = isCustom
                ? CommandExecutor.ResolveWorkingDirectory(
                    command.Definition!, command.Argument, explorerFolder, CommandWorkingDirectory())
                : isTerminal
                    ? CommandWorkingDirectory()
                    : needsExplorer ? explorerFolder : "";
            string action = command.Kind switch
            {
                SearchCommandKind.Settings => "settings",
                SearchCommandKind.CommandPrompt => "cmd",
                SearchCommandKind.CommandPromptAdmin => "cmda",
                SearchCommandKind.PowerShell => "psh",
                SearchCommandKind.PowerShellAdmin => "psha",
                SearchCommandKind.NetworkConnections => "connections",
                SearchCommandKind.UninstallPrograms => "uninstall",
                SearchCommandKind.EditHosts => "hosts",
                SearchCommandKind.ParentFolder => "parent",
                SearchCommandKind.MakeDirectory => "mkdir",
                SearchCommandKind.TouchFile => "touch",
                SearchCommandKind.Custom => "custom",
                SearchCommandKind.Shutdown => "shutdown",
                SearchCommandKind.Reboot => "reboot",
                SearchCommandKind.RebuildIndex => "rebuild",
                _ => "url"
            };
            string sub = isCustom
                ? CustomCommandSubtitle(command, explorerFolder)
                : command.Kind switch
                {
                    SearchCommandKind.Settings => "内置命令 · Enter 打开设置",
                    SearchCommandKind.CommandPrompt => $"内置命令 · 在 {CommandFolderLabel(workingDir)} 打开",
                    SearchCommandKind.CommandPromptAdmin => "内置命令 · 管理员终端 · 会弹出 UAC",
                    SearchCommandKind.PowerShell => $"内置命令 · 在 {CommandFolderLabel(workingDir)} 打开",
                    SearchCommandKind.PowerShellAdmin => "内置命令 · 管理员终端 · 会弹出 UAC",
                    SearchCommandKind.NetworkConnections => "内置命令 · Enter 打开网络连接",
                    SearchCommandKind.UninstallPrograms => "内置命令 · Enter 打开程序和功能",
                    SearchCommandKind.EditHosts => "内置命令 · 管理员编辑 · 保存后生效",
                    SearchCommandKind.ParentFolder => explorerFolder.Length == 0
                        ? "内置命令 · 需要资源管理器当前文件夹"
                        : $"内置命令 · 从 {CommandFolderLabel(explorerFolder)} 打开上一级",
                    SearchCommandKind.MakeDirectory => command.Argument.Length == 0
                        ? "内置命令 · 用法：mkdir 文件夹名"
                        : explorerFolder.Length == 0
                            ? "内置命令 · 需要资源管理器当前文件夹"
                            : $"内置命令 · 在 {CommandFolderLabel(explorerFolder)} 新建“{command.Argument}”",
                    SearchCommandKind.TouchFile => command.Argument.Length == 0
                        ? "内置命令 · 用法：touch 文件名"
                        : explorerFolder.Length == 0
                            ? "内置命令 · 需要资源管理器当前文件夹"
                            : $"内置命令 · 在 {CommandFolderLabel(explorerFolder)} 新建“{command.Argument}”",
                    SearchCommandKind.Shutdown => "内置命令 · Enter 关机 · 会再次确认",
                    SearchCommandKind.Reboot => "内置命令 · Enter 重启 · 会再次确认",
                    SearchCommandKind.RebuildIndex => "内置命令 · Enter 重建索引",
                    _ => "网页命令 · 回车在浏览器打开"
                };
            var commandItems = new List<ResultItem>
            {
                new()
                {
                    Name = command.Title,
                    Dir = sub,
                    IsCommand = true,
                    IsWeb = isWeb,
                    CommandUrl = command.Url,
                    CommandHint = isCustom ? "自定义命令" : command.Engine,
                    CommandAction = action,
                    CommandKeyword = command.Prefix,
                    CommandArgument = command.Argument,
                    CommandWorkingDirectory = workingDir,
                    CustomCommand = command.Definition,
                    Icon = isWeb ? IconProvider.WebIcon() : IconProvider.CommandIcon(),
                    SizeText = isWeb ? "网页" : "命令",
                    DateText = ""
                }
            };
            _filterSuppressed = true;
            ApplyItems(commandItems);
            ApplyFilterRail();
            if (isCustom)
            {
                StatusText.Text = CommandStatusText(command, explorerFolder);
            }
            else
            {
                StatusText.Text = command.Kind switch
                {
                    SearchCommandKind.Settings => "内置命令 · opt · Enter 打开设置",
                    SearchCommandKind.CommandPrompt => $"内置命令 · cmd · Enter 在 {CommandFolderLabel(workingDir)} 打开",
                    SearchCommandKind.CommandPromptAdmin => "内置命令 · cmda · Enter 以管理员身份打开",
                    SearchCommandKind.PowerShell => $"内置命令 · psh · Enter 在 {CommandFolderLabel(workingDir)} 打开",
                    SearchCommandKind.PowerShellAdmin => "内置命令 · psha · Enter 以管理员身份打开",
                    SearchCommandKind.NetworkConnections => "内置命令 · connections · Enter 打开网络连接",
                    SearchCommandKind.UninstallPrograms => "内置命令 · uninstall · Enter 打开程序和功能",
                    SearchCommandKind.EditHosts => "内置命令 · hosts · Enter 以管理员身份编辑",
                    SearchCommandKind.ParentFolder => explorerFolder.Length == 0
                        ? "内置命令 · .. · 需要资源管理器当前文件夹"
                        : $"内置命令 · .. · Enter 打开 {CommandFolderLabel(explorerFolder)} 的上一级",
                    SearchCommandKind.MakeDirectory => command.Argument.Length == 0
                        ? "内置命令 · mkdir · 用法：mkdir 文件夹名"
                        : explorerFolder.Length == 0
                            ? "内置命令 · mkdir · 需要资源管理器当前文件夹"
                            : $"内置命令 · mkdir · Enter 在 {CommandFolderLabel(explorerFolder)} 新建“{command.Argument}”",
                    SearchCommandKind.TouchFile => command.Argument.Length == 0
                        ? "内置命令 · touch · 用法：touch 文件名"
                        : explorerFolder.Length == 0
                            ? "内置命令 · touch · 需要资源管理器当前文件夹"
                            : $"内置命令 · touch · Enter 在 {CommandFolderLabel(explorerFolder)} 新建“{command.Argument}”",
                    SearchCommandKind.Shutdown => "内置命令 · shutdown · Enter 关机（会确认）",
                    SearchCommandKind.Reboot => "内置命令 · reboot · Enter 重启（会确认）",
                    SearchCommandKind.RebuildIndex => "内置命令 · rebuild · Enter 重建搜索索引",
                    _ => $"网页命令 · {command.Engine} · Enter 打开"
                };
            }
            return;
        }

        _filterSuppressed = false;
        ApplyFilterRail();
        var filter = CurrentFilter;
        int gen = ++_searchGen;
        var t0 = Stopwatch.GetTimestamp();
        var scope = _scope;
        List<SearchHit> hits;
        string? initialsGuess = null;
        try
        {
            (hits, initialsGuess) = await Task.Run(() =>
            {
                var found = _app.Searcher.Search(q, _app.Settings.MaxResults, scope, filter);
                if (found.Count > 0) return (found, (string?)null);
                // 全拼没搜到？试着切回首字母，给用户一个"按首字母重搜"的出口
                var ini = PinyinIndex.InitialsOfPinyin(q);
                if (ini == null) return (found, (string?)null);
                var alt = _app.Searcher.Search(ini, 3, scope, filter);
                return (found, alt.Count > 0 ? ini : (string?)null);
            });
        }
        catch { hits = new List<SearchHit>(); }
        if (gen != _searchGen) return;
        _initialsHint = initialsGuess;

        // 应用启动索引：和文件结果合并，但优先显示应用。指定盘符范围时只搜文件，
        // 因为应用不属于某个盘；类型/时间/大小筛选由 AppCatalog 自己判断。
        var appHits = new List<SearchHit>();
        if (scope.Length == 0 && _app.Apps.Count > 0)
        {
            try { appHits = _app.Apps.Search(q, 8, filter); }
            catch { appHits = new List<SearchHit>(); }
        }
        if (appHits.Count > 0)
        {
            var shortcuts = appHits
                .Where(h => !string.IsNullOrEmpty(h.ShortcutPath))
                .Select(h => h.ShortcutPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var targets = appHits
                .Where(h => !h.IsUwp && !string.IsNullOrEmpty(h.LaunchTarget))
                .Select(h => h.LaunchTarget)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 同一个 .lnk / .exe 已经在应用区出现，就不再作为普通文件重复一次。
            hits.RemoveAll(h =>
                (h.Ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && shortcuts.Contains(h.Path)) ||
                (!h.IsDir && targets.Contains(h.Path)));
            hits.InsertRange(0, appHits);
        }

        var calc = filter.IsActive ? null : Calc.TryEvaluate(q);
        var items = new List<ResultItem>();
        if (calc != null)
        {
            items.Add(new ResultItem
            {
                Name = "= " + calc,
                Dir = "计算结果 · 回车复制",
                IsCalc = true,
                Icon = IconProvider.CalcIcon(),
                SizeText = "",
                DateText = ""
            });
        }
        foreach (var h in hits) items.Add(ToItem(h, q));

        var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        ApplyItems(items);
        var scopeNote = scope.Length > 0 ? $"{DriveLabel(scope)} · " : "";
        var filterNote = FilterNote();
        var appNote = appHits.Count > 0 ? $" · {appHits.Count} 个应用" : "";
        if (calc != null && hits.Count == 0)
            StatusText.Text = $"计算结果 · {ms:F0} ms";
        else if (items.Count > 0)
            StatusText.Text = $"{scopeNote}{filterNote}{hits.Count} 条结果{appNote} · {ms:F0} ms";
        else if (_app.IsIndexing)
        {
            EmptyTitle.Text = "正在建立索引…";
            EmptySub.Text = "首次运行需要一两分钟，建好后随时秒搜";
            StatusText.Text = "正在建立索引…稍后再试";
            SetEmptyActions(false);
        }
        else
        {
            EmptyTitle.Text = filter.IsActive ? "当前筛选下没有匹配项" : "没有找到匹配项";
            if (filter.IsActive)
            {
                EmptySub.Text = "调整左侧类型、时间或大小，或点「重置」清除筛选";
                StatusText.Text = $"{scopeNote}{filterNote}没有匹配项";
            }
            else if (_initialsHint != null)
            {
                EmptySub.Text = $"要不要按首字母「{_initialsHint}」再搜一次？";
                StatusText.Text = $"{scopeNote}没有完全匹配 · 可试拼音首字母 {_initialsHint}";
            }
            else if (scope.Length > 0)
            {
                EmptySub.Text = $"当前只在 {DriveLabel(scope)}内搜索，换个范围试试？";
                StatusText.Text = $"{scopeNote}没有找到匹配项";
            }
            else
            {
                EmptySub.Text = "试试更短的关键词、拼音全拼或首字母";
                StatusText.Text = "没有找到匹配项";
            }
            SetEmptyActions(true);
        }
    }

    /// <summary>空状态下的出口：检查索引范围 / 搜索全部盘符 / 按首字母重搜。</summary>
    private void SetEmptyActions(bool noMatch)
    {
        EmptyActions.Visibility = noMatch ? Visibility.Visible : Visibility.Collapsed;
        EmptyInitialsBtn.Visibility = noMatch && _initialsHint != null
            ? Visibility.Visible : Visibility.Collapsed;
        EmptyAllBtn.Visibility = noMatch && _scope.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
        if (noMatch) ShowHistoryChips(); else HistoryBlock.Visibility = Visibility.Collapsed;
    }

    private void ShowHistoryChips()
    {
        HistoryChips.Children.Clear();
        var current = EffectiveQueryText().Trim();
        var pool = _app.Settings.SearchHistory
            .Where(h => !string.Equals(h, current, StringComparison.OrdinalIgnoreCase))
            .Take(5).ToList();
        if (pool.Count == 0) { HistoryBlock.Visibility = Visibility.Collapsed; return; }

        foreach (var h in pool)
        {
            var btn = new Button
            {
                Content = h,
                Style = (Style)Application.Current.Resources["PillButton"],
                Margin = new Thickness(0, 0, 6, 6),
                FontSize = 11,
                Padding = new Thickness(11, 4, 11, 4),
                Height = 26,
                Focusable = false,
                Tag = h
            };
            btn.Click += (_, __) =>
            {
                ReplaceQueryText(h);
            };
            HistoryChips.Children.Add(btn);
        }
        HistoryBlock.Visibility = Visibility.Visible;
    }

    private void ReloadIdleView()
    {
        if (string.IsNullOrEmpty(EffectiveQueryText()))
        {
            if (_favoritesMode) LoadFavorites();
            else LoadRecent();
        }
        else _ = ExecuteSearchAsync();
    }

    private void UpdateFavoritesUi()
    {
        int count = _app.Settings.FavoritePaths.Count(p => File.Exists(p) || Directory.Exists(p));
        FavoritesBtn.Visibility = count > 0 || _favoritesMode ? Visibility.Visible : Visibility.Collapsed;
        FavoritesBtn.Content = _favoritesMode ? "返回最近" : $"收藏夹 ({count})";
    }

    /// <summary>打开收藏夹视图；再点一次回到最近使用。</summary>
    public void ShowFavorites()
    {
        _favoritesMode = true;
        if (EffectiveQueryText().Length > 0) ClearQuery();
        LoadFavorites();
        QueryBox.Focus();
    }

    private void Favorites_Click(object sender, RoutedEventArgs e)
    {
        if (_favoritesMode)
        {
            _favoritesMode = false;
            if (EffectiveQueryText().Length > 0) ClearQuery();
            LoadRecent();
        }
        else ShowFavorites();
    }

    private void LoadFavorites()
    {
        _filterSuppressed = false;
        ApplyFilterRail();
        var all = new List<ResultItem>();
        foreach (var path in _app.Settings.FavoritePaths.Take(30))
        {
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            var item = ToItem(path);
            item.IsFavorite = true;
            all.Add(item);
        }
        var items = FilterItems(all);
        var filterNote = FilterNote();

        _recentMode = false;
        _favoritesMode = true;
        UpdateScopeUi();
        ApplyItems(items);
        UpdateFavoritesUi();
        if (items.Count == 0)
        {
            EmptyTitle.Text = all.Count > 0 && CurrentFilter.IsActive ? "没有符合筛选的收藏" : "还没有收藏";
            EmptySub.Text = all.Count > 0 && CurrentFilter.IsActive
                ? "调整左侧类型、时间或大小，或点「重置」清除筛选"
                : "在搜索结果或最近记录上右键，选择「收藏」";
            StatusText.Text = all.Count > 0 && CurrentFilter.IsActive
                ? $"收藏夹 · {filterNote}没有匹配"
                : "收藏夹为空 · 右键结果即可加入";
            EmptyActions.Visibility = Visibility.Collapsed;
            HistoryBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            StatusText.Text = $"收藏夹 · {items.Count} 项 · {filterNote}右键可取消收藏";
            SetEmptyActions(false);
        }
    }

    private void ToggleFavorite(ResultItem item)
    {
        if (item.IsCalc || item.IsApp) return;
        bool added = _app.Settings.ToggleFavorite(item.Path);
        if (!added && !_app.Settings.IsFavorite(item.Path) && !File.Exists(item.Path) &&
            !Directory.Exists(item.Path))
        {
            StatusText.Text = "项目已不存在，无法收藏";
            return;
        }
        _app.Settings.Save();
        item.IsFavorite = added;
        UpdateFavoritesUi();
        StatusText.Text = added ? "已加入收藏夹" : "已从收藏夹移除";
        if (_favoritesMode) LoadFavorites();
    }

    /// <summary>没有输入关键词时，像资源管理器一样浏览当前盘/当前文件夹。</summary>
    private void LoadScopeContents()
    {
        _browseBack.Clear();
        _browseMode = false;
        LoadFolder(_scope);
    }

    private void LoadFolder(string path, bool recordHistory = true)
    {
        if (!Directory.Exists(path)) return;

        if (recordHistory && _browseMode && _browsePath.Length > 0 &&
            !string.Equals(_browsePath.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            _browseBack.Add(_browsePath);
        }

        _browsePath = path;

        var all = new List<ResultItem>();
        try
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
                ReturnSpecialDirectories = false,
                MatchType = MatchType.Simple,
            };
            var dir = new DirectoryInfo(path);
            foreach (var info in dir.EnumerateFileSystemInfos("*", options))
            {
                try
                {
                    var item = ToItem(info.FullName);
                    item.ShowDir = false;
                    all.Add(item);
                }
                catch { }
            }
        }
        catch { }

        all = all
            .OrderByDescending(i => i.IsDir)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var items = FilterItems(all).Take(CurrentFilter.IsActive ? 200 : 200).ToList();
        _recentMode = false;
        ApplyItems(items);
        _browseMode = true;

        // 盘符根目录不显示浏览栏：只有真正进入过盘内文件夹后才出现路径。
        var parent = Directory.GetParent(path);
        if (parent is null)
        {
            BrowseBar.Visibility = Visibility.Collapsed;
            ResultsList.Margin = new Thickness(0);
        }
        else
        {
            BrowseBar.Visibility = Visibility.Visible;
            BuildBreadcrumb(path);
            BrowseBackBtn.IsEnabled = _browseBack.Count > 0;
            BrowseUpBtn.IsEnabled = true;
            ResultsList.Margin = new Thickness(0, 34, 0, 0);
        }

        if (items.Count == 0)
        {
            EmptyTitle.Text = "这个文件夹是空的";
            EmptySub.Text = CurrentFilter.IsActive
                ? "调整左侧类型、时间或大小，或点「重置」清除筛选"
                : "换一个文件夹，或输入关键词搜索";
            StatusText.Text = $"{path} · 0 项";
            EmptyActions.Visibility = Visibility.Collapsed;
            HistoryBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            StatusText.Text = $"{path} · {items.Count} 项 · 双击文件夹进入 · 输入关键词搜索";
            SetEmptyActions(false);
        }
        UpdateFavoritesUi();
    }

    private void BrowseUp_Click(object sender, RoutedEventArgs e)
    {
        var parent = Directory.GetParent(_browsePath);
        if (parent is null || parent.FullName.Length < 3) return;
        LoadFolder(parent.FullName);
        QueryBox.Focus();
    }

    private void BrowseBack_Click(object sender, RoutedEventArgs e)
    {
        if (_browseBack.Count == 0) return;
        var previous = _browseBack[^1];
        _browseBack.RemoveAt(_browseBack.Count - 1);
        LoadFolder(previous, recordHistory: false);
        QueryBox.Focus();
    }

    private void Breadcrumb_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer) return;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>把完整路径拆成可点击的层级按钮，层级太多时中间折叠成 …。</summary>
    private void BuildBreadcrumb(string path)
    {
        BreadcrumbPanel.Children.Clear();
        var full = Path.GetFullPath(path).TrimEnd('\\');
        var parts = full.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;

        var crumbs = new List<(string Label, string Target)>();
        var target = parts[0] + "\\";
        crumbs.Add((parts[0], target));
        for (int i = 1; i < parts.Length; i++)
        {
            target = Path.Combine(target, parts[i]);
            crumbs.Add((parts[i], target));
        }

        if (crumbs.Count <= 4)
        {
            for (int i = 0; i < crumbs.Count; i++) AddCrumb(crumbs[i], i > 0);
            return;
        }

        AddCrumb(crumbs[0], false);
        AddEllipsisCrumb(crumbs.GetRange(1, crumbs.Count - 3));
        AddCrumb(crumbs[^2], true);
        AddCrumb(crumbs[^1], true);
    }

    private void AddCrumb((string Label, string Target) crumb, bool withSeparator)
    {
        if (withSeparator) BreadcrumbPanel.Children.Add(MakeCrumbSeparator());
        var button = new Button
        {
            Content = crumb.Label,
            Style = (Style)FindResource("PathCrumbButton"),
            Tag = crumb.Target,
            ToolTip = crumb.Target
        };
        button.Click += (_, __) =>
        {
            LoadFolder(crumb.Target);
            QueryBox.Focus();
        };
        BreadcrumbPanel.Children.Add(button);
    }

    private void AddEllipsisCrumb(List<(string Label, string Target)> hidden)
    {
        BreadcrumbPanel.Children.Add(MakeCrumbSeparator());
        var button = new Button
        {
            Content = "…",
            Style = (Style)FindResource("PathCrumbButton"),
            ToolTip = "显示中间的层级"
        };
        var menu = new ContextMenu();
        foreach (var crumb in hidden)
        {
            var item = new MenuItem { Header = crumb.Label };
            item.Click += (_, __) =>
            {
                LoadFolder(crumb.Target);
                QueryBox.Focus();
            };
            menu.Items.Add(item);
        }
        button.ContextMenu = menu;
        button.Click += (_, __) =>
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        BreadcrumbPanel.Children.Add(button);
    }

    private static FrameworkElement MakeCrumbSeparator()
    {
        var icon = new System.Windows.Shapes.Path
        {
            Width = 9,
            Height = 9,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(2.5, 0, 2.5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "IconChevronRight");
        icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MutedBrush");
        return icon;
    }

    private void HideBrowseBar()
    {
        _browseMode = false;
        BrowseBar.Visibility = Visibility.Collapsed;
        ResultsList.Margin = new Thickness(0);
    }

    private void LoadRecent()
    {
        _filterSuppressed = false;
        ApplyFilterRail();
        _favoritesMode = false;
        UpdateScopeUi();

        // 选中某个盘且没有输入时，直接浏览这个盘的根目录内容，而不是只显示最近记录。
        if (_scope.Length == 3)
        {
            LoadScopeContents();
            return;
        }

        var all = _app.Usage.Recent(CurrentFilter.IsActive ? 60 : (_scope.Length > 0 ? 40 : 10))
            .Where(h => _scope.Length == 0 || h.Path.StartsWith(_scope, StringComparison.OrdinalIgnoreCase))
            .Take(CurrentFilter.IsActive ? 60 : 10).Select(h => ToItem(h)).ToList();
        foreach (var i in all) i.CanDelete = true;
        var items = FilterItems(all).Take(10).ToList();
        var filterNote = FilterNote();
        _recentMode = true;
        ApplyItems(items);
        if (items.Count == 0)
        {
            bool filtered = all.Count > 0 && CurrentFilter.IsActive;
            EmptyTitle.Text = filtered ? "没有符合筛选的最近记录" :
                (_scope.Length > 0 ? $"在 {DriveLabel(_scope)}内搜索" : "输入关键词，全盘秒搜");
            EmptySub.Text = filtered
                ? "调整左侧类型、时间或大小，或点「重置」清除筛选"
                : (_scope.Length > 0
                    ? "点左上角搜索图标或按 Ctrl+D 切换盘符"
                    : "支持文件名 / 路径 / 全拼 / 拼音首字母 / 算式");
            StatusText.Text = filtered
                ? $"最近使用 · {filterNote}没有匹配"
                : (_scope.Length > 0 ? $"{DriveLabel(_scope)} · 双击 Ctrl 唤起" : "双击 Ctrl 唤起 · Esc 关闭");
            EmptyActions.Visibility = Visibility.Collapsed;
            HistoryBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            EmptyTitle.Text = "暂无内容";
            EmptySub.Text = "输入关键词开始搜索";
            StatusText.Text = $"最近使用 · {filterNote}右键可删除";
            SetEmptyActions(false);
        }
        UpdateFavoritesUi();
    }

    private void ApplyItems(List<ResultItem> items)
    {
        StopSmoothScroll();
        HideBrowseBar();
        ResultsList.ItemsSource = items;
        ClearRecentBtn.Visibility = _recentMode && items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count == 0) ShowEmptyAnimated();
        else HideEmpty();
        if (items.Count > 0) ResultsList.SelectedIndex = 0;
        else ResultsList.SelectedIndex = -1;
        UpdatePreview();
        Dispatcher.BeginInvoke(new Action(() => StaggerResults(items.Count)), DispatcherPriority.Loaded);
    }

    // -------------------------------------------------- 最近记录：删除单条
    private void DeleteRecentItem(ResultItem item)
    {
        _app.Usage.Remove(item.Path);
        LoadRecent();
        StatusText.Text = "已删除这条最近记录";
    }


    private void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        _app.Usage.Clear();
        LoadRecent();
        StatusText.Text = "已清空最近记录";
    }

    private ResultItem ToItem(SearchHit h, string query = "")
    {
        if (h.IsApp)
        {
            return new ResultItem
            {
                Name = h.Name,
                Dir = h.IsUwp ? "Windows 应用" : "应用 · " + Path.GetFileName(h.LaunchTarget),
                Path = h.Path,
                Ext = h.Ext,
                IsApp = true,
                IsUwp = h.IsUwp,
                LaunchTarget = h.LaunchTarget,
                ShortcutPath = h.ShortcutPath,
                SizeText = "应用",
                DateText = "",
                Query = query,
                Icon = IconProvider.GetApp(h.ShortcutPath, h.LaunchTarget, h.IsUwp),
                IsFavorite = false
            };
        }

        var dir = Path.GetDirectoryName(h.Path) ?? "";
        var displayName = Path.GetFileName(h.Path.TrimEnd('\\'));
        if (string.IsNullOrEmpty(displayName)) displayName = h.Name;
        var mtime = h.Mtime > 0 ? new DateTime(h.Mtime, DateTimeKind.Utc).ToLocalTime() : default;
        return new ResultItem
        {
            Name = displayName,
            Dir = dir,
            Path = h.Path,
            Ext = h.Ext,
            IsDir = h.IsDir,
            SizeText = h.IsDir ? "文件夹" : HumanSize(h.Size),
            DateText = h.Mtime > 0 ? FormatDate(mtime) : "",
            MtimeTicks = h.Mtime,
            SizeBytes = h.Size,
            Query = query,
            Icon = IconProvider.Get(h.Path, h.Ext, h.IsDir),
            IsFavorite = _app.Settings.IsFavorite(h.Path)
        };
    }

    private ResultItem ToItem(string path)
    {
        bool isDir = Directory.Exists(path);
        string ext = isDir ? "" : Path.GetExtension(path).ToLowerInvariant();
        long size = 0;
        long mtime = 0;
        if (isDir)
        {
            try { mtime = Directory.GetLastWriteTimeUtc(path).Ticks; } catch { }
        }
        else
        {
            try
            {
                size = new FileInfo(path).Length;
                mtime = File.GetLastWriteTimeUtc(path).Ticks;
            }
            catch { }
        }
        return ToItem(new SearchHit
        {
            Name = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path,
            Path = path,
            Ext = ext,
            IsDir = isDir,
            Size = size,
            Mtime = mtime,
            Score = 0
        });
    }

    private static string FormatDate(DateTime t)
        => t.Year == DateTime.Now.Year ? t.ToString("MM-dd HH:mm") : t.ToString("yyyy-MM-dd HH:mm");

    private static string HumanSize(long n)
    {
        double v = n;
        foreach (var unit in new[] { "B", "KB", "MB", "GB", "TB" })
        {
            if (v < 1024) return unit == "B" ? $"{v:F0} B" : $"{v:F1} {unit}";
            v /= 1024;
        }
        return $"{v:F0} PB";
    }

    // -------------------------------------------------- 预览
    private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdatePreview();

    private void UpdatePreview()
    {
        if (ResultsList.SelectedItem is not ResultItem item)
        {
            PreviewBody.Visibility = Visibility.Collapsed;
            PreviewEmpty.Visibility = Visibility.Visible;
            return;
        }

        PreviewEmpty.Visibility = Visibility.Collapsed;
        PreviewBody.Visibility = Visibility.Visible;
        PreviewBody.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(150))
            { EasingFunction = EaseOut() });
        PreviewSlide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(170))
            { EasingFunction = EaseOut() });
        PvIcon.Source = item.Icon;
        PvName.Text = item.Name;
        PvPath.Text = item.IsCommand
            ? (item.CommandUrl.Length > 0 ? item.CommandUrl : item.Dir)
            : item.IsCalc ? "计算结果 · 回车复制"
            : item.IsApp && item.IsUwp ? "Windows 应用 · 由系统应用索引启动"
            : item.Path;
        PvType.Text = item.IsCommand
            ? (item.CommandAction == "url" ? "网页命令"
                : item.CommandAction == "custom" ? "自定义命令" : "内置命令")
            : item.IsCalc ? "算式"
            : item.IsApp ? (item.IsUwp ? "Windows 应用" : "应用程序")
            : IconProvider.GetTypeName(item.Path, item.Ext, item.IsDir);
        PvSize.Text = item.IsCalc || item.IsDir || item.IsCommand || item.IsApp ? "—" : item.SizeText;
        PvDate.Text = item.IsCalc || item.IsCommand || item.IsApp ? "—" : (item.DateText == "" ? "未知" : item.DateText);
        PreviewActions.Visibility = item.IsCalc || item.IsCommand ? Visibility.Collapsed : Visibility.Visible;
        CalcActions.Visibility = item.IsCalc ? Visibility.Visible : Visibility.Collapsed;
        CommandActions.Visibility = item.IsCommand ? Visibility.Visible : Visibility.Collapsed;

        bool builtinCommand = item.IsCommand && item.CommandAction != "url";
        OpenCommandButton.Content = builtinCommand ? "运行命令" : "在浏览器打开";
        CopyCommandButton.Content = builtinCommand ? "复制命令" : "复制网址";

        // 图片类文件给一张缩略图，预览面板才算有信息增量
        int gen = ++_thumbGen;
        PvThumb.Source = null;
        PvThumbBox.Visibility = Visibility.Collapsed;
        PvIcon.Visibility = Visibility.Visible;
        if (!item.IsCalc && !item.IsCommand && !item.IsDir && HasThumb(item.Ext)) _ = LoadThumbAsync(item, gen);
    }

    private static bool HasThumb(string ext)
        => ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff";

    private async Task LoadThumbAsync(ResultItem item, int gen)
    {
        var bmp = await Task.Run(() =>
        {
            try
            {
                var bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit();
                bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bi.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = 620;
                bi.UriSource = new Uri(item.Path);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        });
        if (bmp == null || gen != _thumbGen) return;
        PvThumb.Source = bmp;
        PvThumbBox.Visibility = Visibility.Visible;
        PvIcon.Visibility = Visibility.Collapsed;
    }

    private void CopyCalc_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is not ResultItem { IsCalc: true } item) return;
        Clipboard.SetText(item.Name.TrimStart('=', ' '));
        StatusText.Text = "已复制计算结果";
    }

    private void OpenCommand_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void CopyCommand_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is not ResultItem { IsCommand: true } item) return;
        try
        {
            if (item.CommandAction != "url" && item.CommandKeyword.Length > 0)
            {
                Clipboard.SetText(item.CommandKeyword);
                StatusText.Text = $"已复制命令 · {item.CommandKeyword}";
                return;
            }
            Clipboard.SetText(item.CommandUrl);
            StatusText.Text = "已复制网址";
        }
        catch { }
    }

    // -------------------------------------------------- 动作
    private void Open_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void Reveal_Click(object sender, RoutedEventArgs e) => RevealSelected();

    private void CopyPath_Click(object sender, RoutedEventArgs e) => CopySelectedPath();

    private void OpenSelected(bool asAdmin = false)
    {
        if (ResultsList.SelectedItem is not ResultItem item) return;
        try
        {
            if (item.IsCommand)
            {
                if (item.CommandAction == "custom" && item.CustomCommand is { } custom)
                {
                    RunCustomCommand(custom, item.CommandArgument);
                    return;
                }
                if (item.CommandAction is "shutdown" or "reboot")
                {
                    bool shutdown = item.CommandAction == "shutdown";
                    string verb = shutdown ? "关机" : "重启";
                    string action = shutdown ? "关闭" : "重启";
                    if (MessageBox.Show(this,
                            $"确定要立即{action}电脑吗？\n\n未保存的文档可能会丢失。",
                            $"QuickFind · {verb}", MessageBoxButton.YesNo,
                            MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    {
                        StatusText.Text = $"已取消{verb}";
                        return;
                    }
                    if (!ShellActions.ShutdownOrRestart(shutdown))
                    {
                        StatusText.Text = $"{verb}命令执行失败";
                        return;
                    }
                    StatusText.Text = $"正在{verb}…";
                    Hide();
                    return;
                }
                if (item.CommandAction == "rebuild")
                {
                    _ = RebuildIndexFromCommandAsync();
                    return;
                }
                if (item.CommandAction == "settings")
                {
                    _app.OpenSettings();
                    Hide();
                    return;
                }
                if (item.CommandAction is "cmd" or "psh" or "cmda" or "psha")
                {
                    bool admin = item.CommandAction is "cmda" or "psha";
                    string shell = item.CommandAction is "cmd" or "cmda" ? "cmd" : "psh";
                    if (!ShellActions.OpenShell(shell, item.CommandWorkingDirectory, admin))
                    {
                        StatusText.Text = admin
                            ? "管理员命令已取消，或系统拒绝启动"
                            : "无法打开终端，请检查系统命令是否可用";
                        return;
                    }
                    if (admin)
                    {
                        StatusText.Text = shell == "cmd"
                            ? "已打开管理员命令提示符"
                            : "已打开管理员 PowerShell";
                    }
                    else
                    {
                        StatusText.Text = shell == "cmd"
                            ? $"已打开命令提示符 · {CommandFolderLabel(item.CommandWorkingDirectory)}"
                            : $"已打开 PowerShell · {CommandFolderLabel(item.CommandWorkingDirectory)}";
                    }
                    Hide();
                    return;
                }
                if (item.CommandAction is "connections" or "uninstall" or "hosts")
                {
                    if (!ShellActions.OpenBuiltinAction(item.CommandAction))
                    {
                        StatusText.Text = "操作已取消，或系统拒绝启动";
                        return;
                    }
                    StatusText.Text = item.CommandAction switch
                    {
                        "connections" => "已打开网络连接",
                        "uninstall" => "已打开程序和功能",
                        _ => "已打开 hosts（管理员）"
                    };
                    Hide();
                    return;
                }
                if (item.CommandAction is "parent" or "mkdir" or "touch")
                {
                    RunExplorerCommand(item);
                    return;
                }
                if (item.CommandUrl.Length > 0)
                {
                    ShellActions.OpenUrl(item.CommandUrl);
                    RememberQuery();
                    StatusText.Text = $"已在浏览器打开 · {item.CommandHint}";
                    Hide();
                }
                return;
            }
            if (item.IsCalc)
            {
                Clipboard.SetText(item.Name.TrimStart('=', ' '));
                StatusText.Text = "已复制计算结果";
                Hide();
                return;
            }
            if (item.IsApp)
            {
                AppCatalog.Launch(item.LaunchTarget, item.ShortcutPath, item.IsUwp);
                if (!item.IsUwp && (File.Exists(item.LaunchTarget) || Directory.Exists(item.LaunchTarget)))
                    _app.Usage.Record(item.LaunchTarget);
                RememberQuery();
                StatusText.Text = $"已启动应用 · {item.Name}";
                Hide();
                return;
            }
            if (asAdmin) ShellActions.OpenAsAdmin(item.Path);
            else ShellActions.Open(item.Path);
            _app.Usage.Record(item.Path);
            RememberQuery();
            Hide();
        }
        catch (Exception ex)
        {
            StatusText.Text = "打开失败：" + ex.Message;
        }
    }

    /// <summary>执行自定义命令；供搜索结果和命令热键共用。</summary>
    public void RunCustomCommand(CommandDefinition command, string query = "")
    {
        var result = CommandExecutor.Run(command, query, CommandExplorerFolder(), CommandWorkingDirectory());
        if (!result.Ok)
        {
            StatusText.Text = result.Message;
            if (!IsVisible) ShowWindowForStatus();
            return;
        }
        StatusText.Text = $"已启动 · {command.Title}";
        Hide();
    }

    private void ShowWindowForStatus()
    {
        if (IsVisible) return;
        Show();
        Activate();
    }

    private async Task RebuildIndexFromCommandAsync()
    {
        StatusText.Text = "正在重建搜索索引…";
        try
        {
            await _app.RebuildIndexAsync();
            StatusText.Text = $"索引重建完成 · {_app.Searcher.Total:N0} 项";
        }
        catch (Exception ex)
        {
            StatusText.Text = "索引重建失败：" + ex.Message;
        }
    }

    private string CustomCommandSubtitle(SearchCommand command, string explorerFolder)
    {
        var def = command.Definition!;
        if (def.UsesCurrentFolder && explorerFolder.Length == 0)
            return "自定义命令 · 需要资源管理器当前文件夹";
        if (def.UsesQuery && command.Argument.Length == 0)
            return $"自定义命令 · 用法：{def.Keyword} 查询词";
        string folder = CommandExecutor.ResolveWorkingDirectory(
            def, command.Argument, explorerFolder, CommandWorkingDirectory());
        string prefix = def.RunAsAdmin ? "自定义命令 · 管理员 · " : "自定义命令 · ";
        if (def.Silent) prefix += "静默 · ";
        return prefix + $"工作目录 {CommandFolderLabel(folder)}";
    }

    private static string CommandStatusText(SearchCommand command, string explorerFolder)
    {
        var def = command.Definition!;
        if (def.UsesCurrentFolder && explorerFolder.Length == 0)
            return $"自定义命令 · {def.Keyword} · 需要资源管理器当前文件夹";
        if (def.UsesQuery && command.Argument.Length == 0)
            return $"自定义命令 · {def.Keyword} · 用法：{def.Keyword} 查询词";
        return def.RunAsAdmin
            ? $"自定义命令 · {def.Keyword} · Enter 运行（会弹出 UAC）"
            : $"自定义命令 · {def.Keyword} · Enter 运行";
    }

    /// <summary>执行 .. / mkdir / touch；只操作从资源管理器唤起时记录的当前文件夹。</summary>
    private void RunExplorerCommand(ResultItem item)
    {
        string folder = item.CommandWorkingDirectory;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            StatusText.Text = "未检测到资源管理器当前文件夹，请从资源管理器唤起 QuickFind";
            return;
        }

        if (item.CommandAction == "parent")
        {
            var parent = new DirectoryInfo(folder).Parent;
            if (parent == null)
            {
                StatusText.Text = "当前已经在盘符根目录";
                return;
            }
            ShellActions.Reveal(parent.FullName);
            StatusText.Text = $"已打开上一级 · {CommandFolderLabel(parent.FullName)}";
            Hide();
            return;
        }

        if (item.CommandArgument.Length == 0)
        {
            StatusText.Text = item.CommandAction == "mkdir"
                ? "用法：mkdir 文件夹名"
                : "用法：touch 文件名";
            return;
        }

        var result = item.CommandAction == "mkdir"
            ? ShellActions.CreateFolder(folder, item.CommandArgument)
            : ShellActions.CreateFile(folder, item.CommandArgument);
        if (!result.Ok)
        {
            StatusText.Text = result.Message;
            return;
        }

        StatusText.Text = result.Message;
        _ = _app.RefreshIndexAsync();
        ShellActions.Reveal(result.Path);
        Hide();
    }

    private void RevealSelected()
    {
        if (ResultsList.SelectedItem is not ResultItem item || item.IsCalc || item.IsCommand) return;
        if (item.IsApp)
        {
            if (!item.IsUwp && File.Exists(item.LaunchTarget))
            {
                try
                {
                    ShellActions.Reveal(item.LaunchTarget);
                    _app.Usage.Record(item.LaunchTarget);
                    RememberQuery();
                    Hide();
                }
                catch (Exception ex) { StatusText.Text = "定位失败：" + ex.Message; }
            }
            else StatusText.Text = "系统应用没有可定位的文件";
            return;
        }
        try
        {
            ShellActions.Reveal(item.Path);
            _app.Usage.Record(item.Path);
            RememberQuery();
            Hide();
        }
        catch (Exception ex)
        {
            StatusText.Text = "定位失败：" + ex.Message;
        }
    }

    private void CopySelectedPath()
    {
        var items = SelectedResults();
        if (items.Count == 0) return;
        try
        {
            if (items.Count == 1 && items[0].IsCalc)
            {
                Clipboard.SetText(items[0].Name.TrimStart('=', ' '));
                StatusText.Text = "已复制计算结果";
                return;
            }
            if (items.Count == 1 && items[0].IsCommand)
            {
                Clipboard.SetText(items[0].CommandUrl);
                StatusText.Text = "已复制网址";
                return;
            }
            var text = string.Join(Environment.NewLine,
                items.Where(i => !i.IsCalc && !i.IsCommand).Select(i => i.Path));
            if (text.Length == 0) return;
            Clipboard.SetText(text);
            StatusText.Text = items.Count > 1 ? $"已复制 {items.Count} 项路径" : "已复制到剪贴板";
        }
        catch { }
    }

    private List<ResultItem> SelectedResults()
        => ResultsList.SelectedItems.Cast<ResultItem>().ToList();

    private static string? FolderOf(ResultItem? item)
    {
        if (item == null) return null;
        if (item.IsDir) return Directory.Exists(item.Path) ? item.Path : null;
        var dir = Path.GetDirectoryName(item.Path);
        return dir != null && Directory.Exists(dir) ? dir : null;
    }

    private string? PasteTarget(ResultItem item) => FolderOf(item);

    private void CutSelectedFiles() => SetFileClipboard(true);
    private void CopySelectedFiles() => SetFileClipboard(false);

    private void SetFileClipboard(bool cut)
    {
        var paths = SelectedResults()
            .Where(i => !i.IsCalc && !i.IsCommand && !i.IsApp)
            .Select(i => i.Path)
            .Where(p => File.Exists(p) || Directory.Exists(p))
            .ToList();
        if (paths.Count == 0) return;
        FileClipboard.Set(paths, cut);
        StatusText.Text = cut ? $"已剪切 {paths.Count} 项文件" : $"已复制 {paths.Count} 项文件";
    }

    private async void PasteFiles(ResultItem target)
    {
        var destination = PasteTarget(target);
        if (destination == null) return;
        FileClipboard.SyncFromSystem();
        var paths = FileClipboard.Paths.ToList();
        if (paths.Count == 0) return;
        bool cut = FileClipboard.IsCut;

        StatusText.Text = cut ? "正在移动…" : "正在复制…";
        var result = await Task.Run(() => FileOperations.Paste(paths, destination, cut));
        if (result.Ok)
        {
            FileClipboard.Clear();
            StatusText.Text = cut
                ? $"已移动 {result.Succeeded} 项到「{Path.GetFileName(destination.TrimEnd('\\'))}」"
                : $"已复制 {result.Succeeded} 项到「{Path.GetFileName(destination.TrimEnd('\\'))}」";
            await RefreshAfterFileOp();
            return;
        }

        string error = string.Join(Environment.NewLine, result.Errors.Take(4));
        if (result.Errors.Count > 4) error += $"{Environment.NewLine}…等 {result.Errors.Count} 个错误";
        MessageBox.Show(this,
            result.Succeeded > 0
                ? $"已完成 {result.Succeeded} 项，另有操作失败：\n\n{error}"
                : $"操作失败：\n\n{error}",
            "QuickFind", MessageBoxButton.OK,
            result.Succeeded > 0 ? MessageBoxImage.Warning : MessageBoxImage.Error);
        StatusText.Text = result.Succeeded > 0 ? $"完成 {result.Succeeded} 项，部分失败" : "文件操作失败";
        if (result.Succeeded > 0)
        {
            FileClipboard.Clear();
            await RefreshAfterFileOp();
        }
    }

    private async void DeleteSelectedFiles()
    {
        var items = SelectedResults()
            .Where(i => !i.IsCalc && !i.IsCommand && !i.IsApp)
            .ToList();
        if (items.Count == 0) return;

        string names = string.Join("、", items.Take(3).Select(i => i.Name));
        if (items.Count > 3) names += $" 等 {items.Count} 项";
        if (MessageBox.Show(this,
                $"将“{names}”删除到回收站？\n\n可以在回收站还原。",
                "删除到回收站", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        StatusText.Text = "正在删除到回收站…";
        var paths = items.Select(i => i.Path).ToList();
        int failed = await Task.Run(() => FileOperations.DeleteToRecycleBin(paths));
        if (failed != 0)
        {
            MessageBox.Show(this, "部分文件未能删除，可能正在被其他程序使用。",
                "QuickFind", MessageBoxButton.OK, MessageBoxImage.Warning);
            StatusText.Text = "部分文件删除失败";
            return;
        }

        foreach (var path in paths)
        {
            _app.Usage.Remove(path);
            _app.Settings.FavoritePaths.RemoveAll(x =>
                string.Equals(AppSettings.NormalizeFavoritePath(x),
                    AppSettings.NormalizeFavoritePath(path), StringComparison.OrdinalIgnoreCase));
        }
        _app.Settings.Save();
        StatusText.Text = $"已删除 {items.Count} 项到回收站";
        await RefreshAfterFileOp(removePaths: paths);
    }

    /// <summary>文件操作后刷新当前视图；删除项先从列表移除，避免索引尚未更新时仍可见。</summary>
    private async Task RefreshAfterFileOp(IReadOnlyList<string>? removePaths = null)
    {
        if (removePaths is { Count: > 0 } && ResultsList.ItemsSource is List<ResultItem> list)
        {
            list.RemoveAll(i => removePaths.Any(p =>
                string.Equals(p, i.Path, StringComparison.OrdinalIgnoreCase)));
            ApplyItems(list);
        }
        await _app.RefreshIndexAsync();
        if (string.IsNullOrEmpty(EffectiveQueryText()))
        {
            if (_favoritesMode) LoadFavorites();
            else LoadRecent();
        }
        else
        {
            await ExecuteSearchAsync();
        }
    }

    /// <summary>一次真的打开了结果，才算一次有效的查询，写进搜索历史。</summary>
    private void RememberQuery()
    {
        if (_recentMode) return;
        var q = EffectiveQueryText().Trim();
        if (q.Length == 0) return;
        _app.Settings.PushHistory(q);
        _app.Settings.Save();
    }

    private void OpenSelectedRange()
    {
        var items = SelectedResults().Where(i => !i.IsCalc && !i.IsCommand).Take(10).ToList();
        if (items.Count == 0) return;
        if (MessageBox.Show(this, $"将打开 {items.Count} 个项目，继续？", "QuickFind",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        int ok = 0;
        foreach (var item in items)
        {
            try
            {
                if (item.IsApp)
                {
                    AppCatalog.Launch(item.LaunchTarget, item.ShortcutPath, item.IsUwp);
                }
                else
                {
                    ShellActions.Open(item.Path);
                    _app.Usage.Record(item.Path);
                }
                ok++;
            }
            catch { }
        }
        RememberQuery();
        StatusText.Text = $"已打开 {ok} 项";
        if (ok > 0) Hide();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when ScopePopup.IsOpen:
                MoveScope(1);
                e.Handled = true;
                break;
            case Key.Up when ScopePopup.IsOpen:
                MoveScope(-1);
                e.Handled = true;
                break;
            case Key.Enter when ScopePopup.IsOpen:
                if (_scopeIndex >= 0 && _scopeIndex < _scopeRows.Count)
                    SelectScope(_scopeRows[_scopeIndex].Value);
                e.Handled = true;
                break;
            case Key.Escape when ScopePopup.IsOpen:
                ScopePopup.IsOpen = false;
                e.Handled = true;
                break;
            case Key.Escape when WelcomeOverlay.Visibility == Visibility.Visible:
                HideWelcome();
                e.Handled = true;
                break;
            case Key.Back when _browseMode && QueryBox.Text.Length == 0:
            case Key.Left when _browseMode && Keyboard.Modifiers == ModifierKeys.Alt:
            {
                var parent = Directory.GetParent(_browsePath);
                if (parent is not null && parent.FullName.Length >= 3) LoadFolder(parent.FullName);
                e.Handled = true;
                break;
            }
            case Key.Escape:
                HideWindow();
                e.Handled = true;
                break;
            case Key.Down when _histIndex >= 0:
                CycleHistory(1);
                e.Handled = true;
                break;
            case Key.Up when QueryBox.Text.Length == 0 && _app.Settings.SearchHistory.Count > 0:
                CycleHistory(-1);
                e.Handled = true;
                break;
            case Key.Down:
                MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.P when Keyboard.Modifiers == ModifierKeys.Control:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.N when Keyboard.Modifiers == ModifierKeys.Control:
                MoveSelection(1);
                e.Handled = true;
                break;
            case Key.P when Keyboard.Modifiers == ModifierKeys.Alt:
                TogglePreview();
                e.Handled = true;
                break;
            case Key.O when Keyboard.Modifiers == ModifierKeys.Control:
                OpenResultActionsMenu();
                e.Handled = true;
                break;
            case Key.Enter:
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) RevealSelected();
                else if (_browseMode && ResultsList.SelectedItem is ResultItem { IsDir: true } enterDir)
                    LoadFolder(enterDir.Path);
                else OpenSelected();
                e.Handled = true;
                break;
            case Key.C when Keyboard.Modifiers == ModifierKeys.Control:
                CopySelectedPath();
                e.Handled = true;
                break;
            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                BuildScopeMenu();
                ScopePopup.IsOpen = true;
                e.Handled = true;
                break;
            case Key.G when Keyboard.Modifiers == ModifierKeys.Control:
                BuildScopeMenu();
                ScopePopup.IsOpen = true;
                e.Handled = true;
                break;
            case Key.Delete when _recentMode:
                if (ResultsList.SelectedItem is ResultItem { CanDelete: true } r) DeleteRecentItem(r);
                e.Handled = true;
                break;
            case Key.B when Keyboard.Modifiers == ModifierKeys.Control:
                if (_favoritesMode) Favorites_Click(this, new RoutedEventArgs());
                else ShowFavorites();
                e.Handled = true;
                break;
            case Key.L when Keyboard.Modifiers == ModifierKeys.Control:
                ClearQuery();
                e.Handled = true;
                break;
        }
    }

    private void TogglePreview()
    {
        _previewVisible = !_previewVisible;
        PreviewPanel.Visibility = _previewVisible ? Visibility.Visible : Visibility.Collapsed;
        PreviewColumn.Width = new GridLength(_previewVisible ? 336 : 0);
    }

    private void MoveSelection(int delta)
    {
        int count = ResultsList.Items.Count;
        if (count == 0) return;
        StopSmoothScroll();
        int idx = Math.Clamp(ResultsList.SelectedIndex + delta, 0, count - 1);
        ResultsList.SelectedIndex = idx;
        ResultsList.ScrollIntoView(ResultsList.SelectedItem);
    }

    // -------------------------------------------------- 结果列表：像素级平滑滚动

    private void InitSmoothScroll()
    {
        if (_resultsScroll != null) return;
        ResultsList.ApplyTemplate();
        _resultsScroll = FindVisualChild<ScrollViewer>(ResultsList);
        if (_resultsScroll == null) return;

        _smoothScrollTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(15)
        };
        _smoothScrollTimer.Tick += SmoothScrollTick;
        _smoothScrollTarget = _resultsScroll.VerticalOffset;
    }

    private void ResultsList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_resultsScroll == null) InitSmoothScroll();
        var viewer = _resultsScroll;
        if (viewer == null || viewer.ScrollableHeight <= 0.5 || e.Delta == 0) return;

        // 一次滚轮约一到两行，而不是整项跳转；动画由指数缓动接管。
        double lines = SystemParameters.WheelScrollLines;
        double step = lines > 0
            ? Math.Max(1, lines) * 24.0
            : Math.Max(40, viewer.ViewportHeight * 0.85);
        double delta = -e.Delta / 120.0 * step;

        if (_smoothScrollTimer is null || !_smoothScrollTimer.IsEnabled)
            _smoothScrollTarget = viewer.VerticalOffset;

        _smoothScrollTarget = Math.Clamp(_smoothScrollTarget + delta, 0, viewer.ScrollableHeight);
        _smoothScrollLastTick = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        _smoothScrollTimer?.Start();
        e.Handled = true;
    }

    private void SmoothScrollTick(object? sender, EventArgs e)
    {
        var viewer = _resultsScroll;
        if (viewer == null)
        {
            _smoothScrollTimer?.Stop();
            return;
        }

        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        double dt = Math.Clamp(now - _smoothScrollLastTick, 0.001, 0.05);
        _smoothScrollLastTick = now;

        double current = viewer.VerticalOffset;
        double diff = _smoothScrollTarget - current;
        if (Math.Abs(diff) <= 0.25)
        {
            viewer.ScrollToVerticalOffset(_smoothScrollTarget);
            _smoothScrollTimer?.Stop();
            return;
        }

        double factor = 1 - Math.Exp(-dt / SmoothScrollTau);
        double next = current + diff * factor;
        if (Math.Abs(_smoothScrollTarget - next) < 0.25) next = _smoothScrollTarget;
        viewer.ScrollToVerticalOffset(next);
    }

    private void StopSmoothScroll()
    {
        _smoothScrollTimer?.Stop();
        if (_resultsScroll != null) _smoothScrollTarget = _resultsScroll.VerticalOffset;
    }

    private void ResultsList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        => StopSmoothScroll();

    private void ResultsList_PreviewKeyDown(object sender, KeyEventArgs e)
        => StopSmoothScroll();

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_browseMode && ResultsList.SelectedItem is ResultItem { IsDir: true } dir)
        {
            LoadFolder(dir.Path);
            e.Handled = true;
            return;
        }
        OpenSelected();
    }

    private void ResultsList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ResultsList, (DependencyObject)e.OriginalSource)
            is not ListBoxItem container) return;
        if (!container.IsSelected)
        {
            ResultsList.SelectedItems.Clear();
            container.IsSelected = true;
        }

        var item = container.Content as ResultItem;
        if (item == null) return;

        var menu = BuildResultMenu(item);
        menu.PlacementTarget = ResultsList;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void OpenResultActionsMenu()
    {
        if (ResultsList.SelectedItem is not ResultItem item) return;
        if (ResultsList.SelectedItems.Count == 0)
        {
            ResultsList.SelectedItems.Add(item);
        }

        var menu = BuildResultMenu(item);
        menu.PlacementTarget = (UIElement?)ResultsList.ItemContainerGenerator.ContainerFromItem(item)
                               ?? ResultsList;
        menu.IsOpen = true;
    }

    private ContextMenu BuildResultMenu(ResultItem item)
    {
        var menu = new ContextMenu
        {
            Style = (Style)Application.Current.Resources["QuickContextMenu"]
        };
        int picked = Math.Max(1, ResultsList.SelectedItems.Count);

        if (item.IsCommand)
        {
            if (item.CommandAction != "url")
            {
                menu.Items.Add(MakeMenuItem("运行命令", Glyph("IconOpen"), () => OpenSelected()));
                menu.Items.Add(MakeMenuItem("复制命令", Glyph("IconShare"), () =>
                {
                    try { Clipboard.SetText(item.CommandKeyword); StatusText.Text = $"已复制命令 · {item.CommandKeyword}"; }
                    catch { }
                }));
            }
            else
            {
                menu.Items.Add(MakeMenuItem("在浏览器打开", Glyph("IconShare"), () => OpenSelected()));
                menu.Items.Add(MakeMenuItem("复制网址", Glyph("IconOpen"), () =>
                {
                    try { Clipboard.SetText(item.CommandUrl); StatusText.Text = "已复制网址"; }
                    catch { }
                }));
            }
            menu.Opened += (_, __) =>
            {
                menu.Opacity = 0;
                menu.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseOut() });
            };
            return menu;
        }

        if (item.IsApp)
        {
            menu.Items.Add(MakeMenuItem("打开应用", Glyph("IconOpen"), () => OpenSelected()));
            if (!item.IsUwp && File.Exists(item.LaunchTarget))
                menu.Items.Add(MakeMenuItem("打开所在文件夹", Glyph("IconFolderOpen"), RevealSelected));
            menu.Items.Add(MakeMenuItem("复制应用路径", Glyph("IconShare"), CopySelectedPath));
            menu.Items.Add(MakeMenuItem("复制应用名称", Glyph("IconOpen"), () =>
            {
                Clipboard.SetText(item.Name);
                StatusText.Text = "已复制应用名称";
            }));
            menu.Opened += (_, __) =>
            {
                menu.Opacity = 0;
                menu.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseOut() });
            };
            return menu;
        }

        if (picked > 1)
        {
            menu.Items.Add(MakeMenuItem($"打开选中的 {picked} 项", Glyph("IconOpen"), OpenSelectedRange));
            menu.Items.Add(MakeMenuItem($"复制 {picked} 项路径", Glyph("IconShare"), CopySelectedPath));
            menu.Items.Add(MakeSeparator());
        }
        var openIcon = item.IsDir ? Glyph("IconFolder") : Glyph("IconOpen");
        menu.Items.Add(MakeMenuItem("打开", openIcon, () => OpenSelected()));
        menu.Items.Add(MakeMenuItem(
            item.IsDir ? "打开此文件夹" : "打开文件所在文件夹",
            Glyph("IconFolderOpen"), RevealSelected));
        menu.Items.Add(MakeMenuItem("复制路径到剪贴板", Glyph("IconShare"), CopySelectedPath));
        menu.Items.Add(MakeMenuItem("复制文件名", Glyph("IconCopy"), () =>
        {
            Clipboard.SetText(item.Name);
            StatusText.Text = "已复制文件名";
        }));

        if (picked == 1 && !item.IsCalc && ShellActions.VsCodePath is { Length: > 0 })
        {
            var codeIcon = ShellIcons.IconForPath(ShellActions.VsCodePath);
            menu.Items.Add(MakeMenuItem(
                item.IsDir ? "用 VS Code 打开文件夹" : "用 VS Code 编辑",
                codeIcon == null ? Glyph("IconOpen") : null,
                () =>
                {
                    if (ShellActions.OpenInVsCode(item.Path))
                        StatusText.Text = item.IsDir ? "已在 VS Code 打开文件夹" : "已在 VS Code 打开";
                    else
                        StatusText.Text = "无法启动 VS Code";
                },
                codeIcon));
        }

        if (picked == 1 && !item.IsCalc)
        {
            var shellMenu = BuildWindowsShellMenu(item);
            if (shellMenu != null) menu.Items.Add(shellMenu);
        }

        if (!item.IsCalc && !item.IsCommand)
        {
            menu.Items.Add(MakeSeparator());
            menu.Items.Add(MakeMenuItem(
                picked > 1 ? $"剪切 {picked} 个文件" : "剪切文件",
                Glyph("IconCut"), CutSelectedFiles));
            menu.Items.Add(MakeMenuItem(
                picked > 1 ? $"复制 {picked} 个文件" : "复制文件",
                Glyph("IconCopy"), CopySelectedFiles));

            var pasteTarget = PasteTarget(item);
            if (pasteTarget != null && FileClipboard.HasFiles)
            {
                string label = Path.GetFileName(pasteTarget.TrimEnd('\\'));
                if (label.Length == 0) label = pasteTarget;
                menu.Items.Add(MakeMenuItem($"粘贴到「{label}」", Glyph("IconFolderOpen"),
                    () => PasteFiles(item)));
            }

            var deleteItem = MakeMenuItem(
                picked > 1 ? $"删除选中的 {picked} 项到回收站" : "删除到回收站",
                Glyph("IconDelete"), DeleteSelectedFiles);
            deleteItem.Style = (Style)Application.Current.Resources["QuickMenuItemDanger"];
            menu.Items.Add(deleteItem);
        }

        if (picked == 1 && !item.IsCalc)
        {
            menu.Items.Add(MakeSeparator());
            menu.Items.Add(MakeMenuItem(
                item.IsFavorite ? "取消收藏" : "收藏到收藏夹",
                Glyph(item.IsFavorite ? "IconStarSolid" : "IconStar"),
                () => ToggleFavorite(item)));
            menu.Items.Add(MakeSeparator());
            menu.Items.Add(MakeMenuItem(
                item.IsDir ? "在终端打开" : "在所在文件夹打开终端",
                Glyph("IconTerminal"),
                () =>
                {
                    ShellActions.OpenTerminal(item.Path);
                    StatusText.Text = "已在终端打开";
                }));

            var actions = _app.Settings.FileActions?
                .Where(a => a.Matches(item.Path, item.IsDir))
                .Take(8)
                .ToList();
            if (actions is { Count: > 0 })
            {
                menu.Items.Add(MakeSeparator());
                foreach (var action in actions)
                    menu.Items.Add(MakeMenuItem(action.Title, Glyph("IconOpen"),
                        () => RunFileAction(action, item)));
            }
        }

        if (!item.IsCalc && ShellActions.CanRunAsAdmin(item.Ext))
            menu.Items.Add(MakeMenuItem("以管理员身份运行", Glyph("IconShield"), () => OpenSelected(true)));

        if (item.CanDelete)
        {
            var del = MakeMenuItem("从最近记录中删除", Glyph("IconDelete"), () => DeleteRecentItem(item));
            del.Style = (Style)Application.Current.Resources["QuickMenuItemDanger"];
            menu.Items.Add(del);
        }

        menu.Opened += (_, __) =>
        {
            menu.Opacity = 0;
            menu.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseOut() });
        };
        return menu;
    }

    private MenuItem? BuildWindowsShellMenu(ResultItem item)
    {
        // 这里只创建父项和“加载中”占位，绝不在这里枚举 Shell 动词：
        // 某些网盘/同步软件的 Shell 扩展会让 Verbs() 卡 1~2 秒。
        var parent = new MenuItem
        {
            Header = "Windows 菜单",
            Icon = ShellIcons.WindowsLogo,
            Style = (Style)Application.Current.Resources["QuickSubMenuItem"]
        };
        parent.Items.Add(new MenuItem
        {
            Header = "正在读取系统菜单…",
            IsEnabled = false,
            Style = (Style)Application.Current.Resources["QuickMenuItem"]
        });
        parent.SubmenuOpened += (_, __) =>
        {
            _ = PopulateWindowsShellMenuAsync(parent, item);
        };
        // 鼠标移到“Windows 菜单”上就先开始读，给慢扩展留出时间；
        // 真正展开时往往已经读完，不会先看到一个空的加载框。
        parent.MouseEnter += (_, __) =>
        {
            _ = PopulateWindowsShellMenuAsync(parent, item);
        };
        return parent;
    }

    private async Task PopulateWindowsShellMenuAsync(MenuItem parent, ResultItem item)
    {
        if (parent.Tag is "loaded" or "loading") return;
        parent.Tag = "loading";

        // 文件夹的 Shell 上下文菜单在这台机器上会被第三方扩展永久卡住
        // （文件正常）。文件夹直接给稳定的常用项，避免“正在读取”后整块菜单死住。
        if (item.IsDir)
        {
            parent.Items.Clear();
            BuildWindowsShellFallback(parent, item);
            parent.Tag = "fallback";
            return;
        }

        parent.Items.Clear();
        parent.Items.Add(new MenuItem
        {
            Header = "正在读取系统菜单…",
            IsEnabled = false,
            Style = (Style)Application.Current.Resources["QuickMenuItem"]
        });

        List<string> verbs;
        try
        {
            verbs = await ShellActions.GetShellVerbsAsync(item.Path);
        }
        catch
        {
            verbs = new List<string>();
        }

        parent.Items.Clear();
        if (verbs.Count == 0)
        {
            BuildWindowsShellFallback(parent, item);
            parent.Tag = "fallback";
            return;
        }

        var children = new List<MenuItem>(verbs.Count);
        foreach (string verb in verbs)
        {
            var child = new MenuItem
            {
                Header = verb,
                Tag = Glyph(ShellIcons.FallbackGlyph(verb)),
                Style = (Style)Application.Current.Resources["QuickMenuItem"]
            };
            child.Click += (_, __) =>
            {
                if (ShellActions.InvokeShellVerb(item.Path, verb))
                    StatusText.Text = $"已执行 · {verb}";
                else
                    StatusText.Text = $"系统菜单项不可用 · {verb}";
            };
            parent.Items.Add(child);
            children.Add(child);
        }
        parent.Tag = "loaded";

        // 图标比动词慢，但量不大；分批加载，避免展开子菜单时出现一次明显停顿。
        int nextIcon = 0;
        void LoadIcons()
        {
            int batch = 0;
            while (nextIcon < children.Count && nextIcon < verbs.Count && batch < 2)
            {
                var icon = ShellIcons.GetVerbIcon(verbs[nextIcon], item.Path);
                if (icon != null)
                {
                    children[nextIcon].Icon = icon;
                    children[nextIcon].Tag = null;
                }
                nextIcon++;
                batch++;
            }
            if (nextIcon < children.Count && nextIcon < verbs.Count)
                _ = Dispatcher.BeginInvoke(new Action(LoadIcons), DispatcherPriority.Background);
        }
        _ = Dispatcher.BeginInvoke(new Action(LoadIcons), DispatcherPriority.Background);
    }

    /// <summary>系统菜单读取超时时的保底项，保证右键仍有可用的常用动作。</summary>
    private void BuildWindowsShellFallback(MenuItem parent, ResultItem item)
    {
        if (item.IsDir)
        {
            parent.Items.Add(MakeMenuItem("在新窗口中打开", Glyph("IconFolderOpen"),
                () => ShellActions.OpenInNewWindow(item.Path)));
            parent.Items.Add(MakeMenuItem("在终端打开", Glyph("IconTerminal"), () =>
            {
                ShellActions.OpenTerminal(item.Path);
                StatusText.Text = "已在终端打开";
            }));
            parent.Items.Add(MakeMenuItem("创建快捷方式", Glyph("IconShare"), () =>
            {
                StatusText.Text = ShellActions.CreateShortcut(item.Path)
                    ? "已创建快捷方式"
                    : "无法创建快捷方式";
            }));
            parent.Items.Add(MakeSeparator());
            parent.Items.Add(MakeMenuItem("属性", Glyph("IconOpen"),
                () => ShellActions.ShowProperties(item.Path)));
            parent.Items.Add(MakeMenuItem("复制文件夹地址", Glyph("IconCopy"), () =>
            {
                try
                {
                    Clipboard.SetText(item.Path);
                    StatusText.Text = "已复制文件夹地址";
                }
                catch { }
            }));
        }
        else
        {
            parent.Items.Add(MakeMenuItem("打开方式…", Glyph("IconOpen"),
                () => ShellActions.OpenWith(item.Path)));
            parent.Items.Add(MakeMenuItem("属性", Glyph("IconOpen"),
                () => ShellActions.ShowProperties(item.Path)));
            parent.Items.Add(MakeSeparator());
            parent.Items.Add(MakeMenuItem("复制文件地址", Glyph("IconCopy"), () =>
            {
                try
                {
                    Clipboard.SetText(item.Path);
                    StatusText.Text = "已复制文件地址";
                }
                catch { }
            }));
        }

        parent.Items.Add(MakeSeparator());
        var note = new MenuItem
        {
            Header = item.IsDir
                ? "文件夹的系统扩展菜单读取不稳定，已显示常用项"
                : "第三方菜单项读取超时，已显示常用项",
            IsEnabled = false,
            Style = (Style)Application.Current.Resources["QuickMenuItem"]
        };
        parent.Items.Add(note);
    }

    private void RunFileAction(FileActionDefinition action, ResultItem item)
    {
        string folder;
        try { folder = item.IsDir ? item.Path : Path.GetDirectoryName(item.Path) ?? ""; }
        catch { folder = ""; }
        string name = item.IsDir ? Path.GetFileName(item.Path.TrimEnd('\\')) : Path.GetFileName(item.Path);
        string ext = item.IsDir ? "" : Path.GetExtension(item.Path);
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["path"] = item.Path,
            ["folder"] = folder,
            ["name"] = name,
            ["ext"] = ext,
        };
        var command = new CommandDefinition
        {
            Keyword = "action",
            Path = action.Path,
            Arguments = action.Arguments,
            WorkingDirectory = action.WorkingDirectory,
            Silent = action.Silent,
            RunAsAdmin = action.RunAsAdmin,
        };
        var result = CommandExecutor.Run(command, "", folder,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), variables);
        if (!result.Ok)
        {
            StatusText.Text = result.Message;
            if (!IsVisible) ShowWindowForStatus();
            return;
        }
        StatusText.Text = $"已运行动作 · {action.Title}";
    }

    private Geometry Glyph(string key) => IconTheme.Resolve(key) ?? (Geometry)FindResource(key);

    private Separator MakeSeparator()
        => new() { Style = (Style)Application.Current.Resources["QuickMenuSeparator"] };

    private MenuItem MakeMenuItem(string header, Geometry? glyph, Action action,
        ImageSource? icon = null)
    {
        var mi = new MenuItem
        {
            Header = header,
            Tag = glyph,
            Style = (Style)Application.Current.Resources["QuickMenuItem"]
        };
        if (icon != null) mi.Icon = icon;
        mi.Click += (_, __) => action();
        return mi;
    }
}




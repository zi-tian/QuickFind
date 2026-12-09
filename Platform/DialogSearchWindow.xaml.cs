using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using QuickFind.Core;

namespace QuickFind.Platform;

public sealed class DlgHit
{
    public string Name { get; set; } = "";
    public string Dir { get; set; } = "";
    public string Path { get; set; } = "";
    public string Query { get; set; } = "";
    public object? Icon { get; set; }
}

/// <summary>贴在“打开/保存/选择文件夹”对话框侧边的搜索面板，或从底边向下展开的抽屉。</summary>
public partial class DialogSearchWindow : Window
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOMOVE = 0x0002;

    private readonly App _app;
    private IntPtr _dialog;
    private int _gen;
    private string _scope = "";
    private bool _currentFolder;
    private string _dialogFolder = "";
    private Color? _seamColor;
    private (int Left, int Top, int Right, int Bottom) _followRect;
    private double _followScale;
    private bool _hasFollowRect;
    private readonly List<(string Value, Button Btn)> _scopeRows = new();
    private readonly List<(ScaleTransform Fill, int Index)> _scopeBars = new();
    private int _scopeIndex;
    private string _folderQuery = "";
    private readonly DispatcherTimer _folderSearchTimer;

    public DialogSearchWindow(App app)
    {
        InitializeComponent();
        _app = app;
        _folderSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
        _folderSearchTimer.Tick += (_, __) =>
        {
            _folderSearchTimer.Stop();
            if (!ScopePopup.IsOpen) return;
            BuildScopeMenu();
        };
        _scope = NormalizeScope(app.Settings.SearchScope);
        _currentFolder = true;
        UpdateScopeUi();
        _app.SearchScopeChanged += OnSearchScopeChanged;
        Closed += OnClosed;
        QueryBox.Clear();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _app.SearchScopeChanged -= OnSearchScopeChanged;
    }

    private string NormalizeScope(string? value)
    {
        var s = value ?? "";
        if (s.Length == 0) return "";
        var drives = ScopeInfo.Drives(_app.Settings.Roots);
        return drives.Any(d => string.Equals(d, s, StringComparison.OrdinalIgnoreCase)) ? s : "";
    }

    private void OnSearchScopeChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        var saved = NormalizeScope(_app.Settings.SearchScope);
        if (!_currentFolder && string.Equals(_scope, saved, StringComparison.OrdinalIgnoreCase)) return;
        _scope = saved;
        _currentFolder = false;
        UpdateScopeUi();
        if (!string.IsNullOrEmpty(QueryBox.Text)) _ = SearchAsync();
    }));

    // -------------------------------------------------- 搜索范围（盘符）
    private void UpdateScopeUi()
    {
        bool current = _currentFolder;
        bool all = !current && _scope.Length == 0;
        bool drive = !current && !all;
        ScopeBadge.Visibility = drive ? Visibility.Visible : Visibility.Collapsed;
        GlyphAll.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
        GlyphScoped.Visibility = drive ? Visibility.Visible : Visibility.Collapsed;
        GlyphFolder.Visibility = current ? Visibility.Visible : Visibility.Collapsed;
        ScopeBadgeText.Text = drive ? char.ToUpperInvariant(_scope[0]).ToString() : "";
        ScopeGlyphBtn.ToolTip = current
            ? "搜索范围：当前文件夹（点击切换）"
            : all
                ? "搜索范围：全盘搜索（点击切换）"
                : $"搜索范围：{ScopeInfo.Title(_scope)}（点击切换）";
        UpdatePlaceholder();
    }

    private void UpdatePlaceholder()
    {
        if (_currentFolder)
        {
            Placeholder.Text = "在当前文件夹内搜索…";
            return;
        }
        if (_scope.Length > 0)
        {
            Placeholder.Text = $"在 {ScopeInfo.Label(_scope)}内搜索…";
            return;
        }
        bool drawer = _app.Settings.DialogBarStyle == "drawer";
        string side = drawer ? "bottom" : _app.Settings.DialogBarSide;
        bool vertical = !drawer && side is "left" or "right";
        Placeholder.Text = vertical ? "全盘搜索…"
            : drawer ? "全盘搜索…"
            : "全盘搜索文件…";
    }

    /// <summary>点搜索图标时的小回弹，和主窗同一个节奏。</summary>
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

        for (int i = 0; i < _scopeRows.Count; i++)
        {
            var btn = _scopeRows[i].Btn;
            btn.Opacity = 0;
            var slide = new TranslateTransform(-5, 0);
            btn.RenderTransform = slide;
            var begin = TimeSpan.FromMilliseconds(20 + i * 24);
            btn.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
                { BeginTime = begin, EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-5, 0, TimeSpan.FromMilliseconds(180))
                { BeginTime = begin, EasingFunction = ease });
        }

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
        _folderSearchTimer.Stop();
        _folderQuery = "";
        QuickSearchBox.Text = "";
        _folderSearchTimer.Stop();
        QuickSearchPlaceholder.Visibility = Visibility.Visible;
        BuildScopeMenu();
        PrepareScopePopupPlacement();
        ScopePopup.IsOpen = true;
    }

    private void QuickSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _folderQuery = QuickSearchBox.Text.Trim();
        QuickSearchPlaceholder.Visibility = _folderQuery.Length == 0
            ? Visibility.Visible : Visibility.Collapsed;
        if (!ScopePopup.IsOpen) return;
        _folderSearchTimer.Stop();
        _folderSearchTimer.Start();
    }

    private void QuickSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var first = _scopeRows.FirstOrDefault(r =>
                r.Value.StartsWith("@jump:", StringComparison.Ordinal));
            if (first.Btn != null)
            {
                e.Handled = true;
                SelectScope(first.Value);
            }
        }
        else if (e.Key == Key.Down && _scopeRows.Count > 0)
        {
            e.Handled = true;
            MoveScope(1);
        }
    }

    /// <summary>搜索条贴近屏幕底部时，盘符菜单改为向上展开，避免被屏幕裁掉。</summary>
    private void PrepareScopePopupPlacement()
    {
        var topPoint = ScopeGlyphBtn.PointToScreen(new Point(0, 0));
        var bottomPoint = ScopeGlyphBtn.PointToScreen(new Point(0, ScopeGlyphBtn.ActualHeight));
        double scale = Scale();
        double targetTop = topPoint.Y / scale;
        double targetBottom = bottomPoint.Y / scale;
        var work = SystemParameters.WorkArea;
        double below = work.Bottom - targetBottom;
        double above = targetTop - work.Top;
        bool openUp = below < 320 && above > below;
        ScopePopup.Placement = openUp
            ? System.Windows.Controls.Primitives.PlacementMode.Top
            : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        ScopePopup.VerticalOffset = openUp ? -8 : 8;
    }

    private void ScopeSettings_Click(object sender, RoutedEventArgs e)
    {
        ScopePopup.IsOpen = false;
        _app.OpenSettings();
    }

    private void BuildScopeMenu()
    {
        ScopeList.Children.Clear();
        _scopeRows.Clear();
        _scopeBars.Clear();

        var drives = ScopeInfo.Drives(_app.Settings.Roots);
        double totalAll = 0, freeAll = 0;
        foreach (var d in drives)
        {
            if (!ScopeInfo.TrySpace(d, out var t, out var f)) continue;
            totalAll += t;
            freeAll += f;
        }

        _dialogFolder = FileDialogBridge.FolderPath(_dialog) ?? _dialogFolder;

        var current = MakeScopeRow("当前文件夹", CurrentFolderScope, _currentFolder,
            0, 0, false, true, _dialogFolder.Length > 0 ? _dialogFolder : "文件对话框所在目录");
        ScopeList.Children.Add(current);
        _scopeRows.Add((CurrentFolderScope, current));

        // 收藏夹：文件和文件夹都可收藏，但快速切换只展示仍然存在的收藏文件夹
        var favorites = new List<string>();
        foreach (var raw in _app.Settings.FavoritePaths)
        {
            var p = (raw ?? "").Trim().TrimEnd('\\');
            if (p.Length < 3 || !Directory.Exists(p)) continue;
            if (string.Equals(p, _dialogFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
            if (favorites.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
            favorites.Add(p);
        }
        favorites = favorites.Take(4).ToList();

        if (_folderQuery.Length == 0 && favorites.Count > 0)
        {
            var favSection = new TextBlock
            {
                Text = "收藏夹",
                FontSize = 10,
                Foreground = (Brush)FindResource("FaintBrush"),
                Margin = new Thickness(10, 8, 0, 4)
            };
            ScopeList.Children.Add(favSection);
            foreach (var p in favorites)
            {
                var label = Path.GetFileName(p);
                if (string.IsNullOrEmpty(label)) label = p;
                var row = MakeScopeRow(label, "@jump:" + p, false, 0, 0, false, true, p);
                row.ToolTip = "切换到收藏的文件夹：" + p;
                ScopeList.Children.Add(row);
                _scopeRows.Add(("@jump:" + p, row));
            }
            ScopeList.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("DividerBrush"),
                Margin = new Thickness(6, 6, 6, 4)
            });
        }

        // 类 Listary 的快速切换：最近访问过的文件夹 + 当前已打开的资源管理器文件夹
        var quick = new List<string>();
        void AddQuick(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            p = p.TrimEnd('\\');
            if (p.Length < 3 || !Directory.Exists(p)) return;
            if (string.Equals(p, _dialogFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            if (favorites.Contains(p, StringComparer.OrdinalIgnoreCase)) return;
            if (quick.Contains(p, StringComparer.OrdinalIgnoreCase)) return;
            quick.Add(p);
        }
        foreach (var p in ExplorerFolders.OpenFolders()) AddQuick(p);
        foreach (var p in _app.Settings.RecentFolders) AddQuick(p);
        quick = quick.Take(4).ToList();

        if (_folderQuery.Length == 0 && quick.Count > 0)
        {
            var section = new TextBlock
            {
                Text = "快速切换",
                FontSize = 10,
                Foreground = (Brush)FindResource("FaintBrush"),
                Margin = new Thickness(10, 8, 0, 4)
            };
            ScopeList.Children.Add(section);
            foreach (var p in quick)
            {
                var label = Path.GetFileName(p);
                if (string.IsNullOrEmpty(label)) label = p;
                var row = MakeScopeRow(label, "@jump:" + p, false, 0, 0, false, true, p);
                row.ToolTip = "切换到此文件夹：" + p;
                ScopeList.Children.Add(row);
                _scopeRows.Add(("@jump:" + p, row));
            }
            ScopeList.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("DividerBrush"),
                Margin = new Thickness(6, 6, 6, 4)
            });
        }

        if (_folderQuery.Length > 0)
        {
            var matches = new List<string>();
            try
            {
                matches = _app.Searcher
                    .Search(_folderQuery, 8, null, new SearchFilter(ResultKind.Folder, TimeRange.Any))
                    .Select(h => h.Path.TrimEnd('\\'))
                    .Where(p => p.Length >= 3 && Directory.Exists(p))
                    .Where(p => !string.Equals(p, _dialogFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(6)
                    .ToList();
            }
            catch { }

            var section = new TextBlock
            {
                Text = "文件夹搜索",
                FontSize = 10,
                Foreground = (Brush)FindResource("FaintBrush"),
                Margin = new Thickness(10, 8, 0, 4)
            };
            ScopeList.Children.Add(section);
            if (matches.Count == 0)
            {
                ScopeList.Children.Add(new TextBlock
                {
                    Text = "没有匹配的文件夹",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("FaintBrush"),
                    Margin = new Thickness(10, 4, 10, 8)
                });
            }
            else
            {
                foreach (var p in matches)
                {
                    var label = Path.GetFileName(p);
                    if (string.IsNullOrEmpty(label)) label = p;
                    var row = MakeScopeRow(label, "@jump:" + p, false, 0, 0, false, true, p);
                    row.ToolTip = "切换到此文件夹：" + p;
                    ScopeList.Children.Add(row);
                    _scopeRows.Add(("@jump:" + p, row));
                }
            }
            ScopeList.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("DividerBrush"),
                Margin = new Thickness(6, 6, 6, 4)
            });
        }

        var all = MakeScopeRow("全盘搜索", "", !_currentFolder && _scope.Length == 0, totalAll, freeAll, true);
        ScopeList.Children.Add(all);
        _scopeRows.Add(("", all));

        foreach (var d in drives)
        {
            ScopeInfo.TrySpace(d, out var total, out var free);
            var row = MakeScopeRow(ScopeInfo.Title(d), d,
                !_currentFolder && string.Equals(d, _scope, StringComparison.OrdinalIgnoreCase), total, free, false);
            ScopeList.Children.Add(row);
            _scopeRows.Add((d, row));
        }

        string selectedScope = _currentFolder ? CurrentFolderScope : _scope;
        _scopeIndex = Math.Max(0, _scopeRows.FindIndex(r =>
            string.Equals(r.Value, selectedScope, StringComparison.OrdinalIgnoreCase)));
        HighlightScopeRow();
    }

    private void HighlightScopeRow()
    {
        for (int i = 0; i < _scopeRows.Count; i++)
            _scopeRows[i].Btn.Background = i == _scopeIndex
                ? (Brush)FindResource("ChipBrush")
                : Brushes.Transparent;
    }

    private void MoveScope(int delta)
    {
        if (_scopeRows.Count == 0) return;
        _scopeIndex = (_scopeIndex + delta + _scopeRows.Count) % _scopeRows.Count;
        HighlightScopeRow();
    }

    private Button MakeScopeRow(string label, string value, bool selected,
        double totalGb, double freeGb, bool isAll, bool isFolder = false, string? subtitle = null)
    {
        Brush accent = (Brush)FindResource("AccentBrush");
        Brush iconBrush = selected ? accent : (Brush)FindResource("IconBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var iconScale = new ScaleTransform(1, 1);
        var iconHost = new Grid
        {
            Width = 20,
            Height = 20,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = iconScale
        };
        if (isAll)
        {
            var path = new System.Windows.Shapes.Path { Fill = iconBrush };
            path.SetResourceReference(System.Windows.Shapes.Path.DataProperty,
                selected ? "IconAllDrivesSolid" : "IconAllDrives");
            iconHost.Children.Add(new Viewbox
            {
                Width = 16,
                Height = 16,
                Child = path
            });
        }
        else if (isFolder)
        {
            var path = new System.Windows.Shapes.Path { Fill = iconBrush };
            path.SetResourceReference(System.Windows.Shapes.Path.DataProperty,
                selected ? "IconFolderSolid" : "IconFolder");
            iconHost.Children.Add(new Viewbox
            {
                Width = 17,
                Height = 17,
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
                Width = 17,
                Height = 17,
                Child = path
            });
        }
        Grid.SetColumn(iconHost, 0);
        Grid.SetRowSpan(iconHost, 2);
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

        if (!string.IsNullOrEmpty(subtitle))
        {
            var sub = new TextBlock
            {
                Text = subtitle,
                FontSize = 9.5,
                Foreground = (Brush)FindResource("FaintBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 3, 0)
            };
            Grid.SetColumn(sub, 1);
            Grid.SetColumnSpan(sub, 2);
            Grid.SetRow(sub, 1);
            grid.Children.Add(sub);
        }

        if (totalGb > 0)
        {
            var stats = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 3, 0)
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

            double usedRatio = Math.Clamp((totalGb - freeGb) / totalGb, 0.0, 1.0);
            var fillScale = new ScaleTransform(0, 1);
            var fill = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = usedRatio >= 0.9 ? (Brush)FindResource("DangerBrush") : accent,
                HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = fillScale
            };
            var track = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = (Brush)FindResource("ChipBrush"),
                Margin = new Thickness(0, 4, 3, 0),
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

        var btn = new Button
        {
            Style = (Style)FindResource("DlgScopeItem"),
            Content = grid,
            Tag = value,
            Background = selected ? (Brush)FindResource("ChipBrush") : Brushes.Transparent,
            ToolTip = isFolder && !string.IsNullOrEmpty(subtitle)
                ? subtitle
                : totalGb > 0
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

        if (value.StartsWith("@jump:", StringComparison.Ordinal))
        {
            var folder = value["@jump:".Length..];
            if (Directory.Exists(folder))
            {
                if (_app.Settings.PushRecentFolder(folder)) _app.Settings.Save();
                FileDialogBridge.Commit(_dialog, folder);
                HideToDialog();
            }
            QueryBox.Focus();
            return;
        }

        if (string.Equals(value, CurrentFolderScope, StringComparison.Ordinal))
        {
            _currentFolder = true;
            _dialogFolder = FileDialogBridge.FolderPath(_dialog) ?? _dialogFolder;
            UpdateScopeUi();
            if (!string.IsNullOrEmpty(QueryBox.Text)) _ = SearchAsync();
            QueryBox.Focus();
            return;
        }

        _currentFolder = false;
        _scope = NormalizeScope(value);
        _app.Settings.SearchScope = _scope;
        _app.Settings.Save();
        if (_scope.Length == 3)
            await _app.EnsureRootIndexedAsync(_scope);
        UpdateScopeUi();
        _app.NotifySearchScopeChanged();
        if (!string.IsNullOrEmpty(QueryBox.Text)) _ = SearchAsync();
        QueryBox.Focus();
    }

    public void Attach(IntPtr dialog)
    {
        _dialog = dialog;
        _seamColor = null;
        _currentFolder = true;
        _dialogFolder = FileDialogBridge.FolderPath(dialog) ?? "";
        if (_app.Settings.PushRecentFolder(_dialogFolder)) _app.Settings.Save();
        UpdateScopeUi();
        QueryBox.Clear();
        Opacity = 0;
        Show();

        // 搜索浮层和文件对话框是同一个窗口层级：设置 native owner 后，
        // 它只压在对话框上方，不会成为全局 Topmost，也会随对话框一起销毁。
        var helper = new WindowInteropHelper(this);
        if (helper.Handle != IntPtr.Zero)
        {
            try { helper.Owner = dialog; }
            catch (Exception ex) { App.LogDiag($"OWNER 设置失败 dialog={dialog}: {ex.Message}"); }
        }

        UpdateLayout();
        Reposition();
        BringAboveDialog();

        var ease = new System.Windows.Media.Animation.CubicEase
        { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        BeginAnimation(OpacityProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
            { EasingFunction = ease });

        bool drawer = _app.Settings.DialogBarStyle == "drawer";
        double from = drawer ? -18 : -6;
        CardSlide.Y = from;
        CardSlide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(from, 0,
                TimeSpan.FromMilliseconds(drawer ? 220 : 170))
            { EasingFunction = ease });

        TryFollowExplorerFolder();
    }

    /// <summary>文件对话框重新回到前台时，消费 Explorer 刚选中的文件夹并跳转。</summary>
    public void TryFollowExplorerFolder()
    {
        if (_closing || !FileDialogBridge.Alive(_dialog)) return;
        string? folder = _app.TakeExplorerFolderForJump(_dialog);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        if (SameFolder(folder, _dialogFolder)) return;

        string oldFolder = _dialogFolder;
        if (!FileDialogBridge.Commit(_dialog, folder))
        {
            App.LogDiag($"AUTOJUMP 失败 dialog={_dialog} folder={folder}");
            return;
        }

        string? actual = FileDialogBridge.FolderPath(_dialog);
        _dialogFolder = !string.IsNullOrWhiteSpace(actual) && !SameFolder(actual, oldFolder)
            ? actual
            : folder;
        if (_app.Settings.PushRecentFolder(_dialogFolder)) _app.Settings.Save();
        UpdateScopeUi();
        UpdateLayout();
        Reposition();
        App.LogDiag($"AUTOJUMP dialog={_dialog} folder={_dialogFolder}");
    }

    private static bool SameFolder(string a, string b)
        => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>卡片外的阴影留白（与 XAML 中 Card 的 Margin 一致）。</summary>
    private const double Shadow = 14;
    /// <summary>当前文件夹范围的内部标记，不写入共享的 SearchScope。</summary>
    private const string CurrentFolderScope = "@current";
    /// <summary>卡片与对话框底边的贴合间距。</summary>
    private const double Gap = 6;
    /// <summary>卡片左右相对对话框内缩的距离。</summary>
    private const double Inset = 20;
    private const double ListMax = 218;
    private const double RowH = 42;
    private const double DrawerBodyH = 218;
    /// <summary>侧边面板固定骨架：把手/标题 28 + 搜索行 46 + 分隔线 1 + 底部 30。</summary>
    // 侧边面板骨架：标题 28 + 搜索行 46 + 分隔线 1 + 底部 30 + 卡片上下边框 2
    private const double SideChromeH = 28 + 46 + 1 + 30 + 2;

    private bool _closing;
    /// <summary>窗口已经开始关闭：此后不允许再改可见性/尺寸，否则 WPF 会抛“窗口关闭期间”异常。</summary>
    public bool IsClosing => _closing;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    /// <summary>拖动/移动对话框时的快速跟随：只平移浮层，不重跑布局。</summary>
    public void FollowMove()
    {
        if (_closing || !IsLoaded || !FileDialogBridge.Alive(_dialog)) return;
        var rect = FileDialogBridge.Rect(_dialog);
        if (rect.Right <= rect.Left) return;

        double scale = Scale();
        if (!_hasFollowRect || Math.Abs(scale - _followScale) > 0.01)
        {
            Reposition();
            return;
        }

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        int oldWidth = _followRect.Right - _followRect.Left;
        int oldHeight = _followRect.Bottom - _followRect.Top;
        if (width != oldWidth || height != oldHeight)
        {
            // 缩放窗口仍走完整重排；纯拖动只移动，不触发 ApplyChrome/UpdateLayout。
            Reposition();
            return;
        }

        int dx = rect.Left - _followRect.Left;
        int dy = rect.Top - _followRect.Top;
        if (dx == 0 && dy == 0)
        {
            _followRect = rect;
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        var own = FileDialogBridge.Rect(hwnd);
        if (hwnd == IntPtr.Zero || own.Right <= own.Left)
        {
            Reposition();
            return;
        }

        int targetX = own.Left + dx;
        int targetY = own.Top + dy;
        SetWindowPos(hwnd, IntPtr.Zero, targetX, targetY, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

        // 同步 WPF 的逻辑坐标：Popup/PointToScreen 依赖它，但不能触发整窗重排。
        SetCurrentValue(LeftProperty, targetX / scale);
        SetCurrentValue(TopProperty, targetY / scale);
        _followRect = rect;
    }

    /// <summary>放到对话框正上方一层：插在“当前对话框上方那个窗口”的后面，保持非 Topmost。</summary>
    private void BringAboveDialog()
    {
        if (_closing || !FileDialogBridge.Alive(_dialog)) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        IntPtr above = GetWindow(_dialog, 3); // GW_HWNDPREV：对话框当前上方的窗口
        if (above == hwnd) return;
        // hWndInsertAfter 是“排在这个窗口前面”的目标；把它设为对话框上方的窗口，
        // 浮层就会落在该窗口与对话框之间，而不是被塞到对话框背后。
        SetWindowPos(hwnd, above, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Reposition()
    {
        if (_closing || !IsLoaded || !FileDialogBridge.Alive(_dialog)) return;
        var rect = FileDialogBridge.Rect(_dialog);
        var (l, t, r, b) = rect;
        if (r <= l) return;

        double scale = Scale();
        double dl = l / scale, dr = r / scale, dt = t / scale, db = b / scale;
        double dlgW = dr - dl;
        double dlgH = db - dt;

        string style = _app.Settings.DialogBarStyle;
        bool drawer = style == "drawer";
        string side = drawer ? "bottom" : _app.Settings.DialogBarSide;
        bool vertical = !drawer && side is "left" or "right";
        bool panel = drawer || vertical;

        // 抽屉要贴住对话框“看得见的底边”。GetWindowRect 含 Win11 外框投影，
        // 直接用 db 会多出一圈透明间隔，所以抽屉改用 DWM 的可见边界。
        double attachBottom = db;
        if (drawer)
        {
            var (_, _, _, visibleBottom) = FileDialogBridge.VisibleRect(_dialog);
            if (visibleBottom > 0) attachBottom = visibleBottom / scale;
        }

        // 左右贴边时把卡片底边直接贴到窗口底边，裁掉向下的阴影，
        // 否则卡片虽然与对话框同高，底部那圈投影仍会显得多出一截。
        if (vertical && Math.Abs(Card.Margin.Bottom) > 0.5)
            Card.Margin = new Thickness(Shadow, Shadow, Shadow, 0);
        else if (!vertical && Math.Abs(Card.Margin.Bottom - Shadow) > 0.5)
            Card.Margin = new Thickness(Shadow);

        // 卡片宽：侧边是竖向面板，抽屉是窄长小票，贴边条按长度设置
        double cardW;
        if (drawer)
        {
            cardW = Math.Clamp(dlgW * 0.42, 480, 620);
        }
        else if (vertical)
        {
            cardW = Math.Clamp(_app.Settings.DialogBarSideWidth, 280, 480);
        }
        else
        {
            double maxW = Math.Max(300, dlgW - Inset * 2);
            cardW = _app.Settings.DialogBarWidth switch
            {
                "short" => Math.Min(480, maxW),
                "long" => Math.Min(720, maxW),
                "full" => dlgW,
                "custom" => _app.Settings.DialogBarCustomMode == "percent"
                    ? Math.Clamp(dlgW * _app.Settings.DialogBarCustomPercent / 100.0, 300, dlgW)
                    : Math.Min(Math.Max(300, _app.Settings.DialogBarCustomWidth), dlgW),
                _ => Math.Min(600, maxW)
            };
        }

        double winW = cardW + Shadow * 2;
        if (Math.Abs(Width - winW) > 0.5)
        {
            Width = winW;
            UpdateLayout();
        }

        // 内容骨架：侧边面板与抽屉固定为竖向结构，贴边条保持一条横向输入
        ApplyChrome(drawer, vertical);
        if (drawer) ApplySeamColor(dl, attachBottom, scale);

        // 左右贴边时直接锁定窗口高度，避免每次缩放都走 SizeToContent 的测量/布局，
        // 这样拖动对话框上下边时面板能贴着鼠标实时变化。
        if (vertical)
        {
            if (SizeToContent != SizeToContent.Manual)
                SizeToContent = SizeToContent.Manual;
            double targetH = dlgH + Shadow;
            if (Math.Abs(Height - targetH) > 0.5)
                Height = targetH;
        }
        else if (SizeToContent != SizeToContent.Height)
        {
            SizeToContent = SizeToContent.Height;
            ClearValue(HeightProperty);
        }

        bool hasQuery = QueryBox.Text.Trim().Length > 0;
        bool drawerIdle = drawer && !hasQuery;
        if (drawer)
        {
            // 空闲时搜索行就是卡片最后一行，底角跟着窗口一起收圆
            HeaderSurface.CornerRadius = drawerIdle ? new CornerRadius(0, 0, 8, 8) : new CornerRadius(0);
        }
        bool hasList = ResultList.Visibility == Visibility.Visible && ResultList.Items.Count > 0;
        double listH = hasList ? Math.Min(ResultList.Items.Count * RowH + 8, ListMax) : 0;
        double bodyH;
        if (vertical)
        {
            // 左右贴边：面板与文件对话框同高，正文吃掉骨架之外的剩余高度
            bodyH = Math.Max(0, dlgH - SideChromeH);
        }
        else if (drawer)
        {
            // 抽屉未输入时只保留搜索行，输入后才展开内容区
            bodyH = drawerIdle ? 0 : DrawerBodyH;
        }
        else
        {
            bodyH = listH;
        }

        if (Math.Abs(ResultList.MaxHeight - bodyH) > 0.5)
        {
            ResultList.MaxHeight = bodyH;
        }
        if (Math.Abs(Body.Height - bodyH) > 0.5)
        {
            Body.Height = bodyH;
        }

        bool empty = panel && !hasList && !drawerIdle;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty)
        {
            bool typed = QueryBox.Text.Trim().Length > 0;
            EmptyTitle.Text = typed ? "没有匹配结果" : "输入关键词开始搜索";
            EmptyHint.Text = typed
                ? (_scope.Length > 0 ? "换个关键词，或切换盘符试试" : "换个关键词试试")
                : drawer ? "结果会从抽屉里展开" : "结果会显示在侧边面板里";
        }

        Separator.Visibility = !drawer && (panel || hasList) ? Visibility.Visible : Visibility.Collapsed;
        Perforation.Visibility = drawer && !drawerIdle ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = panel && !drawerIdle ? Visibility.Visible : Visibility.Collapsed;
        FooterCount.Text = hasList && !drawerIdle ? $"{ResultList.Items.Count} 项" : "";
        UpdateLayout();

        // 不做屏幕边界夹取：对话框拖到屏幕外，搜索条也跟着出去
        double winH;
        double cardH;
        if (vertical)
        {
            // 高度已经由对话框直接算出，不再读 ActualHeight，少一次布局同步
            winH = dlgH + Shadow;
            cardH = dlgH;
        }
        else
        {
            UpdateLayout();
            winH = ActualHeight;
            cardH = winH - Shadow * 2;
        }
        string align = _app.Settings.DialogBarAlign;

        // 水平贴边时计算左右偏移；左右贴边时面板与对话框同高，不再做上下对齐偏移
        double sideInset = 0;
        if (!vertical)
        {
            double slackX = Math.Max(0, dlgW - cardW);
            sideInset = align switch
            {
                "start" => Math.Min(Inset, slackX),
                "end" => Math.Max(0, slackX - Inset),
                _ => slackX / 2
            };
        }

        double left, top;
        switch (side)
        {
            case "top":
                left = dl + sideInset - Shadow;
                top = dt - Gap - cardH - Shadow;
                break;
            case "left":
                left = dl - Gap - cardW - Shadow;
                top = dt - Shadow;
                break;
            case "right":
                left = dr + Gap - Shadow;
                top = dt - Shadow;
                break;
            default:
                left = dl + sideInset - Shadow;
                // 抽屉直接咬住对话框可见底边，并压住 1px 外框缝；贴边条留 6px 呼吸
                top = drawer ? attachBottom - Shadow - 1 : db + Gap - Shadow;
                break;
        }

        // 对话框还在屏幕内时，把浮层夹在工作区内：
        // 底部抽屉遇到任务栏/屏幕底边时至少保证搜索行可见，不整条掉到屏幕外。
        var work = SystemParameters.WorkArea;
        double workL = work.Left, workT = work.Top, workR = work.Right, workB = work.Bottom;
        bool dialogOnScreen = rect.Right > workL * scale && rect.Left < workR * scale
            && rect.Bottom > workT * scale && rect.Top < workB * scale;
        if (dialogOnScreen)
        {
            left = Math.Clamp(left, workL, Math.Max(workL, workR - winW));
            top = Math.Clamp(top, workT, Math.Max(workT, workB - winH));
        }

        Left = left;
        Top = top;

        _followRect = rect;
        _followScale = scale;
        _hasFollowRect = true;
    }

    private void ApplyChrome(bool drawer, bool vertical)
    {
        bool panel = drawer || vertical;
        TopCap.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
        TopCap.Height = drawer ? 0 : vertical ? 28 : 0;
        DrawerGrip.Visibility = Visibility.Collapsed;
        SideBrand.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = panel ? Visibility.Collapsed : Visibility.Visible;
        var surface = drawer
            ? new SolidColorBrush(_seamColor ?? SurfaceFallback())
            : Brushes.Transparent;
        SearchHeader.Background = surface;
        HeaderSurface.Background = surface;

        UpdatePlaceholder();
        FooterHint.Text = drawer ? "Enter 打开 · Esc 收起" : "Enter 打开 · Esc 隐藏";
        Card.CornerRadius = drawer ? new CornerRadius(0, 0, 8, 8) : new CornerRadius(12);
        // 抽屉咬住对话框的那一条顶边不画框，只保留左、右、下三边，看起来像对话框向下长出来的一截
        Card.BorderThickness = drawer ? new Thickness(1, 0, 1, 1) : new Thickness(1);
        Card.BorderBrush = (Brush)FindResource("DialogFrameBrush");
        HeaderSurface.CornerRadius = new CornerRadius(0);
        ApplyCardShadow(drawer);
    }

    /// <summary>抽屉贴在对话框底边时，把搜索行染成对话框底栏色，让两者像同一个窗口。</summary>
    private void ApplySeamColor(double dialogLeft, double attachBottom, double scale)
    {
        _seamColor ??= SampleDialogSurface(dialogLeft, attachBottom, scale) ?? SurfaceFallback();
        var brush = new SolidColorBrush(_seamColor.Value);
        SearchHeader.Background = brush;
        HeaderSurface.Background = brush;
    }

    private static Color SurfaceFallback()
        => ThemeService.IsDark ? Color.FromRgb(0x20, 0x21, 0x24) : Color.FromRgb(0xF0, 0xF0, 0xF0);

    private static Color? SampleDialogSurface(double dialogLeft, double attachBottom, double scale)
    {
        try
        {
            // 取底边上方 22 DIP、左边内侧 40 DIP 的一点：避开浮层和圆角，落在对话框底栏。
            int x = (int)Math.Round((dialogLeft + 40) * scale);
            int y = (int)Math.Round((attachBottom - 22) * scale);
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            try
            {
                uint c = GetPixel(dc, x, y);
                if (c == 0xFFFFFFFF) return null;
                return Color.FromRgb((byte)(c & 0xFF), (byte)((c >> 8) & 0xFF), (byte)((c >> 16) & 0xFF));
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }
        catch { return null; }
    }

    /// <summary>抽屉贴着对话框时，用下方的柔和阴影托住左右和底边，顶边仍咬住对话框。</summary>
    private void ApplyCardShadow(bool drawer)
    {
        if (drawer)
        {
            if (Card.Effect is DropShadowEffect { Direction: 270, ShadowDepth: 6 }) return;
            Card.Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.20,
                Color = Colors.Black
            };
            return;
        }

        if (Card.Effect is DropShadowEffect { Direction: 315, ShadowDepth: 4 }) return;
        Card.Effect = new DropShadowEffect
        {
            BlurRadius = 20,
            ShadowDepth = 4,
            Direction = 315,
            Opacity = 0.45,
            Color = Colors.Black
        };
    }

    private double Scale()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 96;
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private void QueryBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        Placeholder.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _ = SearchAsync();
    }

    private string CurrentFolderSearchScope()
    {
        var folder = FileDialogBridge.FolderPath(_dialog) ?? _dialogFolder;
        if (string.IsNullOrWhiteSpace(folder)) return "";
        _dialogFolder = folder;
        var path = folder.TrimEnd('\\');
        return path.Length == 0 ? folder : path + "\\";
    }

    private async Task SearchAsync()
    {
        var q = QueryBox.Text.Trim();
        int gen = ++_gen;
        if (q.Length == 0)
        {
            Apply(new List<DlgHit>());
            return;
        }

        List<SearchHit> hits;
        try
        {
            string scope = _currentFolder ? CurrentFolderSearchScope() : _scope;
            hits = await Task.Run(() => _app.Searcher.Search(q, 8, scope));
        }
        catch { hits = new List<SearchHit>(); }
        if (gen != _gen) return;

        var list = hits.Select(hit => new DlgHit
        {
            Name = System.IO.Path.GetFileName(hit.Path.TrimEnd('\\')),
            Dir = System.IO.Path.GetDirectoryName(hit.Path) ?? "",
            Path = hit.Path,
            Query = q,
            Icon = IconProvider.Get(hit.Path, hit.Ext, hit.IsDir)
        }).ToList();

        Apply(list);
    }

    private void Apply(List<DlgHit> items)
    {
        ResultList.ItemsSource = items;
        bool has = items.Count > 0;
        ResultList.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ResultList.SelectedIndex = has ? 0 : -1;
        Hint.Text = has ? "Enter 打开 · Esc 隐藏" : "Esc 隐藏";

        Dispatcher.BeginInvoke(new Action(Reposition), DispatcherPriority.Loaded);
    }

    private void Move(int delta)
    {
        int count = ResultList.Items.Count;
        if (count == 0) return;
        int idx = Math.Clamp(ResultList.SelectedIndex + delta, 0, count - 1);
        ResultList.SelectedIndex = idx;
        ResultList.ScrollIntoView(ResultList.SelectedItem);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            BuildScopeMenu();
            PrepareScopePopupPlacement();
            ScopePopup.IsOpen = true;
            return;
        }

        if (ScopePopup.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true;
                    ScopePopup.IsOpen = false;
                    QueryBox.Focus();
                    return;
                case Key.Down:
                    e.Handled = true;
                    MoveScope(1);
                    return;
                case Key.Up:
                    e.Handled = true;
                    MoveScope(-1);
                    return;
                case Key.Enter when _scopeRows.Count > 0:
                    e.Handled = true;
                    SelectScope(_scopeRows[_scopeIndex].Value);
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                HideToDialog();
                break;
            case Key.Down:
                e.Handled = true;
                Move(1);
                break;
            case Key.Up:
                e.Handled = true;
                Move(-1);
                break;
            case Key.Enter:
                e.Handled = true;
                CommitSelected();
                break;
        }
    }

    private void ResultList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => CommitSelected();

    private void CommitSelected()
    {
        if (_closing || ResultList.SelectedItem is not DlgHit hit) return;
        bool ok = FileDialogBridge.Commit(_dialog, hit.Path);
        if (ok)
        {
            _closing = true;
            Close();
        }
    }

    private void HideToDialog()
    {
        if (_closing) return;
        if (FileDialogBridge.Alive(_dialog)) SetForegroundWindow(_dialog);
        Hide();
    }
}

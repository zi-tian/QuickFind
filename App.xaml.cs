using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using QuickFind.Core;
using QuickFind.Platform;

namespace QuickFind;

public partial class App : Application
{
    public static App Instance => (App)Application.Current;

    public AppSettings Settings { get; private set; } = new();
    public IndexDb Db { get; private set; } = null!;
    public UsageStore Usage { get; private set; } = null!;
    public IndexSnapshot Snapshot { get; private set; } = new();
    public SearchEngine Searcher { get; private set; } =
        new(new IndexSnapshot(), new ConcurrentDictionary<string, (int, long)>());
    /// <summary>开始菜单 / UWP 的独立应用启动索引，随程序启动重建。</summary>
    public AppCatalog Apps { get; private set; } = AppCatalog.Empty;

    public event Action<string>? StatusChanged;
    public event Action? IndexUpdated;
    public event Action? SettingsChanged;
    /// <summary>应用启动索引建好后通知主窗，让已经打开的搜索补上应用结果。</summary>
    public event Action? AppIndexUpdated;
    /// <summary>搜索盘符范围变化：主窗、对话框搜索条共享同一份范围。</summary>
    public event Action? SearchScopeChanged;

    public bool IsIndexing { get; private set; }

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private HotkeyManager? _hotkeys;
    private CommandHotkeyService? _commandHotkeys;
    private ExplorerDirectCommandService? _explorerDirect;
    private ExplorerInlineSearchService? _explorerInline;
    private TrayService? _tray;
    private MemoryTrimmer? _memoryTrimmer;
    private MainWindow? _window;
    private readonly CancellationTokenSource _cts = new();
    private bool _firstRun;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 托盘常驻程序绝不能因为一次 UI 异常就整个退出：记日志、吞掉，保持运行
        DispatcherUnhandledException += (_, args) =>
        {
            LogDiag("未处理异常: " + args.Exception);
            args.Handled = true;
        };

        // 注册表右键菜单调用的轻量动作：复制路径/终端/属性不拉起主窗，也不抢单实例。
        if (TryRunStandaloneCommand(e.Args))
        {
            Shutdown();
            return;
        }

        // 单实例：第二个进程通知已运行实例显示窗口后退出
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Global\QuickFind.Show.v1");
        _mutex = new Mutex(true, @"Global\QuickFind.SingleInstance.v1", out bool created);
        if (!created)
        {
            // Explorer 右键菜单带路径时，先尝试把动作交给常驻实例；
            // 如果它还在启动，退回普通唤起，避免右键点了没反应。
            string? explorerPath = ReadArg(e.Args, "--explorer-search");
            if (!string.IsNullOrWhiteSpace(explorerPath) &&
                CommandPipe.TrySend("search\t" + explorerPath))
            {
                Shutdown();
                return;
            }

            try { _showEvent.Set(); } catch { }
            Shutdown();
            return;
        }

        CommandPipe.Received += line =>
            Dispatcher.BeginInvoke(new Action(() => HandlePipeCommand(line)));
        CommandPipe.Start();

        ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, __) => Dispatcher.BeginInvoke(new Action(ShowWindow)), null, Timeout.Infinite, false);

        Settings = AppSettings.Load();
        ThemeService.Apply(Settings.Theme, Settings.Palette, Settings.CustomAccent);
        IconTheme.Apply(Settings.IconTheme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, __) =>
        {
            if (Settings.Theme is not ("system" or "win11")) return;
            Dispatcher.BeginInvoke(new Action(() =>
                ThemeService.Apply(Settings.Theme, Settings.Palette, Settings.CustomAccent)));
        };
        if (!AppSettings.Exists) Settings.Save();
        _firstRun = !Settings.WelcomeSeen;
        Db = new IndexDb(AppSettings.DbPath);
        Usage = new UsageStore(Db);
        Searcher = new SearchEngine(Snapshot, new ConcurrentDictionary<string, (int, long)>());

        _hotkeys = new HotkeyManager();
        _hotkeys.Triggered += () =>
        {
            LogHotkey("triggered");
            Dispatcher.BeginInvoke(new Action(ShowWindow));
        };
        _hotkeys.Start(Settings.Hotkey, Settings.CustomHotkey);
        if (!string.IsNullOrEmpty(_hotkeys.Error)) LogHotkey(_hotkeys.Error);
        StartCommandHotkeys();
        StartExplorerDirectInput();
        StartExplorerInlineSearch();

        _tray = new TrayService(this);
        _tray.Install();
        _memoryTrimmer = new MemoryTrimmer(() => _window is not { IsVisible: true } && !IsIndexing);
        StartDialogWatcher();
        StartExplorerCommandWatcher();

        if (Settings.StartWithWindows) SetStartup(true, Settings);

        Dispatcher.BeginInvoke(new Action(() => _ = InitializeAsync()));
        if (_firstRun)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ShowWindow();
                _window?.ShowWelcome();
            }));
        string? startupExplorerPath = ReadArg(e.Args, "--explorer-search");
        if (!string.IsNullOrWhiteSpace(startupExplorerPath))
            Dispatcher.BeginInvoke(new Action(() => HandleExplorerSearch(startupExplorerPath)));
        else if (e.Args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
            Dispatcher.BeginInvoke(new Action(OpenSettings));
        else if (e.Args.Any(a => a.Equals("--show", StringComparison.OrdinalIgnoreCase)))
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ShowWindow();
                var q = e.Args.FirstOrDefault(a => a.StartsWith("--query=", StringComparison.OrdinalIgnoreCase));
                if (q != null) _window?.SetQuery(Uri.UnescapeDataString(q["--query=".Length..]));
                if (e.Args.Any(a => a.Equals("--favorites", StringComparison.OrdinalIgnoreCase)))
                    _window?.ShowFavorites();
            }));
        else if (e.Args.Any(a => a.Equals("--menu", StringComparison.OrdinalIgnoreCase)))
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _menuPreview?.Close();
                _menuPreview = new TrayMenuWindow(this);
                _menuPreview.ShowAtCursor();
            }));
    }

    private static string? ReadArg(string[] args, string name)
    {
        string prefix = name + "=";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Length)
                return args[i + 1];
            if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return args[i][prefix.Length..];
        }
        return null;
    }

    /// <summary>Explorer 右键菜单里的轻量动作，不启动主窗。</summary>
    private static bool TryRunStandaloneCommand(string[] args)
    {
        if (args.Any(a => a.Equals("--install-context-menu", StringComparison.OrdinalIgnoreCase)))
        {
            ExplorerContextMenu.Install();
            return true;
        }
        if (args.Any(a => a.Equals("--uninstall-context-menu", StringComparison.OrdinalIgnoreCase)))
        {
            ExplorerContextMenu.Uninstall();
            return true;
        }

        string? action = args.FirstOrDefault(a =>
            a.Equals("--copy-path", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--terminal", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--properties", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--reveal", StringComparison.OrdinalIgnoreCase));
        if (action == null) return false;

        string? path = ReadArg(args, action);
        if (string.IsNullOrWhiteSpace(path)) return true;
        try
        {
            if (action.Equals("--copy-path", StringComparison.OrdinalIgnoreCase))
                Clipboard.SetText(path);
            else if (action.Equals("--terminal", StringComparison.OrdinalIgnoreCase))
                ShellActions.OpenTerminal(path);
            else if (action.Equals("--properties", StringComparison.OrdinalIgnoreCase))
                ShellActions.ShowProperties(path);
            else
                ShellActions.Reveal(path);
        }
        catch { }
        return true;
    }

    private void HandlePipeCommand(string line)
    {
        const string prefix = "search\t";
        if (line.StartsWith(prefix, StringComparison.Ordinal))
            HandleExplorerSearch(line[prefix.Length..]);
    }

    private void HandleExplorerSearch(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        ShowWindow();
        string query = Path.GetFileName(path.TrimEnd('\\', '/'));
        if (string.IsNullOrWhiteSpace(query)) query = path.TrimEnd('\\', '/');
        if (!string.IsNullOrWhiteSpace(query)) _window?.SetQuery(query);
    }

    private async Task InitializeAsync()
    {
        if (Environment.GetCommandLineArgs().Any(a => a == "--selftest"))
        {
            try { await Task.Run(SearchSelfTest.Run); }
            catch (Exception ex) { LogDiag("SELFTEST FAILED " + ex); }
            Shutdown();
            return;
        }

        var scaleArg = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--scale=", StringComparison.OrdinalIgnoreCase));
        if (scaleArg != null && int.TryParse(scaleArg["--scale=".Length..], out int scaleCount) &&
            scaleCount > 0)
        {
            try { await Task.Run(() => SearchBench.RunSynthetic(scaleCount)); }
            catch (Exception ex) { LogDiag("SCALE FAILED " + ex); }
            Shutdown();
            return;
        }

        try
        {
            await Task.Run(() =>
            {
                Snapshot = Db.LoadSnapshot();
                Usage.LoadAll();
                Searcher = new SearchEngine(Snapshot, Usage.Map);
                Apps = AppCatalog.Build();
                LogDiag($"APPINDEX {Apps.Count} apps");
            });
            AppIndexUpdated?.Invoke();

            if (Environment.GetCommandLineArgs().Any(a => a == "--bench"))
            {
                SearchBench.Run(Searcher,
                    Environment.GetCommandLineArgs().Any(a => a == "--cold"));
                Shutdown();
                return;
            }

            if (Environment.GetCommandLineArgs().Any(a => a == "--mem"))
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                LogDiag($"MEM 载入后: managed={GC.GetTotalMemory(false) / 1048576}MB " +
                        $"ws={Environment.WorkingSet / 1048576}MB rows={Searcher.Total}");
            }
            if (Environment.GetCommandLineArgs().Any(a => a == "--rescan"))
            {
                var n = await Task.Run(() => new IncrementalScanner(Db).RunAsync(_cts.Token));
                LogDiag($"RESCAN 变化 {n} 处，索引 {Db.Count()} 项");
                await ReloadAsync();
            }

            if (Searcher.Total == 0)
            {
                await RebuildIndexAsync();
            }
            else
            {
                SetStatus($"索引 {Searcher.Total:N0} 项 · 应用 {Apps.Count} 个 · 更新于 {Db.GetMeta("last_index")}");
                IndexUpdated?.Invoke();
                AttachTestDialogFromArgs();
                _ = IncrementalLoopAsync();
                _ = MaintenanceAsync();
                _ = VerifyRemovableRootsAsync();
            }
            if (!string.IsNullOrEmpty(_hotkeys?.Error)) SetStatus(_hotkeys!.Error);
        }
        catch (Exception ex)
        {
            SetStatus("初始化失败：" + ex.Message);
        }
    }

    /// <summary>启动后的维护：补全老索引的拼音字段、压缩升级后的数据库文件。</summary>
    private async Task MaintenanceAsync()
    {
        if (Db.GetMeta("pyfull_ver") != "2") await BackfillPinyinAsync();
        if (Db.GetMeta("needs_vacuum") == "1")
        {
            try
            {
                SetStatus("正在压缩索引数据库…");
                long before = 0;
                try { before = new FileInfo(AppSettings.DbPath).Length; } catch { }
                await Task.Run(() => Db.Vacuum());
                long after = 0;
                try { after = new FileInfo(AppSettings.DbPath).Length; } catch { }
                SetStatus(before > after
                    ? $"索引已压缩，释放 {(before - after) / 1048576} MB"
                    : "索引压缩完成");
            }
            catch (Exception ex) { SetStatus("索引压缩跳过：" + ex.Message); }
        }
        else
        {
            try
            {
                var wal = AppSettings.DbPath + "-wal";
                if (File.Exists(wal) && new FileInfo(wal).Length > 64L * 1048576)
                    await Task.Run(() => Db.Checkpoint());
            }
            catch { }
        }
    }

    /// <summary>老索引升级：后台补齐中文名的全拼字段，完成后静默重载。</summary>
    private async Task BackfillPinyinAsync()
    {
        try
        {
            SetStatus("正在补全拼音索引（支持全拼搜索）…");
            var n = await Task.Run(() => Db.BackfillPinyinFull());
            await ReloadAsync();
            SetStatus($"拼音索引已补全 {n:N0} 项 · 现在可输入全拼搜索");
        }
        catch (Exception ex)
        {
            SetStatus("拼音索引补全失败：" + ex.Message);
        }
    }

    private async Task IncrementalLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(10), _cts.Token); }
            catch (TaskCanceledException) { return; }

            if (IsIndexing) continue;
            try
            {
                var changes = await new IncrementalScanner(Db).RunAsync(_cts.Token);
                if (changes > 0)
                {
                    await ReloadAsync();
                    Db.SetMeta("last_index", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                    SetStatus($"索引 {Searcher.Total:N0} 项 · 增量更新 {changes} 处");
                }
            }
            catch { }
        }
    }

    /// <summary>文件操作后跑一次增量扫描并重载内存索引。</summary>
    public async Task RefreshIndexAsync()
    {
        if (IsIndexing) return;
        try
        {
            var changes = await Task.Run(() => new IncrementalScanner(Db).RunAsync(_cts.Token));
            if (changes > 0) await ReloadAsync();
        }
        catch { }
    }

    public async Task RebuildIndexAsync()
    {        if (IsIndexing) return;
        IsIndexing = true;
        SetStatus("正在建立索引…首次运行需要几分钟");
        try
        {
            var scanner = new Scanner(Db);
            scanner.Progress += p => SetStatus(
                $"正在建立索引… {p.Files:N0} 项   {Shorten(p.CurrentDir)}");
            long total = await scanner.RebuildAsync(Settings.Roots, Settings.ExcludePaths, _cts.Token);
            RememberRootSignatures();
            await ReloadAsync();
            SetStatus($"索引 {total:N0} 项 · 更新于 {DateTime.Now:HH:mm}");
        }
        catch (Exception ex)
        {
            SetStatus("索引失败：" + ex.Message);
        }
        finally
        {
            IsIndexing = false;
        }
    }

    public async Task EnsureRootIndexedAsync(string root, bool force = false)
    {
        var drive = Path.GetPathRoot(root ?? "") ?? "";
        if (drive.Length != 3 || drive[1] != ':') return;

        bool known = Settings.Roots.Any(r =>
            string.Equals(Path.GetPathRoot(r), drive, StringComparison.OrdinalIgnoreCase));
        if (!known)
        {
            Settings.Roots.Add(drive);
            Settings.Save();
        }

        // 同一个盘符换了 U 盘/移动硬盘时，卷标或容量会变；只有变化才重扫这个盘。
        string sig = "";
        try
        {
            var di = new DriveInfo(drive);
            if (di.IsReady) sig = $"{di.VolumeLabel}|{di.TotalSize}";
        }
        catch { }

        string key = "rootsig:" + drive;
        bool changed = force || Db.GetMeta(key) != sig;
        if (known && !changed) return;
        if (IsIndexing) return;

        IsIndexing = true;
        SetStatus($"正在索引 {drive} …");
        try
        {
            var scanner = new Scanner(Db);
            scanner.Progress += p => SetStatus(
                $"正在索引 {drive} … {p.Files:N0} 项   {Shorten(p.CurrentDir)}");
            await scanner.RescanRootAsync(drive, Settings.ExcludePaths, _cts.Token);
            Db.SetMeta(key, sig);
            await ReloadAsync();
            SetStatus($"索引 {drive} 已更新 · {DateTime.Now:HH:mm}");
        }
        catch (Exception ex)
        {
            SetStatus("索引失败：" + ex.Message);
        }
        finally
        {
            IsIndexing = false;
        }
    }

    private async Task VerifyRemovableRootsAsync()
    {
        await Task.Delay(1500);
        foreach (var root in Settings.Roots.ToList())
        {
            try
            {
                var di = new DriveInfo(Path.GetPathRoot(root) ?? "");
                if (di.DriveType != DriveType.Removable || !di.IsReady) continue;
            }
            catch { continue; }
            await EnsureRootIndexedAsync(root);
        }
    }

    private void RememberRootSignatures()
    {
        foreach (var root in Settings.Roots)
        {
            var drive = Path.GetPathRoot(root) ?? "";
            if (drive.Length != 3) continue;
            try
            {
                var di = new DriveInfo(drive);
                if (di.IsReady) Db.SetMeta("rootsig:" + drive, $"{di.VolumeLabel}|{di.TotalSize}");
            }
            catch { }
        }
    }

    public async Task ReloadAsync()
    {
        var snap = await Task.Run(() =>
        {
            var s = Db.LoadSnapshot();
            Usage.LoadAll();
            return s;
        });
        Snapshot = snap;
        Searcher = new SearchEngine(snap, Usage.Map);
        IndexUpdated?.Invoke();
        // 预热：首次检索会 JIT 编译，先跑一次让后续输入控制在毫秒级
        _ = Task.Run(() =>
        {
            try { Searcher.Search("a", 5); Searcher.Search("test", 5); } catch { }
        });
    }

    public void SetStatus(string text)
    {
        if (Dispatcher.CheckAccess()) StatusChanged?.Invoke(text);
        else Dispatcher.BeginInvoke(new Action(() => StatusChanged?.Invoke(text)));
    }

    public void ShowWindow()
    {
        _memoryTrimmer?.Touch();
        LogDiag("ShowWindow 调用\n" + Environment.StackTrace);
        CaptureExplorerCommandFolder();
        EnsureWindow().ShowAtCursor();
    }

    private MainWindow EnsureWindow()
    {
        if (_window == null)
        {
            _window = new MainWindow(this);
            _window.Closed += (_, __) => _window = null;
        }
        return _window;
    }

    // 从资源管理器唤起时记录的当前文件夹，供 .. / mkdir / touch 使用。
    private string? _commandExplorerFolder;
    private long _commandExplorerFolderAt;
    private const int CommandExplorerFolderTtlMs = 15 * 60 * 1000;
    private DispatcherTimer? _explorerCommandTimer;

    public string? CurrentExplorerFolder
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_commandExplorerFolder)) return null;
            if (Environment.TickCount64 - _commandExplorerFolderAt > CommandExplorerFolderTtlMs)
            {
                _commandExplorerFolder = null;
                return null;
            }
            return Directory.Exists(_commandExplorerFolder) ? _commandExplorerFolder : null;
        }
    }

    private void StartExplorerCommandWatcher()
    {
        _explorerCommandTimer?.Stop();
        _explorerCommandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _explorerCommandTimer.Tick += (_, __) => CaptureExplorerCommandFolder();
        _explorerCommandTimer.Start();
    }

    private void CaptureExplorerCommandFolder()
    {
        try
        {
            var fg = FileDialogBridge.Foreground;
            if (!ExplorerFolders.IsExplorer(fg)) return;

            var folder = ExplorerFolders.CurrentFolder(fg);
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                _commandExplorerFolder = folder;
                _commandExplorerFolderAt = Environment.TickCount64;
            }
        }
        catch { }
    }

    private SettingsWindow? _settingsWindow;
    private TrayMenuWindow? _menuPreview;

    // -------------------------------------------------- 文件对话框搜索条
    private DispatcherTimer? _dialogTimer;
    private DialogSearchWindow? _dialogSearch;
    private IntPtr _dialogHwnd;
    private bool _testDialogAttach;

    // Explorer 当前选中的文件夹：切回文件对话框时自动跳过去。
    private string? _pendingExplorerFolder;
    private long _pendingExplorerFolderAt;
    private long _pendingExplorerVersion;
    private readonly Dictionary<IntPtr, long> _explorerJumpApplied = new();
    private const int ExplorerFolderTtlMs = 5 * 60 * 1000;

    private void StartDialogWatcher()
    {
        _dialogTimer?.Stop();
        _dialogTimer = null;
        CloseDialogSearch();
        if (!Settings.DialogSearch) return;

        _dialogTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _dialogTimer.Tick += (_, __) => PollForegroundDialog();
        _dialogTimer.Start();
    }

    private void PollForegroundDialog()
    {
        try { PollForegroundDialogCore(); }
        catch (Exception ex) { LogDiag("PollForegroundDialog 异常: " + ex.Message); }
    }

    private void PollForegroundDialogCore()
    {
        var fg = FileDialogBridge.Foreground;
        TrackExplorerSelection(fg);

        if (_dialogSearch != null)
        {
            if (_dialogSearch.IsClosing) { CloseDialogSearch(); return; }
            if (!FileDialogBridge.Alive(_dialogHwnd)) { CloseDialogSearch(); return; }

            // 另一个文件对话框抢到前台：先收掉旧的，再挂新的。
            if (!_testDialogAttach && FileDialogBridge.IsFileDialog(fg) && fg != _dialogHwnd)
            {
                CloseDialogSearch();
                AttachDialog(fg);
                return;
            }

            // 从资源管理器回到同一个文件对话框时，消费期间选中的文件夹。
            if (!_testDialogAttach && fg == _dialogHwnd)
                _dialogSearch.TryFollowExplorerFolder();

            _dialogSearch.FollowMove();
            return;
        }

        if (FileDialogBridge.IsFileDialog(fg))
            AttachDialog(fg);
    }

    /// <summary>记录资源管理器当前选中的文件夹；回到文件对话框时只消费一次。</summary>
    private void TrackExplorerSelection(IntPtr foreground)
    {
        if (!ExplorerFolders.IsExplorer(foreground)) return;
        if (!Settings.AutoJumpExplorer)
        {
            if (_pendingExplorerFolder != null)
            {
                _pendingExplorerFolder = null;
                _pendingExplorerVersion++;
            }
            return;
        }

        var folder = ExplorerFolders.FolderForJump(foreground);
        if (string.IsNullOrWhiteSpace(folder))
        {
            if (_pendingExplorerFolder != null)
            {
                _pendingExplorerFolder = null;
                _pendingExplorerVersion++;
            }
            return;
        }

        if (!string.Equals(folder, _pendingExplorerFolder, StringComparison.OrdinalIgnoreCase))
        {
            _pendingExplorerFolder = folder;
            _pendingExplorerVersion++;
            LogDiag($"EXPLORER 选中文件夹 {folder}");
        }
        _pendingExplorerFolderAt = Environment.TickCount64;
    }

    /// <summary>取 Explorer 文件夹给新挂上的文件对话框；同一对话框同一版本只自动跳一次。</summary>
    public string? TakeExplorerFolderForJump(IntPtr dialog)
    {
        if (!Settings.AutoJumpExplorer) return null;
        if (string.IsNullOrWhiteSpace(_pendingExplorerFolder)) return null;
        if (Environment.TickCount64 - _pendingExplorerFolderAt > ExplorerFolderTtlMs) return null;
        if (_explorerJumpApplied.TryGetValue(dialog, out long version) && version == _pendingExplorerVersion)
            return null;

        if (_explorerJumpApplied.Count > 64)
        {
            foreach (var pair in _explorerJumpApplied.ToList())
                if (!FileDialogBridge.Alive(pair.Key)) _explorerJumpApplied.Remove(pair.Key);
        }
        _explorerJumpApplied[dialog] = _pendingExplorerVersion;
        return _pendingExplorerFolder;
    }

    /// <summary>把搜索浮层挂到指定对话框；正常流程由前台窗口轮询触发。</summary>
    private void AttachDialog(IntPtr dialog)
    {
        if (_dialogSearch != null) return;
        _dialogHwnd = dialog;
        var win = new DialogSearchWindow(this);
        _dialogSearch = win;
        win.Closed += (_, __) =>
        {
            // 旧浮层异步关闭时可能已经有新对话框接管，不能把新实例的 hook 卸掉。
            if (!ReferenceEquals(_dialogSearch, win)) return;
            WindowFollowHook.Uninstall();
            _dialogSearch = null;
            _dialogHwnd = IntPtr.Zero;
        };

        // 监听对话框销毁：不依赖 600ms 轮询，关闭文件选择器时浮层立刻收掉。
        WindowFollowHook.Install(dialog,
            () => { try { _dialogSearch?.FollowMove(); } catch { } },
            () =>
            {
                LogDiag($"DIALOGCLOSE dialog={dialog}");
                CloseDialogSearch();
            });

        try { win.Attach(dialog); }
        catch (Exception ex)
        {
            LogDiag("AttachDialog 失败: " + ex.Message);
            CloseDialogSearch();
        }
    }

    /// <summary>测试辅助：--attach-dialog=HWND 直接挂到已在屏幕上的文件对话框。</summary>
    private void AttachTestDialogFromArgs()
    {
        var arg = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--attach-dialog=", StringComparison.OrdinalIgnoreCase));
        if (arg == null) return;
        if (!long.TryParse(arg["--attach-dialog=".Length..], out long raw) || raw == 0) return;
        var dialog = new IntPtr(raw);
        if (!FileDialogBridge.IsFileDialog(dialog))
        {
            LogDiag($"测试挂载失败：{raw} 不是文件对话框");
            return;
        }
        _testDialogAttach = true;
        AttachDialog(dialog);
        LogDiag($"测试挂载文件对话框 hwnd={raw}");
    }

    private void CloseDialogSearch()
    {
        WindowFollowHook.Uninstall();
        var win = _dialogSearch;
        _dialogSearch = null;
        _dialogHwnd = IntPtr.Zero;
        try
        {
            if (win != null && !win.IsClosing) win.Close();
        }
        catch { }
    }

    public void OpenSettings()
    {
        LogDiag("OpenSettings 进入");
        try
        {
            if (_settingsWindow != null)
            {
                _settingsWindow.Activate();
                return;
            }
            _settingsWindow = new SettingsWindow(this);
            LogDiag("OpenSettings 构造完成");
            _settingsWindow.Closed += (_, __) => _settingsWindow = null;
            _settingsWindow.Show();
            LogDiag("OpenSettings 已 Show");
            _settingsWindow.Activate();
            LogDiag("OpenSettings 完成");
        }
        catch (Exception ex)
        {
            LogDiag("OpenSettings 异常: " + ex);
        }
    }

    public static void LogDiag(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppSettings.DataDir, "diag.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch { }
    }

    /// <summary>最近一次热键注册失败的原因，供设置窗口提示。</summary>
    public string HotkeyError => _hotkeys?.Error ?? "";
    public string CommandHotkeyError => _commandHotkeys?.Error ?? "";

    /// <summary>某个窗口改了搜索盘符后调用，让其他窗口同步图标、占位文案和结果。</summary>
    public void NotifySearchScopeChanged() => SearchScopeChanged?.Invoke();

    /// <summary>设置窗口保存后调用：落盘、开机启动、热键重启、可选重建索引。</summary>
    public void ApplySettingsChange(bool restartHotkeys, bool rebuildIndex, bool restartCommandHotkeys = false)
    {
        Settings.Save();
        if (!Settings.AutoJumpExplorer)
        {
            _pendingExplorerFolder = null;
            _pendingExplorerVersion++;
        }
        ThemeService.Apply(Settings.Theme, Settings.Palette, Settings.CustomAccent);
        IconTheme.Apply(Settings.IconTheme);
        SetStartup(Settings.StartWithWindows, Settings);
        if (restartHotkeys) RestartHotkeys();
        if (restartCommandHotkeys) StartCommandHotkeys();
        StartExplorerDirectInput();
        StartExplorerInlineSearch();
        StartDialogWatcher();
        SettingsChanged?.Invoke();
        if (rebuildIndex) _ = RebuildIndexAsync();
    }

    private void StartCommandHotkeys()
    {
        _commandHotkeys?.Dispose();
        _commandHotkeys = new CommandHotkeyService();
        _commandHotkeys.Triggered += command =>
            Dispatcher.BeginInvoke(new Action(() => EnsureWindow().RunCustomCommand(command)));
        _commandHotkeys.Start(Settings.Commands);
        if (!string.IsNullOrEmpty(_commandHotkeys.Error)) LogHotkey("命令热键：" + _commandHotkeys.Error);
    }

    /// <summary>资源管理器地址栏直接运行：只拦截自定义命令与网页搜索，普通路径继续交给 Explorer。</summary>
    private void StartExplorerDirectInput()
    {
        _explorerDirect?.Dispose();
        _explorerDirect = null;
        if (!Settings.ExplorerDirectCommands) return;

        var service = new ExplorerDirectCommandService(
            Dispatcher,
            text =>
            {
                var command = CommandRouter.Parse(text, Settings.Commands, Settings.WebSearches);
                return command?.Kind is SearchCommandKind.Custom or SearchCommandKind.Web ? command : null;
            },
            command =>
            {
                if (command.Kind == SearchCommandKind.Web)
                {
                    ShellActions.OpenUrl(command.Url);
                    return;
                }
                if (command.Kind == SearchCommandKind.Custom && command.Definition is { } definition)
                    EnsureWindow().RunCustomCommand(definition, command.Argument);
            });
        if (service.Start()) _explorerDirect = service;
        else service.Dispose();
    }

    /// <summary>资源管理器文件列表内直接输入：首字符唤起主窗，并以当前文件夹为搜索范围。</summary>
    private void StartExplorerInlineSearch()
    {
        _explorerInline?.Dispose();
        _explorerInline = null;
        if (!Settings.ExplorerInlineSearch) return;

        var service = new ExplorerInlineSearchService(Dispatcher, (ch, explorer) =>
        {
            string? folder = ExplorerFolders.CurrentFolder(explorer);
            EnsureWindow().StartInlineSearch(ch.ToString(), folder);
        });
        if (service.Start()) _explorerInline = service;
        else service.Dispose();
    }

    private void RestartHotkeys()
    {        _hotkeys?.Dispose();
        _hotkeys = new HotkeyManager();
        _hotkeys.Triggered += () =>
        {
            LogHotkey("triggered");
            Dispatcher.BeginInvoke(new Action(ShowWindow));
        };
        _hotkeys.Start(Settings.Hotkey, Settings.CustomHotkey);
        if (!string.IsNullOrEmpty(_hotkeys.Error)) LogHotkey(_hotkeys.Error);
    }

    public void Quit()
    {
        try { _cts.Cancel(); } catch { }
        _hotkeys?.Dispose();
        _commandHotkeys?.Dispose();
        _explorerDirect?.Dispose();
        _explorerInline?.Dispose();
        _memoryTrimmer?.Dispose();
        _tray?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeys?.Dispose();
        _commandHotkeys?.Dispose();
        _explorerDirect?.Dispose();
        _explorerInline?.Dispose();
        _memoryTrimmer?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }

    private static string Shorten(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        return path.Length <= 42 ? path : path[..20] + "…" + path[^20..];
    }

    /// <summary>热键诊断日志，便于排查热键被占用的情况。</summary>
    public static void LogHotkey(string message)
    {
        try
        {
            var log = Path.Combine(AppSettings.DataDir, "hotkey.log");
            File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch { }
    }

    /// <summary>写入/移除开机启动项。</summary>
    public static void SetStartup(bool enabled, AppSettings settings)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key == null) return;
            const string name = "QuickFind";
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? "";
                if (!string.IsNullOrEmpty(exe)) key.SetValue(name, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(name, false);
            }
        }
        catch { }
    }
}

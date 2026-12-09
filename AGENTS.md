# AGENTS.md · QuickFind 开发与修改指南

> 这份文档是给**下一次接手这个项目的 AI**看的。先读它，再读 `README.md`（功能说明），最后再改代码。
> 目标：让你在 5 分钟内知道项目怎么跑、改哪里、哪些约定不能破。

## 1. 项目概况

| 项 | 值 |
| --- | --- |
| 名称 | QuickFind（快寻） |
| 类型 | Windows 桌面文件搜索工具，对标 Listary |
| 技术栈 | WPF + C#，.NET 11（`net11.0-windows`），单文件发布 |
| 目标平台 | Windows 10 / 11，x64 |
| 代码规模 | 约 20 个 Core 文件 + 10 个 Platform 文件 + 3 个 Window |

## 2. 环境与命令

```powershell
# 构建（快速自检）
dotnet build .\QuickFind.csproj -c Release --nologo

# 发布（生成可直接运行的 dist\QuickFind.exe）
dotnet publish .\QuickFind.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist

# 运行
.\dist\QuickFind.exe --show      # 打开主搜索窗
.\dist\QuickFind.exe --settings  # 打开设置页
```

**改完代码必须走完「build → publish → 重启进程 → 截图确认」四步**，不能只 build。
重启前先 `Get-Process QuickFind | Stop-Process -Force`，再 `Start-Process .\dist\QuickFind.exe -ArgumentList '--show'`。

## 3. 目录职责地图

```
QuickFind/
├── App.xaml                  ← 全部 XAML 图形资源：图标 Geometry、画刷、样式、圆角
├── App.xaml.cs               ← 启动、单实例、热键、托盘、索引调度、ShowWindow
├── MainWindow.xaml/.cs       ← 主搜索窗：结果列表（虚拟化）、左侧筛选栏、详情面板
├── SettingsWindow.xaml/.cs   ← 设置页：调色盘、图标风格、命令、索引、动作、网页搜索
├── Controls/HighlightTextBlock.cs   关键词高亮控件
├── Core/                     ← 纯逻辑层，不依赖 Window
│   ├── AppSettings.cs        配置模型 + settings.json 读写 + 拼音首字母
│   ├── IndexDb.cs            SQLite 索引库、UTF-8 紧凑快照、使用频率
│   ├── SearchEngine.cs       字节扫描 + n-gram + 多线程 Top-K
│   ├── Scanner.cs            全盘/增量扫描
│   ├── SearchFilter.cs       类型 / 时间 / 大小筛选条件
│   ├── IconTheme.cs          图标主题调度（四套包）
│   ├── IconTheme.Lucide.cs   Lucide 路径数据
│   ├── IconTheme.Phosphor.cs Phosphor（Iconify）路径数据，regular + bold
│   ├── ThemeService.cs       配色/字号/圆角资源注入
│   ├── PaletteCatalog.cs     调色盘配色目录
│   ├── CommandRouter.cs      命令前缀、网页搜索、内置命令
│   └── ShellActions.cs       Shell 打开/定位/提权/终端
└── Platform/                 ← Windows 平台集成，需要 Win32 / 注册表 / 钩子
    ├── HotkeyManager.cs      全局热键 + 双击 Ctrl
    ├── DialogSearchWindow.*  文件对话框搜索条
    ├── ExplorerContextMenu.cs / ExplorerInlineSearchService.cs  资源管理器集成
    ├── TrayService.cs / TrayMenuWindow.*   托盘
    └── MemoryTrimmer.cs      空闲内存回收
```

## 4. 关键约定（改错会出问题）

1. **图标一律走 IconTheme，不许硬编码 Geometry。**
   - 键名统一为 `IconXxx` / `QueryIconXxxGeometry`。
   - 四套包（原生 / Heroicons / Lucide / Phosphor）都要补同一个键；新增后还要加进 `SettingsWindow.xaml.cs` 里"全部图标"的数组，否则设置页预览缺项。
   - 原生包的数据写在 `App.xaml`（GeometryGroup/Geometry 资源）；Heroicons 和 Lucide 在 `IconTheme.cs`，Phosphor 在 `IconTheme.Phosphor.cs`。
   - 原生包缺键时 `IconTheme.Resolve` 返回 null，界面会空白——所以要么补 `App.xaml`，要么在代码里用 `Resolve` 兜底。

2. **配色只有调色盘一个入口。**
   - 设置页「外观」里旧的「主题」卡片（深色/浅色/Win11/午夜/暖沙/跟随系统）已移除，不要加回来；明暗切换放在调色盘的「快速切换」里。

3. **筛选栏是固定宽度的小面板。**
   - 展开 128px、收起 34px；类型 / 时间 / 大小三组的选项都是「图标 + 文字」，图标由代码注入（`UpdateFilterKindIcons`），不要直接绑 DynamicResource（原生包可能缺键）。
   - 新增筛选项时，同步在 `SearchFilter.cs` 加条件，并在筛选栏 `Tag` 上保持一致（如 `time:week`、`size:large`）。

4. **列表必须保留虚拟化。**
   - 不能为了"更顺滑"去掉 `VirtualizingStackPanel`；性能问题优先看索引与查询，不要动列表的实现方式。

5. **新增缓存必须有回收。**
   - 索引常驻内存约 71.8 万项 / 约 187 MB 量级，空闲时由 `MemoryTrimmer` 回收。新增任何常驻字典/数组，都要配套释放逻辑。

6. **不改用户数据。**
   - `%LOCALAPPDATA%\QuickFind\settings.json`、`index.db`、`diag.log` 是用户真实数据；测试可以临时改，但要恢复。

## 5. 常见改动怎么做

| 需求 | 改哪里 |
| --- | --- |
| 加一套新图标包 | `IconTheme.cs` 加常量与 Packs 项 → 新建 `IconTheme.Xxx.cs` 放路径 → `AppSettings.cs` 合法值 → `SettingsWindow.xaml` 加单选 → `SettingsWindow.xaml.cs` 的 `PickedIconPack()` |
| 给某个界面元素加图标 | `MainWindow.xaml` / `SettingsWindow.xaml` 放 `<Path>`，`Fill` 绑 `Foreground`，`Data` 用 `{DynamicResource IconXxx}` 或代码 `Resolve` |
| 新增一个筛选维度 | `SearchFilter.cs` + `MainWindow.xaml` 筛选栏 + `SearchEngine.cs` 过滤 |
| 新增一个内置命令 | `CommandRouter.cs`，再到 `Core/CommandIconCatalog.cs` 配图标 |
| 改配色 | `PaletteCatalog.cs` 新增配色项，`ThemeService.cs` 注入资源键 |
| 改设置项 | `AppSettings.cs` 加字段 + `SettingsWindow.xaml/.cs` 加控件与保存逻辑 |

## 6. 调试与验证

- 日志：`%LOCALAPPDATA%\QuickFind\diag.log`（启动阶段异常、ShowWindow 调用栈等）。
- 自检：`QuickFind.exe --selftest`；性能基准：`QuickFind.exe --bench`。
- UI 验证：主窗口是透明无边框窗口，`MainWindowHandle` 常为 0，截图请用全屏截图再裁剪；设置窗可按 ProcessId 找顶层窗口。

## 7. 发布与分发

- 产物：`dist\QuickFind.exe`（单文件，约 2.4 MB），依赖系统已安装的 .NET 11 桌面运行时。
- `install.ps1` 提供快捷安装脚本。
- `bin/`、`obj/`、`dist/` 已在 `.gitignore` 中排除，仓库只保留源码与文档。

---

更新这份文档的时机：改了图标体系、配色入口、筛选栏结构、发布方式时，请同步修改对应条目。

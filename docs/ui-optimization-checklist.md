# QuickFind UI 优化清单

> 维护规则：每完成一次 UI 改动，按“已优化 / 未优化 / 已验证 / 暂不做”四栏追加记录。
>
> 状态：✅ 已完成　🟡 部分完成　⬜ 待优化　⏸ 暂不做
>
> 最近更新：2026-12-05

## 页面级现状

| 界面 | 当前状态 | 主要剩余项 |
|---|---|---|
| 主搜索窗 | 已完成多轮精修（布局 + 头部 + 筛选滑块 + 语法提示卡） | 预览底部操作栏空白、预览收起入口、最近使用标题 |
| 设置窗 | 外观页新增「命令标签」显示方式 | 侧栏 3px 竖条、低对比小字、关闭按钮色彩 |
| 文件对话框浮层 | 选中行样式已同步 | 原生长 ToolTip、10px 路径与提示字 |
| 托盘菜单 | 本轮未改 | `OnDeactivated` 崩溃、头部小字对比度 |
| 搜索范围弹窗 | 本轮未改 | 容量文字对比度、选中盘符的明确勾选 |
| 帮助页 | 已发布 | 截图与快捷键位置需要随 UI 更新 |

## 2026-12-05 主窗布局精修

### 已优化

- [x] 底部快捷键归组：「双击 Ctrl 唤起」从状态文字和「清空最近记录」之间移到右侧键帽组。
- [x] 大小筛选改为真正的 2×2 等宽胶囊，选中态铺满整格，不再像散落文字。
- [x] 压缩筛选栏垂直节奏，600 DIP 高度下四个大小选项完整可见。
- [x] 结果行选中态移除左侧 3px 光条，改为整行浅蓝底 + 1px 淡描边，保留选中识别度。
- [x] 结果元数据列从 112 DIP 收到 100 DIP，路径获得更多横向空间；大小/日期改为 10.5px + 等宽数字。
- [x] 主窗小字对比度提升：筛选标签、日期、预览字段等从约 3.1–3.4:1 提升到 4.6:1 以上。
- [x] 全局结果项样式同步到文件对话框浮层，已用当前版本截图复核。
- [x] 构建 0 警告 0 错误，发布 `dist` 并重启实测搜索结果、最近使用、大小筛选/重置、深色主题。

### 本轮未优化

- [ ] 搜索框原生 ToolTip 仍会遮住结果区域，尚未主题化或移除。
- [ ] 最近使用模式没有列表内标题，只靠底部状态提示。
- [ ] 预览面板没有可见的收起入口，只能用 Alt+P。
- [ ] 筛选栏高度仍不足以再加一整行筛选项，后续扩展需要滚动或折叠策略。
- [ ] 设置窗、托盘菜单、搜索范围弹窗未做本轮精修。
- [ ] 未做 100% DPI、屏幕阅读器、减少动态效果专项验证。

### 本轮明确不做

- 不调整 1000×600 固定窗口尺寸。
- 不恢复结果行左侧竖条。
- 不把类型筛选改成图标矩阵或下拉，保留当前可读性。
- 不为填满设置页留白增加装饰性卡片或统计块。

## 2026-12-05 第 2 轮：搜索头部纵向压缩

### 已优化

- [x] 顶栏高度 76 → 60 DIP，减少搜索框上下的空白。
- [x] 搜索图标左边距 18 → 16 DIP，查询区上下边距 4/6 → 2/2 DIP，关闭按钮右边距 20 → 16 DIP。
- [x] 主体上边距 12 → 8 DIP，蓝色 focus line 到卡片的距离收紧。
- [x] 构建发布并重启，搜索态、最近使用态实测正常。

### 本轮未优化

- [ ] 右侧预览区下方「元数据 → 操作按钮」之间的大块空白未动；当前是底部固定操作栏结构。
- [ ] 结果行高度 58 DIP、底栏 42 DIP 未改，避免一次压缩过多影响可读性。
- [ ] 搜索框原生长 ToolTip、预览收起入口、最近使用标题仍在待办。

### 本轮明确不做

- 不缩小搜索字号 22，也不缩小 36/42 DIP 的按钮点击区域。
- 不改 1000×600 固定窗口尺寸。
- 不为了消除预览留白而塞入无意义内容。

## 2026-12-05 第 3 轮：筛选栏选中滑块

### 已优化

- [x] 类型、时间、大小三组改用共享选中滑块；切换时 190ms `CubicEaseOut` 在旧位置与新位置之间滑动。
- [x] 移除 `RadioButton` 自带的 `IsChecked` 底色，选中文字颜色/字重仍即时切换，避免滑块与选中块叠色。
- [x] 大小 2×2 支持横向 + 纵向移动；类型、时间只做纵向移动。
- [x] 选中项悬停时仍保持滑块底色，不会被 hover 底色盖掉。
- [x] 收起再展开、筛选重置后重新定位，不出现滑块错位。
- [x] 构建 0 警告 0 错误，发布 `dist` 并重启实测类型、时间、大小三组及重置。

### 本轮未优化

- [ ] 未接系统“减少动态效果”，动画暂不支持关闭。
- [ ] 滑块只在同一筛选组内移动；类型/时间/大小各自保留一个滑块，不跨组共享。
- [ ] 筛选选项当前 `Focusable=False`，键盘用户仍不能直接 Tab 到筛选项。

### 本轮明确不做

- 不给滑块加阴影、放大或回弹，保持现有选中态的克制视觉。
- 不为动画改变筛选栏宽度、结果列表宽度或滚动位置。

## 2026-12-05 第 4 轮：内置命令 P0

> 对照 Listary 官方「命令」页：`https://help.listary.com/zh-Hans/options-commands`

### 本轮已完成

- `opt`：命令结果行显示「打开 QuickFind 设置」，回车打开设置窗并收主窗。
- `cmd` / `psh`：命令结果行分别显示「命令提示符」「PowerShell」，回车打开对应终端；优先在当前锁定盘符启动，没有锁定盘符时在用户目录启动。
- 命令结果行从原来只服务网页动作，扩展为 `SearchCommandKind` 的 Web / Settings / CommandPrompt / PowerShell 四类；`IsCommand` 结果行、预览区和右键菜单按命令类型切换按钮文案。
- 网页命令 `g` / `bd` / `zh` / `gh` 回归通过，仍只做 URL 跳转。
- 命令不接收任意 shell 字符串，`cmd` / `psh` 仅用独立工作目录启动固定程序。

### 本轮未优化

- 未做 `..`、`mkdir`、`touch`（需要 Explorer 当前目录输入链路）。
- 未做自定义命令编辑器、`{query}` / `{current_folder}` 参数模板、按命令热键和作用范围。
- 未做 `cmda` / `psha` / `shutdown` / `reboot` / `uninstall` / `connections` / `hosts`。
- Explorer 内仍不能直接键入 `cmd` / `psh`；只能从主窗执行。

### 验证

- `dotnet build -c Release`：0 警告 0 错误。
- `dotnet publish ... -o dist`：成功，重启 PID `265212`，主窗 HWND `2427526`。
- UIA 实测 `opt` 打开设置窗；`cmd` 启动新 cmd 进程 `260432`，`psh` 启动新 PowerShell 进程 `262380`，测试后均已关闭。
- UIA 预览按钮在 `cmd` 下显示「运行命令 / 复制命令」，未再出现「在浏览器打开」。
- 查询 `g test`、`cmd`、`psh`、`opt` 的状态栏均命中预期。

## 2026-12-05 第 5 轮：内置命令 P0.5

### 本轮已完成

- `cmda` / `psha`：管理员命令提示符 / 管理员 PowerShell；结果行明确标注「会弹出 UAC」，取消授权时状态栏提示「管理员命令已取消」。
- `connections`：打开系统「网络连接」；`uninstall`：打开「程序和功能」；两者使用固定 `control.exe` 参数，不接收用户输入。
- `hosts`：以管理员 Notepad 打开系统 hosts 文件；结果行标注「管理员编辑 · 保存后生效」。
- 命令模式的工作目录只对 `cmd` / `cmda` / `psh` / `psha` 计算；设置页和系统入口不再携带无关工作目录。
- 命令结果行、预览按钮、右键菜单继续共用同一套命令动作；所有新命令都能从主窗直接 Enter 执行。

### 本轮未优化

- 仍未做 `..`、`mkdir`、`touch`：需要 Explorer 当前目录输入链路。
- 仍未做 `shutdown` / `reboot`：涉及系统关机/重启，必须先设计二次确认和误触保护，不能直接回车执行。
- 自定义命令编辑器、`{query}` / `{current_folder}` 参数模板、按命令热键和作用范围仍未开始。

### 验证

- `dotnet build -c Release`：0 警告 0 错误。
- `dotnet publish ... -o dist`：成功，重启 PID `267888`，主窗 HWND `3214050`。
- UIA 逐项检查 `cmda`、`psha`、`connections`、`uninstall`、`hosts`：结果标题、说明和状态栏均命中预期。
- 实测 `connections` 打开「网络连接」窗口，`uninstall` 打开「程序和功能」窗口，测试后均已关闭。
- `cmda` / `psha` / `hosts` 涉及 UAC，本轮只验证结果行与执行入口，没有自动点击 UAC，避免在无人值守时弹授权框。

## 2026-12-05 第 6 轮：Explorer 目录命令 P0.6

### 本轮已完成

- 主窗会通过 900ms 前台轮询记录资源管理器当前文件夹；从资源管理器唤起（含 `--show` 和全局热键）时再主动刷新一次，TTL 15 分钟。
- `..`：打开当前文件夹的上一级；盘符根目录会提示“当前已经在盘符根目录”。
- `mkdir`：在当前文件夹新建单层子文件夹；成功后重新索引并在 Explorer 中打开新文件夹。
- `touch`：在当前文件夹新建空文件；文件已存在时只更新最后写入时间。
- 名称校验：拒绝空名称、`.` / `..`、路径分隔符、非法字符、绝对路径、以空格或点结尾，以及逃逸当前文件夹的路径；`mkdir ..\hack` 已验证被拦截。
- 没有 Explorer 当前文件夹时，三条命令只显示用法/缺少上下文，不会猜一个盘符根目录去执行。

### 本轮未优化

- 仍不能在资源管理器窗口内直接键入 `..` / `mkdir` / `touch`；当前是“从 Explorer 唤起 QuickFind 后执行”。
- `shutdown` / `reboot` 仍未做，必须先设计二次确认和误触保护。
- 自定义命令编辑器、`{query}` / `{current_folder}` 参数模板、按命令热键和作用范围仍未开始。

### 验证

- `dotnet build -c Release`：0 警告 0 错误。
- `dotnet publish ... -o dist`：成功，重启 PID `266132`，主窗 HWND `332266`。
- 在 `C:\Users\zitia\AppData\Local\Temp\qf-cmd-test` 实测：`mkdir demo` 创建文件夹并打开；`touch note.txt` 在 `demo` 内创建 0 字节文件；`..` 从 `demo` 回到 `qf-cmd-test`。
- 负向测试 `mkdir ..\hack`：状态栏返回“名称不能包含路径分隔符或非法字符”，目录未创建。
- 测试窗口和临时目录已关闭/删除；主窗查询已清空。

## 2026-12-05 第 7 轮：搜索语法提示卡

### 本轮已完成

- 移除搜索框的原生 ToolTip 长文本，改成自定义圆角卡片：标题、说明、投影、分组标题和胶囊式前缀。
- 内容拆成「过滤前缀 / 网页搜索 / 内置命令 / 目录命令」四组，两列排布；命令键用强调色，说明用次级文字。
- 保留悬停触发：初始延迟 350ms，展示时长 60s；窗口主题切换时继续走 `DynamicResource`。
- 补齐 `..`、`mkdir`、`touch` 的文案，并明确标注“目录命令仅在从资源管理器唤起时可用”。
- ToolTip 改成底部定位，避免原生提示条贴着鼠标遮挡输入位置。

### 本轮未优化

- 卡片仍是悬停触发，没有点击固定、F1 打开或关闭按钮。
- 文件对话框范围提示的原生 ToolTip 还未同步主题化。
- 卡片在浅色主题下的投影较克制，若需要更强层级可以单独调阴影。

### 验证

- `dotnet build -c Release`：0 警告 0 错误。
- `dotnet publish ... -o dist`：成功，重启 PID `264104`，主窗 HWND `201340`。
- 鼠标悬停搜索框 2 秒截图，四组内容完整显示，无原生方框 ToolTip。
- 截图：`docs/search-help-card.png`。
- 后续按反馈保留提示卡内容，仅移除标题头，搜索框悬停仍显示分组语法。

## 2026-12-05 第 8 轮：双栏提示卡与搜索框命令标签

### 本轮已完成

- 提示卡按参考图改成无标题头双栏版：左列「过滤前缀 / 网页搜索」，右列「内置命令 / 目录命令」，分组标题带 4×16 蓝色竖条，条目为白底细描边大圆角胶囊。
- 提示卡宽度 760 DIP，保留原位置、悬停/移出时序、点击填入和输入即隐藏；四组命令全部保留，未改提示卡之外的界面。
- 搜索框内命令改为彩色标签覆盖层 `QueryToken`：`folder:` 等过滤前缀、`g` 等网页命令、`opt` 等内置命令、`..` 等目录命令命中时显示标签，不再显示普通文字。
- 四类标签用不同颜色：过滤浅蓝、网页浅青、命令浅橙、目录浅紫；颜色同时加入 `App.xaml` 与 `ThemeService.BasePalette`，跟随主题刷新。
- 标签只覆盖命令 token；继续输入关键词时关键词保持正常文字。光标进入 token 或选中 token 时自动隐藏标签，露出原始文字便于编辑。
- 短 token（如 `g`、`..`）保留最小可读宽度，不把胶囊压成一条线；标签右缘对齐 token 末尾，真实光标保持可见。

### 本轮未优化

- 标签只做了浅色主题截图，午夜 / 暖沙 / Win11 变体的对比度尚未逐屏复核。
- 提示卡在测试环境中因 QuickFind 失焦隐藏，合成点击没有稳定落到胶囊上；`HelpChip_Click` 代码未改，真实鼠标点击仍待人工确认。
- 网页/命令/目录三类标签只抽测了代表命令，未覆盖全部 22 个 token。

### 验证

- `dotnet build -c Release`：0 警告 0 错误；`dotnet publish ... -o dist`：成功。
- 发布后重启实测：`folder:` 浅蓝、`g` 浅青、`cmd` 浅橙、`mkdir` 浅紫；`folder: 测试` 只给 `folder:` 加标签，关键词保持正常。
- 光标按 Home 进入 token 后标签隐藏并显示原始 `folder:` 文本。
- 截图：`docs/search-help-card.png`、`docs/query-token-colors.png`。

## 2026-12-05 对照《QuickFind 体验优化清单（测试工程师视角）》

> 对照飞书原文与当前 `dist` / 源码；原文链接：`https://my.feishu.cn/docx/BSszdqTHJox5hwxYGIpcMil0nwb`

| 文档项 | 状态 | 当前实现 / 剩余 |
|---|---|---|
| 首启引导卡 | ✅ | `WelcomeOverlay` + `WelcomeSeen`；首启显示主窗和引导卡。 |
| 全拼搜索 | ✅ | `pyfull` 字段 + 启动补全；实测 `chengji` 返回 15 条。 |
| 恢复默认 + 空目录拦截 | ✅ | 设置页有“恢复默认”；保存和重建都拦截空目录。 |
| 索引路径去重瘦身 | 🟡 | v3 目录表已上线，`index.db` 178 MB；但 `index.db.v2bak` 552.8 MB 仍留在数据目录。 |
| 常驻内存 | ⬜ | 重启后 629–642 MB、46 线程，高于原文 238 MB；需要单独做内存专项。 |
| 时间显示补年份 | ✅ | 非当年显示 `yyyy-MM-dd`；实测 `2019-12-07`。 |
| 图片 / PDF / Office 缩略图 | 🟡 | 仅图片有 620px 缩略图；PDF、Office、视频仍只显示类型图标。 |
| 搜索历史召回 | ✅ | 空查询按 ↑↓ 召回，空结果页有历史 chips；保留 8 条（原文写 10 条）。 |
| 空结果页动作按钮 | 🟡 | “检查索引范围 / 搜索全部盘符 / 按首字母重搜”已有；但“检查索引范围”只打开设置默认的“外观”页，未定位到索引页。 |
| 多选与批量操作 | ✅ | `SelectionMode="Extended"`，支持批量打开、复制路径、剪切、复制文件、删除到回收站。 |

### 对照结论

- 原文九项中，六项完整落地，三项部分落地，没有完全没动的项。
- 真正还需要补的只有：内存专项、PDF/Office/视频缩略图、空结果页直达索引页。
- 低风险清理项：确认后可删除 552.8 MB 的 `index.db.v2bak`。
- 小幅偏差：搜索历史保留 8 条，不是原文的 10 条。

## 下一轮优先级

### P0 — 稳定性与回归

- [ ] `Platform/TrayMenuWindow.xaml.cs` 的 `OnDeactivated` 在窗口关闭期间可能抛 `InvalidOperationException`，优先修复。
- [ ] 继续回归文件对话框浮层：关闭文件选择器、切换另一个文件对话框、按 Esc 隐藏三条路径。

### P1 — 视觉一致性与可读性

- [ ] 设置页左侧导航移除 3px 竖条，改成与主窗一致的整行 tint + 蓝色文字，统一选中态。
- [ ] 设置页 10.5–11px 的 `FaintBrush` 说明文字提升到 `MutedBrush`，避免低于 4.5:1。
- [x] 搜索框原生长 ToolTip 改成主题化、限宽提示，或移到帮助入口。（第 7 轮：改为自定义分组卡片）
- [ ] 文件对话框范围提示的原生 ToolTip 同步主题化。
- [ ] 搜索范围弹窗的 10px 容量文字提升对比度；选中盘符增加明确勾选或更强高亮。
- [ ] 托盘菜单头部「快寻」、运行状态小字提升对比度；退出图标与菜单图标统一线重。

### P2 — 体验增强

- [ ] 预览面板增加可见的收起/展开按钮，保留 Alt+P。
- [ ] 处理预览区「元数据 → 操作按钮」之间的大块空白：可改为内容驱动，或补可预览内容。
- [ ] 最近使用模式增加列表内小标题或计数，减少对底部状态的依赖。
- [ ] 筛选栏高度不足时提供滚动，或把「大小」收进“更多筛选”。
- [ ] 键盘焦点环、Tab 顺序、UI Automation 名称补齐。
- [ ] 结果排序（名称/时间/大小）先做产品确认，再决定是否加入。

### P3 — 验证与文档

- [ ] 100% / 150% / 200% DPI 三档截图复核。
- [ ] 浅色 / 深色 / 午夜 / 暖沙四主题截图复核。
- [ ] 更新 `docs/help.html` 与 README 中的截图和快捷键说明。
- [x] 将本清单加入 README 的开发文档入口。

## 当前验证记录

| 项目 | 结果 |
|---|---|
| `dotnet build -c Release` | 0 警告 0 错误 |
| `dotnet publish ... -o dist` | 成功 |
| 搜索结果态 | 通过 |
| 最近使用态 | 通过 |
| 大小筛选 / 重置 | 通过（1M–1G 67 条） |
| 深色主题 | 通过 |
| 文件对话框浮层 | 通过（选中样式已同步） |
| 顶栏 76 → 60 DIP | 通过（搜索态 / 最近使用态） |
| 筛选栏选中滑块 | 通过（类型 / 时间 / 大小 / 重置 / 收起展开 / 选中悬停） |
| 内置命令 opt / cmd / cmda / psh / psha / connections / uninstall / hosts / .. / mkdir / touch | 通过（设置、终端、系统入口、Explorer 目录命令；管理员路径已验收结果行） |
| 搜索框 ToolTip | 通过（自定义分组卡片，悬停显示） |
| 命令标签显示方式 | 通过（中文 / 英文 / 图标三种模式，设置保存后即时刷新） |
| 设置页当前版本截图 | 未重拍（本轮未改设置页） |

## 相关截图

- `docs/layout-compact-search.png`：当前主窗搜索结果态（头部压缩后）
- `docs/layout-compact-recent.png`：当前主窗最近使用态（头部压缩后）
- `docs/filter-slide-initial.png`：筛选栏滑块初始态
- `docs/filter-slide-folder.png`：类型切到“文件夹”
- `docs/filter-slide-multi.png`：时间切到“最近 7 天”、大小切到“<1M”
- `docs/filter-slide-hover.png`：鼠标悬停选中项时滑块仍保持
- `docs/filter-slide-reset.png`：筛选重置后的滑块位置
- `docs/filter-slide-expanded.png`：筛选栏收起再展开后的滑块位置
- `docs/command-builtins-opt.png`：`opt` 内置命令结果行
- `docs/command-builtins-cmd.png`：`cmd` 内置命令结果行
- `docs/command-builtins-admin.png`：`cmda` 管理员命令结果行
- `docs/command-builtins-explorer.png`：从 Explorer 唤起的 `mkdir` 命令结果行
- `docs/search-help-card.png`：搜索框自定义语法提示卡（当前双栏胶囊版）
- `docs/query-token-colors.png`：搜索框四类命令标签配色（过滤 / 网页 / 命令 / 目录）
- `docs/layout-refine-search-2.png`：上一轮搜索结果态
- `docs/layout-refine-recent.png`：上一轮最近使用态
- `docs/layout-refine-size-filter.png`：大小筛选选中态
- `docs/layout-refine-dark.png`：深色主题
- `docs/layout-refine-dialog-current.png`：文件对话框浮层当前选中样式

## 2026-12-05 第 9 轮：命令标签显示方式设置

### 已优化

- [x] 设置窗「外观」页新增「命令标签」卡片，位于主题卡片下方，沿用现有设置卡片样式。
- [x] 提供一组互斥显示方式：`只显示中文` / `英文` / `图标标签`；说明文字为「控制搜索框内命令标签的文字形式，保存后生效。」
- [x] `AppSettings.QueryTokenDisplay` 持久化 `chinese | english | icon`，默认 `chinese`；加载时规范化非法值。
- [x] 保存设置后主窗立即调用 `UpdateQueryToken()` 刷新当前标签，无需重启。
- [x] 中文模式使用现有中文映射（如 `folder:`→文件夹、`g`→谷歌、`cmd`→命令、`mkdir`→新建目录）。
- [x] 英文模式恢复显示原始命令 token，隐藏类型图标。
- [x] 图标标签模式改为**纯图标**：不显示中文/英文文字，类型图标居中放大显示。
- [x] 图标改用 [Bootstrap Icons](https://icons.bootcss.com/)：`funnel`（过滤）、`globe2`（网页）、`terminal`（命令）、`folder2-open`（目录），原始 SVG 放在 `Assets/Icons/`。
- [x] 标签左缘固定在命令 token 起点，不再随标签宽度左右移动；标签高度 30 DIP，图标 20 DIP 居中。
- [x] 标签宽度至少覆盖整段命令 token；中文标签较短时也铺满 token，避免残留原始文字。
- [x] 短命令带后续关键词时隐藏扩展标签，保留原始命令与关键词完整可读。

### 验证

- [x] `dotnet build -c Release`：0 警告 0 错误。
- [x] `dotnet publish -c Release -r win-x64 --self-contained false -o dist`：成功，发布前关闭占用中的 `dist\QuickFind.exe`。
- [x] 设置窗实测：三个选项可切换，保存后 `settings.json` 分别为 `"chinese"`、`"english"`、`"icon"`。
- [x] 中文模式实测：`folder:` 显示「文件夹」；标签铺满命令 token，文字居中。
- [x] 英文模式实测：`folder:` 显示原始 `folder:` 浅蓝标签。
- [x] 图标模式实测：`g` 显示地球、`folder:` 显示漏斗、`cmd` 显示终端、`mkdir` 显示文件夹，均为纯图标居中。
- [x] `g 你好` 实测：隐藏扩展标签，显示原始 `g` 与关键词，不遮挡关键词。

### 相关截图

- `docs/query-token-settings.png`：设置窗「命令标签」卡片（图标标签选中）。
- `docs/query-token-icons.png`：Bootstrap Icons 四类纯图标标签一览。
- `docs/query-token-modes.png`：英文 / 中文 / 图标三种显示方式对照。
- `docs/query-token-english.png`：英文模式 `folder:`。
- `docs/query-token-chinese.png`：中文模式 `folder:` →「文件夹」。
- `docs/query-token-icon.png`：图标模式 `g` → 地球图标。

## 2026-12-05 第 10 轮：每命令独立图标与胶囊内取消

### 已优化

- [x] 新增 `Core/CommandIconCatalog.cs`，从 [Bootstrap Icons](https://icons.bootcss.com/) 内嵌 22 个命令的 SVG path，按 token 返回 `GeometryGroup`；每个命令不再共用「过滤 / 网页 / 命令 / 目录」四类图标。
- [x] 过滤前缀：`folder:`→`folder2`、`file:`→`file-earmark`、`doc:`→`file-earmark-text`、`pic:`→`image`、`video:`→`camera-video`、`audio:`→`music-note-beamed`、`app:`→`grid-3x3-gap`。
- [x] 网页搜索：`g`→`search`、`bd`→`compass`、`zh`→`chat-square-text`、`gh`→`github`。
- [x] 内置命令：`opt`→`gear`、`cmd`→`terminal`、`cmda`→`shield-check`、`psh`→`window-stack`、`psha`→`shield-lock`、`connections`→`wifi`、`uninstall`→`trash3`、`hosts`→`file-earmark-code`。
- [x] 目录命令：`..`→`arrow-up-square`、`mkdir`→`folder-plus`、`touch`→`file-earmark-plus`。
- [x] 提示卡不再复制 22 份 XAML 胶囊：`SearchHelpCard_Loaded` 调用 `DecorateHelpChips()`，遍历模板里的 `HelpChip` Border，运行时在前面插入 13px `Viewbox + Path` 图标；颜色跟随 `AccentTextBrush`，22 个胶囊都有各自图标。
- [x] 中文模式同步把 `g` 文案改为 `Bing`、`gh` 改为 `GitHub`，与提示卡保持一致。
- [x] 取消按钮改为**胶囊内展开**：鼠标停在命令胶囊上时，胶囊宽度向右增加 26 DIP，叉从胶囊右端内部滑出；移开后胶囊缩回原宽度，叉淡出，不再使用外置圆形按钮。
- [x] 叉的点击区域为 20×20 DIP，位于展开后的胶囊右端；点击删除当前命令 token 及其后的空白，保留后续关键词（如 `folder: 测试` → `测试`）。
- [x] 修复提示卡自然悬停不稳定：增加窗口级 `PreviewMouseMove` 与指针位置校验，提示卡在指针位于搜索框时显示、移出搜索框和提示卡后收起；不再强制 `Visible`。

### 验证

- [x] `dotnet build -c Release`：0 警告 0 错误。
- [x] `dotnet publish -c Release -r win-x64 --self-contained false -o dist`：成功。
- [x] 实际运行截图：`folder:` 默认只显示文件夹图标的胶囊；悬停后胶囊右伸，叉出现在胶囊内部；移开恢复原宽度。
- [x] 实际点击：`folder:` 单独标签点击叉后清空；`folder: 测试` 点击叉后保留 `测试`。
- [x] 提示卡实际悬停可见，22 个命令图标互不相同；临时调试日志和强制显示已清理，`SearchHelpCard` 初始 `Visibility="Collapsed"`。

### 相关截图

- `docs/query-token-close.png`：悬停前 / 悬停后胶囊右伸与叉在内部对照。
- `docs/search-help-card.png`：提示卡 22 个命令的独立图标（当前版）。

## 2026-12-05 第 11 轮：半圆胶囊与 Bootstrap 关闭叉

### 已优化

- [x] `QueryToken` 圆角由 `9` 改为 `16`（高度 32），左右两端改成完整半圆；展开后的右端仍保持半圆。
- [x] 命令图标保持不变，仍来自 `https://icons.bootcss.com/` 的 22 个独立命令图标。
- [x] 胶囊内的关闭叉改用 Bootstrap Icons `x-lg`，新增 `App.xaml` 资源 `IconQueryTokenClose`，路径与官网一致：
  `M2.146 2.854a.5.5 0 1 1 .708-.708L8 7.293l5.146-5.147a.5.5 0 0 1 .708.708L8.707 8l5.147 5.146a.5.5 0 0 1-.708.708L8 8.707l-5.146 5.147a.5.5 0 0 1-.708-.708L7.293 8 2.146 2.854Z`
- [x] 去掉关闭叉自身悬停时的圆形底色，叉只作为胶囊内部的一个图标出现，避免看起来又变成“外置圆按钮”。

### 验证

- [x] `dotnet build -c Release`：0 警告 0 错误。
- [x] `dotnet publish -c Release -r win-x64 --self-contained false -o dist`：成功。
- [x] 实际运行截图：`folder:` 默认是两端半圆的胶囊；悬停后胶囊向右伸，Bootstrap `x-lg` 在胶囊内部显示；移开缩回。
- [x] 实际点击：`folder: 测试` 点击叉后保留 `测试`。

### 相关截图

- `docs/query-token-close.png`：半圆胶囊 / 右伸后 Bootstrap `x-lg` 对照。

## 2026-12-06 第 12 轮：命令标签改成独立块，不再覆盖关键词

### 已优化

- [x] 识别到命令前缀后，把 token 从输入框文本中摘出，存为只读的 `_activeQueryToken`；输入框只保留后面的关键词。
- [x] 命令胶囊固定在关键词左侧，输入框通过动态 `Padding.Left = 胶囊宽度 + 8` 为它让位；关键词不再被胶囊覆盖，而是整体排在标签之后。
- [x] 悬停时胶囊宽度向右增加 34 DIP，同时用 `ThicknessAnimation` 把关键词的左边距动画到 `展开宽度 + 8`，文字跟着胶囊一起右移，不会重叠。
- [x] 命令图标固定在基础胶囊中心不移动；关闭叉放在展开后的镜像位置（`baseWidth/2 + 34 - closeWidth/2`），与命令图标关于展开后的胶囊中心对称。
- [x] 点击标签只能把焦点交还给关键词，不能编辑命令 token；关闭只走胶囊内的 Bootstrap `x-lg` 叉。
- [x] 关闭标签只移除标签，保留关键词并让文本整体左移复位；命令识别、搜索词拼接通过 `EffectiveQueryText()` 统一为 `命令 + 空格 + 关键词`。
- [x] 支持中文输入法常见的全角冒号：`folder：测试` 也能识别为 `folder:` + `测试`。
- [x] 修复悬停不稳定的问题：`UpdateQueryToken()` 保留展开状态，只在真正离开胶囊时收起；关闭叉淡出后强制 `Collapsed`，避免透明按钮拦截鼠标。
- [x] 关闭叉使用 Bootstrap Icons `x-lg`（已按官网 SVG 复核路径）；关闭叉放进胶囊内部，只保留一条 180ms 胶囊宽度伸出动画，叉随圆角展开被自然露出来，不再有第二段淡入/弹跳。
- [x] 修复关闭叉闪烁：标签已展开时不再重复启动动画；文字变化只更新宽度基准，不重置胶囊宽度和关闭叉显隐。

### 验证

- [x] `dotnet build -c Release`：0 警告 0 错误。
- [x] `dotnet publish -c Release -r win-x64 --self-contained false -o dist`：成功。
- [x] 实际运行：`folder: 测试` 默认胶囊在左、关键词完整显示；悬停 2.5 秒关闭叉仍可见，移开后胶囊缩回、叉消失。
- [x] 实际鼠标点击关闭叉：输入框保留 `测试`，胶囊消失，关键词左移复位；UIA 可稳定找到「取消命令标签」按钮。
- [x] 动画实测：悬停后胶囊从 48 伸到 82 DIP，关闭叉贴着右侧圆角一起被露出来；连续改关键词 15 次，胶囊保持展开、叉不闪烁；点击叉后关键词保留。
- [x] 实际粘贴输入 `folder:` → `测试`：标签独立成块，搜索按 `folder: 测试` 执行。

### 相关截图

- `docs/query-token-close.png`：默认独立块与悬停右伸、关闭叉出现的新对照图。



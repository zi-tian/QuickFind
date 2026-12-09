# 下载与运行

`release\QuickFind.exe` 是可直接运行的发布版（单文件，约 3 MB）。

## 运行条件

- Windows 10 / 11，x64
- 需要安装 **.NET 11 桌面运行时**（Desktop Runtime x64）：<https://dotnet.microsoft.com/download/dotnet>

缺运行时会提示找不到 `Microsoft.WindowsDesktop.App`。

## 直接下载

- 单文件：<https://github.com/zi-tian/QuickFind/raw/main/release/QuickFind.exe>
- 整个仓库（含源码）：仓库页右上角 `Code` → `Download ZIP`

## 第一次使用

1. 双击 `QuickFind.exe` 启动，托盘出现图标。
2. 默认热键：双击 `Ctrl` 唤起搜索窗。
3. 首次会后台建立全盘索引（3 块盘约 1–2 分钟），期间可以正常使用。
4. 需要开机自启，执行仓库里的 `install.ps1`，或在设置页「常规」里打开「开机自启」。

## 数据位置

- 索引：`%LOCALAPPDATA%\QuickFind\index.db`
- 配置：`%LOCALAPPDATA%\QuickFind\settings.json`
- 日志：`%LOCALAPPDATA%\QuickFind\diag.log`

删除 `index.db` 后重启即可重建索引。

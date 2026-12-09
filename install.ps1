# 将 QuickFind 安装到当前用户目录并启动
$source = Join-Path $PSScriptRoot 'dist\QuickFind.exe'
if (-not (Test-Path $source)) {
    Write-Host "未找到 $source，请先执行 dotnet publish 生成 dist\QuickFind.exe" -ForegroundColor Red
    exit 1
}

$dest = Join-Path $env:LOCALAPPDATA 'Programs\QuickFind'
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item $source (Join-Path $dest 'QuickFind.exe') -Force

# 结束旧实例
Get-Process QuickFind -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

Start-Process (Join-Path $dest 'QuickFind.exe')
Write-Host "已安装到 $dest" -ForegroundColor Green
Write-Host "按 双击 Ctrl 呼出搜索窗；托盘图标可设置开机启动、重建索引。" -ForegroundColor Green

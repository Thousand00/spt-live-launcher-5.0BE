<#
    install.ps1 — 把 SPT Live Launcher 安装到指定的 SPT 5.0 BE 目录

    只写一个自包含目录：<SPT目录>\SPT.LiveLauncher\
    不碰游戏根目录、不碰 SPT_Runtime\SPT_Data、不动任何客户端插件。

    用法：
        powershell -ExecutionPolicy Bypass -File scripts\install.ps1
        powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -GamePath "D:\EFT-5.0 BE"

    卸载：scripts\uninstall.ps1
#>
[CmdletBinding()]
param(
    [string]$GamePath,
    [string]$Source = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $Source) { $Source = Join-Path $root "install\SPT.LiveLauncher-win-x64" }

# ---------------------------------------------------------------- 定位 SPT 目录
function Test-SptDir([string]$p) {
    if (-not $p) { return $false }
    return (Test-Path (Join-Path $p "SPT_Runtime\SPT.Server.exe"))
}

if (-not $GamePath) {
    # 从当前工作区推：脚本在 <work>\scripts，工作区里没有游戏，所以按常见位置探测
    $candidates = @()
    if ($env:SPT_DIR) { $candidates += $env:SPT_DIR }
    $candidates += (Get-ChildItem "D:\", "C:\", "E:\" -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "*5.0*" -or $_.Name -like "*EFT*" }).FullName
    foreach ($c in $candidates) {
        if (Test-SptDir $c) { $GamePath = $c; break }
    }
}

if (-not $GamePath -or -not (Test-SptDir $GamePath)) {
    throw "没有找到 SPT 5.0 BE 目录（需要包含 SPT_Runtime\SPT.Server.exe）。请用 -GamePath 指定，例如 -GamePath 'D:\EFT-5.0 BE'"
}

$target = Join-Path $GamePath "SPT.LiveLauncher"
Write-Host "游戏目录 : $GamePath" -ForegroundColor Cyan
Write-Host "安装目标 : $target" -ForegroundColor Cyan

if (-not (Test-Path $Source)) {
    throw "找不到发布产物 $Source，请先运行 scripts\build.ps1"
}

# ---------------------------------------------------------------- 安全检查
$exe = Join-Path $target "SPT.LiveLauncher.exe"
if (Test-Path $exe) {
    $running = Get-Process SPT.LiveLauncher -ErrorAction SilentlyContinue
    if ($running) { throw "启动器正在运行，请先关闭再安装。" }
}

# ---------------------------------------------------------------- 安装
Write-Host "== 复制文件 ==" -ForegroundColor Cyan
if (-not (Test-Path $target)) { New-Item -ItemType Directory -Path $target | Out-Null }
Copy-Item (Join-Path $Source "*") $target -Recurse -Force

# 首次安装时生成一份默认配置，指向同目录的 SPT_Runtime
$cfg = Join-Path $target "SptLiveLauncher.json"
if (-not (Test-Path $cfg)) {
    $serverRel = "..\SPT_Runtime\SPT.Server.exe"
    $json = [ordered]@{
        ServerAddress         = "127.0.0.1:6969"
        ServerExe             = $serverRel
        GamePath              = $GamePath
        StopServerOnExit      = $true
        MinimizeOnLaunch      = $true
        LastProfile           = $null
        Language              = $null
        ClientCoreDll         = $null
        SkipLicenseCheck      = $false
        GameStartTimeoutSeconds = 180
    } | ConvertTo-Json -Depth 4
    # 启动器用 System.Text.Json 读，BOM 无影响
    Set-Content -Path $cfg -Value $json -Encoding UTF8
    Write-Host "已生成默认配置：$cfg"
}

# ---------------------------------------------------------------- 桌面快捷方式
$desktop = [Environment]::GetFolderPath("Desktop")
$lnk = Join-Path $desktop "SPT Live Launcher.lnk"
try {
    $ws = New-Object -ComObject WScript.Shell
    $sc = $ws.CreateShortcut($lnk)
    $sc.TargetPath = $exe
    $sc.WorkingDirectory = $target
    $sc.IconLocation = $exe
    $sc.Description = "SPT Live Launcher (5.0 BE)"
    $sc.Save()
    Write-Host "已创建桌面快捷方式：$lnk"
} catch {
    Write-Host "创建快捷方式失败（不影响使用）：$_" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "== 安装完成 ==" -ForegroundColor Green
Write-Host "启动器 : $exe"
Write-Host "配置   : $cfg"
Write-Host "卸载   : powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1 -GamePath '$GamePath'"

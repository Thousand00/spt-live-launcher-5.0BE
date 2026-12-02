<#
    uninstall.ps1 — 卸载 SPT Live Launcher

    只删除安装时创建的一个目录 <SPT目录>\SPT.LiveLauncher\ 和桌面快捷方式。
    不会碰游戏目录里的其它任何东西（SPT_Runtime、BepInEx、SPT_Data 全部原封不动）。

    用法（-GamePath 必填，脚本不扫描硬盘）：
        powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1 -GamePath "<你的游戏目录>"
        powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1 -GamePath "<你的游戏目录>" -KeepConfig
#>
[CmdletBinding()]
param(
    [string]$GamePath,
    [switch]$KeepConfig
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

function Test-SptDir([string]$p) {
    if (-not $p) { return $false }
    return (Test-Path (Join-Path $p "SPT_Runtime\SPT.Server.exe"))
}

if (-not $GamePath -and $env:SPT_DIR) { $GamePath = $env:SPT_DIR }

if (-not $GamePath) {
    throw "请用 -GamePath 指定 SPT 5.0 BE 目录，例如：-GamePath '<你的游戏目录>'"
}

if (-not (Test-SptDir $GamePath)) {
    throw "目录 '$GamePath' 不像 SPT 5.0 BE 安装目录（缺少 SPT_Runtime\SPT.Server.exe）。请确认路径，或用 -GamePath 重新指定。"
}

$target = Join-Path $GamePath "SPT.LiveLauncher"
Write-Host "游戏目录 : $GamePath" -ForegroundColor Cyan
Write-Host "卸载目标 : $target" -ForegroundColor Cyan

if (-not (Test-Path $target)) {
    Write-Host "没有发现已安装的启动器，无需卸载。" -ForegroundColor Yellow
    exit 0
}

$running = Get-Process SPT.LiveLauncher -ErrorAction SilentlyContinue
if ($running) { throw "启动器正在运行，请先关闭再卸载。" }

# 只保留配置就够了的场景
if ($KeepConfig) {
    $keep = Join-Path $env:TEMP "SptLiveLauncher.json.bak"
    Copy-Item (Join-Path $target "SptLiveLauncher.json") $keep -ErrorAction SilentlyContinue
    Write-Host "配置已备份到：$keep"
}

Write-Host "== 删除启动器目录 ==" -ForegroundColor Cyan
Remove-Item $target -Recurse -Force

$desktop = [Environment]::GetFolderPath("Desktop")
$lnk = Join-Path $desktop "SPT Live Launcher.lnk"
if (Test-Path $lnk) { Remove-Item $lnk -Force; Write-Host "已删除桌面快捷方式" }

Write-Host ""
Write-Host "== 卸载完成 ==" -ForegroundColor Green
Write-Host "游戏目录里的 SPT_Runtime / BepInEx / SPT_Data 未做任何改动。"

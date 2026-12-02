<#
    build.ps1 — 编译并打包 SPT Live Launcher (5.0 BE)

    产出：install/SPT.LiveLauncher-win-x64/  （框架依赖发布，需要 .NET 10 桌面运行时）

    用法：
        powershell -ExecutionPolicy Bypass -File scripts\build.ps1
        powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -SelfContained   # 带运行时，约 90MB
#>
[CmdletBinding()]
param(
    [switch]$SelfContained,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "src\SptLiveLauncher\SptLiveLauncher.csproj"
$outDir = Join-Path $root "install\SPT.LiveLauncher-win-x64"

if (-not (Test-Path $proj)) { throw "找不到项目：$proj" }

Write-Host "== 清理旧输出 ==" -ForegroundColor Cyan
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }

$args = @(
    "publish", $proj
    "-c", $Configuration
    "-r", "win-x64"
    "-o", $outDir
    "-p:PublishSingleFile=false"
    "-p:DebugType=none"
    "-p:DebugSymbols=false"
)
if ($SelfContained) {
    $args += @("--self-contained", "true")
} else {
    $args += @("--self-contained", "false")
}

Write-Host "== dotnet $($args -join ' ') ==" -ForegroundColor Cyan
& dotnet @args
if ($LASTEXITCODE -ne 0) { throw "发布失败，退出码 $LASTEXITCODE" }

$exe = Join-Path $outDir "SPT.LiveLauncher.exe"
if (-not (Test-Path $exe)) { throw "发布后没有找到 $exe" }

$size = [math]::Round(((Get-ChildItem $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host ""
Write-Host "== 完成 ==" -ForegroundColor Green
Write-Host "输出目录 : $outDir"
Write-Host "总大小   : $size MB"
Write-Host "自包含   : $SelfContained"
Write-Host ""
Write-Host "下一步：powershell -ExecutionPolicy Bypass -File scripts\install.ps1" -ForegroundColor Yellow

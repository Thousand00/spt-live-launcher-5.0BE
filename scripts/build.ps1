<#
    build.ps1 — 编译并打包 SPT Live Launcher (5.0 BE)

    产出：install/SPT.LiveLauncher-win-x64/SPT.LiveLauncher.exe
          单个 exe，自带 .NET 10 运行时，双击即用，旁边不需要任何 dll。

    用法：
        powershell -ExecutionPolicy Bypass -File scripts\build.ps1
        powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Framework   # 依赖机器上的 .NET 10 运行时，体积小但用户要先装运行时
#>
[CmdletBinding()]
param(
    [switch]$Framework,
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
    "-p:PublishSingleFile=true"
    "-p:IncludeNativeLibrariesForSelfExtract=true"
    "-p:EnableCompressionInSingleFile=true"
    "-p:DebugType=none"
    "-p:DebugSymbols=false"
)
if ($Framework) {
    $args += @("--self-contained", "false")
} else {
    $args += @("--self-contained", "true")
}

Write-Host "== dotnet $($args -join ' ') ==" -ForegroundColor Cyan
& dotnet @args
if ($LASTEXITCODE -ne 0) { throw "发布失败，退出码 $LASTEXITCODE" }

$exe = Join-Path $outDir "SPT.LiveLauncher.exe"
if (-not (Test-Path $exe)) { throw "发布后没有找到 $exe" }

# 单文件发布目录里只应有一个 exe；如果还冒出 dll，说明打包参数没生效
$extra = @(Get-ChildItem $outDir -File | Where-Object { $_.Extension -ne ".exe" })
if ($extra.Count -gt 0) {
    Write-Host "警告：除 exe 外还有 $($extra.Count) 个文件（单文件打包可能没生效）" -ForegroundColor Yellow
    $extra | Select-Object -First 5 Name | ForEach-Object { Write-Host "  $($_.Name)" -ForegroundColor Yellow }
}

$size = [math]::Round(((Get-ChildItem $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host ""
Write-Host "== 完成 ==" -ForegroundColor Green
Write-Host "输出目录 : $outDir"
Write-Host "总大小   : $size MB"
Write-Host "单文件   : $(-not $Framework)（自带运行时）"
Write-Host ""
Write-Host "下一步：powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -GamePath '<游戏目录>'" -ForegroundColor Yellow

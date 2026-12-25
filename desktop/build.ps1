# 构建 DeepSeek Replica 桌面版（Windows）
#   1. pnpm build 产物 dist/ 打成 web.zip 内嵌进 exe
#   2. 用 .NET Framework 自带的 csc 编译 desktop/Program.cs（无需装 .NET SDK）
#   3. 产出 desktop/release/DeepSeekReplica-Desktop-v<版本>-win-x64.zip
param(
    [switch]$SkipWeb
)
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$dist = Join-Path $root 'dist'

if (-not $SkipWeb) {
    Write-Host '>> pnpm build'
    Push-Location $root
    try {
        & cmd.exe /c 'pnpm build'
        if ($LASTEXITCODE -ne 0) { throw 'pnpm build 失败' }
    } finally {
        Pop-Location
    }
}

if (-not (Test-Path (Join-Path $dist 'index.html'))) { throw '缺少 dist/index.html，请先 pnpm build' }

$version = (Get-Content (Join-Path $root 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
$work = Join-Path $here 'build'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work | Out-Null

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$webzip = Join-Path $work 'web.zip'
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $dist, $webzip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host ("web.zip  {0:N0} 字节" -f (Get-Item $webzip).Length)

$versionCode = @"
namespace DeepSeekReplica.Desktop {
    internal static class BuildInfo {
        public const string Version = "$version";
    }
}
"@
$vg = Join-Path $work 'Version.g.cs'
Set-Content -Path $vg -Value $versionCode -Encoding UTF8

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $work 'DeepSeekReplica.exe'
$cscArgs = @(
    '/nologo', '/target:winexe', '/optimize+', '/codepage:65001',
    "/out:$exe",
    '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Drawing.dll',
    "/resource:$webzip,DeepSeekReplica.Web.zip",
    (Join-Path $here 'Program.cs'),
    $vg
)
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw 'csc 编译失败' }
Write-Host ("DeepSeekReplica.exe  {0:N0} 字节" -f (Get-Item $exe).Length)

$outDir = Join-Path $here "release\DeepSeekReplica-Desktop-v$version-win-x64"
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
Copy-Item $exe (Join-Path $outDir 'DeepSeekReplica.exe')
@"
DeepSeek Replica 桌面版 v$version

双击 DeepSeekReplica.exe 启动：本机 127.0.0.1 会起一个只监听回环地址的静态服务，
并让系统默认浏览器（Edge）在它已有的窗口里新开一个标签页打开 http://127.0.0.1:38531/。

· 第一次使用：在页面「设置 → 账号管理」填自己的 DeepSeek API Key。
· 对话历史 / 设置保存在浏览器的本地存储（Edge 默认配置），不在本文件夹。
· 关闭启动器窗口即停止服务。
· 端口默认 38531；被占用时自动顺延；也可以用命令行指定：--port 40000
· 只起服务、不开浏览器：--no-open
· 如果 Windows 弹出“Windows 已保护你的电脑”：右键 exe → 属性 → 勾选“解除锁定” → 确定，
  或双击本文件夹里的 解除锁定.cmd。这是下载文件的 MOTW 标记引起的，与程序本身无关。
· 非官方修改版，基于 GPL-3.0 的 deepseek-app-replica；源码见仓库。
"@ | Set-Content -Path (Join-Path $outDir '使用说明.txt') -Encoding UTF8
@'
@echo off
powershell -NoProfile -ExecutionPolicy Bypass -Command "Unblock-File -LiteralPath '%~dp0DeepSeekReplica.exe'"
echo Unblocked. You can now double-click DeepSeekReplica.exe
pause
'@ | Set-Content -Path (Join-Path $outDir '解除锁定.cmd') -Encoding ASCII

$zipOut = Join-Path $here "release\DeepSeekReplica-Desktop-v$version-win-x64.zip"
if (Test-Path $zipOut) { Remove-Item $zipOut -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $outDir, $zipOut, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host ''
Write-Host '构建完成：'
Write-Host "  $exe"
Write-Host "  $zipOut"
Get-FileHash $exe -Algorithm SHA256 | ForEach-Object { Write-Host ("  exe  SHA256 " + $_.Hash) }
Get-FileHash $zipOut -Algorithm SHA256 | ForEach-Object { Write-Host ("  zip  SHA256 " + $_.Hash) }

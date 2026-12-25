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
并用 Chrome/Edge 的独立配置目录（--app 窗口）打开 http://127.0.0.1:38531/ 运行应用。

· 所有数据都在本文件夹：data\profile 是应用专用的浏览器配置，
  对话历史、附件、API Key、设置都在里面。整个文件夹可以搬走 / 改名 / 换盘，双击照常用。
· 关闭启动器窗口即停止服务。
· 端口默认 38531；被占用时自动顺延（数据按 地址+端口 隔离，建议保持默认端口）。
  也可以用命令行指定：DeepSeekReplica.exe --port 40000
· 不开浏览器、只起服务：DeepSeekReplica.exe --no-open
· 找不到 Chrome/Edge 时会退回系统默认浏览器，此时数据不在本文件夹里。
· 非官方修改版，基于 GPL-3.0 的 deepseek-app-replica；源码见仓库。
"@ | Set-Content -Path (Join-Path $outDir '使用说明.txt') -Encoding UTF8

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

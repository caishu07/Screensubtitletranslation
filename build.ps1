param(
    [switch]$Clean,
    [switch]$Dist
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $root) { $root = Split-Path -Parent $MyInvocation.MyCommand.Path }

$src = Join-Path $root 'src'
$bin = Join-Path $root 'bin'
$vendor = Join-Path $root 'vendor'
$models = Join-Path $root 'models'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'

if (-not (Test-Path $csc)) {
    throw "找不到 csc.exe：$csc"
}

if ($Clean -and (Test-Path $bin)) {
    Remove-Item $bin -Recurse -Force
}
New-Item -ItemType Directory -Path $bin -Force | Out-Null

$engineSources = @(
    (Join-Path $src 'Ort\OrtSession.cs')
) + @(Get-ChildItem (Join-Path $src 'Ocr') -Filter *.cs | ForEach-Object { $_.FullName })

$toolSources = @(Get-ChildItem (Join-Path $src 'Tools') -Filter *.cs | ForEach-Object { $_.FullName })

$appSources = @(Get-ChildItem (Join-Path $src 'App') -Filter *.cs | ForEach-Object { $_.FullName })

$references = @(
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Net.Http.dll',
    '/r:System.Web.Extensions.dll',
    '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll',
    '/r:System.Management.dll',
    "/r:$vendor\Microsoft.ML.OnnxRuntime.dll",
    "/r:$vendor\System.Memory.dll",
    "/r:$vendor\System.Buffers.dll",
    "/r:$vendor\System.Runtime.CompilerServices.Unsafe.dll",
    "/r:$vendor\System.Numerics.Vectors.dll",
    "/r:$vendor\System.Threading.Tasks.Extensions.dll",
    "/r:$fw\netstandard.dll",
    "/r:$fw\System.Runtime.dll"
)

$common = @('/nologo', '/codepage:65001', '/langversion:5', '/platform:anycpu', '/unsafe+', '/optimize+')

function Build-Target {
    param(
        [string]$Name,
        [string]$TargetKind,
        [string[]]$Sources
    )
    $out = Join-Path $bin $Name
    $args = @("/target:$TargetKind", "/out:$out") + $common + $references + $Sources
    & $csc $args
    if ($LASTEXITCODE -ne 0) {
        throw "编译失败（$Name，csc 退出码 $LASTEXITCODE）"
    }
    $size = [Math]::Round((Get-Item $out).Length / 1KB, 1)
    Write-Host ("  -> {0}  ({1} KB)" -f $Name, $size)
}

Write-Host '编译 ocrtest.exe ...'
Build-Target -Name 'ocrtest.exe' -TargetKind 'exe' -Sources ($engineSources + $toolSources)

Write-Host '编译 ScreenSubtitlePaddle.exe ...'
Build-Target -Name 'ScreenSubtitlePaddle.exe' -TargetKind 'winexe' -Sources ($engineSources + $appSources)

Write-Host '复制运行时 ...'
Get-ChildItem $vendor -Filter *.dll | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $bin $_.Name) -Force
}
$config = Join-Path $vendor 'app.config'
if (Test-Path $config) {
    Copy-Item $config (Join-Path $bin 'ocrtest.exe.config') -Force
    Copy-Item $config (Join-Path $bin 'ScreenSubtitlePaddle.exe.config') -Force
}

if ($Dist) {
    $distRoot = Join-Path $root 'dist'
    $distDir = Join-Path $distRoot '屏幕字幕翻译'
    if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
    New-Item -ItemType Directory -Path $distDir -Force | Out-Null

    Copy-Item (Join-Path $bin 'ScreenSubtitlePaddle.exe') $distDir -Force
    Copy-Item (Join-Path $bin 'ScreenSubtitlePaddle.exe.config') $distDir -Force
    Get-ChildItem $vendor -Filter *.dll | ForEach-Object { Copy-Item $_.FullName $distDir -Force }
    $distModels = Join-Path $distDir 'models'
    New-Item -ItemType Directory -Path $distModels -Force | Out-Null
    Copy-Item (Join-Path $models 'det') $distModels -Recurse -Force
    Copy-Item (Join-Path $models 'rec') $distModels -Recurse -Force
    $readme = Join-Path $root '发布说明.txt'
    if (Test-Path $readme) {
        Copy-Item $readme (Join-Path $distDir '发布说明.txt') -Force
    }
    $total = (Get-ChildItem $distDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
    Write-Host ("打包完成: {0}  ({1:N1} MB)" -f $distDir, $total)
}

Write-Host '构建成功'

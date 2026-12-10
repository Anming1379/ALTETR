param(
    [string]$Version = "0.5.2",
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

Write-Host "== Astetrisk 打包 $Version =="

# 构建前先杀掉正在运行的实例，否则 exe 会被占用。
Get-Process -Name 'Astetrisk' -ErrorAction SilentlyContinue | Stop-Process -Force

function Publish-App {
    param([string]$Output, [bool]$SelfContained)

    if (Test-Path $Output) { Remove-Item $Output -Recurse -Force }

    $args = @(
        'publish', 'src/Astetrisk.App/Astetrisk.App.csproj',
        '-c', 'Release', '-r', 'win-x64',
        "--self-contained", $(if ($SelfContained) { 'true' } else { 'false' }),
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-o', $Output, '-v', 'q', '--nologo'
    )
    if ($SelfContained) { $args += '-p:EnableCompressionInSingleFile=true' }

    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "publish 失败：$Output" }
}

# ---------------------------------------------------------------- 安装包（框架依赖，体积小）

if (-not $SkipPublish) {
    Write-Host "-- dotnet publish (框架依赖单文件)"
    Publish-App -Output 'dist/publish' -SelfContained $false
}

$iscc = @(
    "D:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) { throw "找不到 ISCC.exe，请安装 Inno Setup 6" }

Write-Host "-- Inno Setup 编译（一键安装版）"
& $iscc "/DAppVersion=$Version" "installer\Astetrisk.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC 编译失败" }

# ---------------------------------------------------------------- 便携版（自包含，解压即用）

if (-not $SkipPublish) {
    Write-Host "-- dotnet publish (自包含单文件，用于便携版)"
    Publish-App -Output 'dist/publish-portable' -SelfContained $true
}

if (Test-Path 'dist/publish-portable') {
    # pdb 对用户没用，别塞进压缩包。
    Get-ChildItem 'dist/publish-portable/*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force

    # 有这个标记文件，程序就把存档写到自己的 data 目录，不碰 %LOCALAPPDATA%。
    Set-Content -Path 'dist/publish-portable/portable.flag' -Value '' -NoNewline -Encoding ASCII

    # 文件名保持纯 ASCII，压缩包里的中文文件名在部分解压工具下会乱码。
    $readme = @(
        'Astetrisk 便携版',
        '',
        '1. 整个文件夹可以随意移动、放进 U 盘，不需要安装。',
        '2. 自带 .NET 运行时，目标机器不需要另外装 .NET。',
        '3. 存档（设置 / 最好成绩）写在同目录的 data 文件夹里，',
        '   删掉 data 就等于恢复出厂设置。',
        '4. 双击 Astetrisk.exe 开始游戏。',
        '',
        '操作：A/D 移动  W 软降  S 硬降  Shift 暂存',
        '      ←/→/↑ 旋转  R 重开  长按 Esc 1 秒回菜单',
        '      Ctrl+Z / Ctrl+Y 撤销 / 重做（仅 Zen）'
    ) -join "`r`n"
    Set-Content -Path 'dist/publish-portable/README.txt' -Value $readme -Encoding UTF8
}

$portableDir = 'dist/publish-portable'
$zip = Join-Path $root "dist/Astetrisk-$Version-portable.zip"

if (Test-Path $portableDir) {
    if (Test-Path $zip) { Remove-Item $zip -Force }

    Write-Host "-- 压缩便携版"
    # 用 ZipFile 而不是 Compress-Archive：后者在 Windows PowerShell 5.1 下会把
    # 路径分隔符写成反斜杠，部分解压工具会当成一个怪文件名。
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        (Resolve-Path $portableDir).Path,
        $zip,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)
}

# ---------------------------------------------------------------- 汇总

function Report {
    param([string]$Path)
    if (-not (Test-Path $Path)) { throw "产物未生成：$Path" }
    $size = [math]::Round((Get-Item $Path).Length / 1MB, 2)
    Write-Host "  $Path ($size MB)"
}

Write-Host "完成:"
Report (Join-Path $root "dist/Astetrisk-$Version-setup.exe")
if (Test-Path $zip) { Report $zip }

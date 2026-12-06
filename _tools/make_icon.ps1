# 把一张方形 PNG 转成多尺寸 ICO。
#
# 用法：powershell -File _tools\make_icon.ps1 -Source "D:\path\icon.png" -Target "src\ALTETR.App\app.ico"
#
# 处理逻辑：
#   1. 把接近纯白的像素变透明（源图是深色圆角方块 + 白底，直接缩放会带一圈白边）
#   2. 裁掉四周的透明留白
#   3. 逐尺寸高质量缩放（16 / 24 / 32 / 48 / 64 / 128 / 256）
#   4. 按 ICO 规范写出（每帧用 PNG 压缩，Vista 以后都支持）

param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Target
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = @(16, 24, 32, 48, 64, 128, 256)

$original = [System.Drawing.Bitmap]::FromFile((Resolve-Path $Source).Path)

# —— 1. 白底透明化 ——
$width = $original.Width
$height = $original.Height
$masked = New-Object System.Drawing.Bitmap $width, $height, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

$minX = $width; $minY = $height; $maxX = -1; $maxY = -1

for ($y = 0; $y -lt $height; $y++) {
    for ($x = 0; $x -lt $width; $x++) {
        $c = $original.GetPixel($x, $y)

        # 白底按亮度换成透明度（源图可能没有 alpha 通道）；
        # 源图本身带透明度的（比如已经抠好的圆角图标）直接沿用。
        $lum = ($c.R + $c.G + $c.B) / 3
        if ($lum -ge 250) { $alpha = 0 }
        elseif ($lum -ge 232) { $alpha = [int](255 * (250 - $lum) / 18) }
        else { $alpha = 255 }

        if ($c.A -lt $alpha) { $alpha = $c.A }

        $masked.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($alpha, $c.R, $c.G, $c.B))

        if ($alpha -gt 8) {
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
}

if ($maxX -lt 0) { throw "源图看起来是全白的，没有可用的图形" }

# —— 2. 裁到实际内容的方形区域（保持正方形，避免变形） ——
$cropW = $maxX - $minX + 1
$cropH = $maxY - $minY + 1
$side = [Math]::Max($cropW, $cropH)
$cropX = $minX - [int](($side - $cropW) / 2)
$cropY = $minY - [int](($side - $cropH) / 2)

$cropX = [Math]::Max(0, $cropX)
$cropY = [Math]::Max(0, $cropY)
if ($cropX + $side -gt $width) { $side = $width - $cropX }
if ($cropY + $side -gt $height) { $side = $height - $cropY }

Write-Host "源图 $width x $height，内容 $cropW x $cropH，裁切 $side x $side @ ($cropX,$cropY)"

# —— 3. 逐尺寸缩放 ——
# 小尺寸用 BMP（未压缩 DIB）帧，大于 64 的用 PNG 帧：
# 资源管理器对 PNG 帧的支持在个别系统/图标缓存下不靠谱，BMP 是最稳的。
function New-IconDib([System.Drawing.Bitmap]$Bitmap) {
    $w = $Bitmap.Width
    $h = $Bitmap.Height

    $stream = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter $stream

    # BITMAPINFOHEADER，高度写成两倍（XOR + AND 掩码）
    $writer.Write([UInt32]40)
    $writer.Write([Int32]$w)
    $writer.Write([Int32]($h * 2))
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]0)
    $writer.Write([UInt32]($w * $h * 4))
    $writer.Write([Int32]0)
    $writer.Write([Int32]0)
    $writer.Write([UInt32]0)
    $writer.Write([UInt32]0)

    # XOR 位图：BGRA，自下而上
    for ($y = $h - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $w; $x++) {
            $c = $Bitmap.GetPixel($x, $y)
            $writer.Write([Byte]$c.B)
            $writer.Write([Byte]$c.G)
            $writer.Write([Byte]$c.R)
            $writer.Write([Byte]$c.A)
        }
    }

    # AND 掩码：1bpp，每行按 4 字节对齐，全 0（透明度由 alpha 通道负责）
    $maskRowBytes = [int]([Math]::Ceiling($w / 32.0) * 4)
    $empty = New-Object byte[] $maskRowBytes
    for ($y = 0; $y -lt $h; $y++) { $writer.Write($empty) }

    $writer.Flush()
    return , $stream.ToArray()
}

$frames = @()
foreach ($size in $sizes) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $graphics.Clear([System.Drawing.Color]::Transparent)

    $destination = New-Object System.Drawing.Rectangle 0, 0, $size, $size
    $sourceRect = New-Object System.Drawing.Rectangle $cropX, $cropY, $side, $side
    $graphics.DrawImage($masked, $destination, $sourceRect, [System.Drawing.GraphicsUnit]::Pixel)
    $graphics.Dispose()

    if ($size -le 64) {
        $bytes = New-IconDib $bitmap
    }
    else {
        $stream = New-Object System.IO.MemoryStream
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $stream.ToArray()
        $stream.Dispose()
    }

    $bitmap.Dispose()
    $frames += , @{ Size = $size; Bytes = $bytes }
}

# —— 4. 写 ICO ——
$output = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $output

$writer.Write([UInt16]0)                 # 保留
$writer.Write([UInt16]1)                 # 类型：图标
$writer.Write([UInt16]$frames.Count)     # 帧数

$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $value = if ($frame.Size -ge 256) { 0 } else { $frame.Size }
    $writer.Write([Byte]$value)          # 宽
    $writer.Write([Byte]$value)          # 高
    $writer.Write([Byte]0)               # 调色板数
    $writer.Write([Byte]0)               # 保留
    $writer.Write([UInt16]1)             # 色彩平面
    $writer.Write([UInt16]32)            # 位深
    $writer.Write([UInt32]$frame.Bytes.Length)
    $writer.Write([UInt32]$offset)
    $offset += $frame.Bytes.Length
}

foreach ($frame in $frames) { $writer.Write($frame.Bytes) }

$writer.Flush()
[System.IO.File]::WriteAllBytes((Join-Path (Get-Location) $Target), $output.ToArray())
$output.Dispose()
$masked.Dispose()
$original.Dispose()

Write-Host "已写出 $Target（$($frames.Count) 帧：$($sizes -join ' / '))"

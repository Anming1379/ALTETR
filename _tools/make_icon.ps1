# 把一张方形 PNG 转成多尺寸 ICO。
#
# 用法：powershell -File _tools\make_icon.ps1 -Source "D:\path\icon.png" -Target "src\Astetrisk.App\app.ico"
#      可选 -Mark A / T / Art，决定小尺寸（<= 64）用哪种简化图形，默认 A。
#
# 关于小尺寸：
#   原图是 "Astetrisk" 六个字母，缩到 32px 时每个字母只有约 3.5px 高，单次大倍率缩放会糊成一团。
#   默认 -Mark Art：所有尺寸都用原图，靠"分步降采样 + 锐化"尽量保住笔画。
#   -Mark A / T：给 16~64 换成简化标记（首字母 A 的矢量笔画 / T 方块），128 / 256 仍用原图。

# 处理逻辑：
#   1. 把接近纯白的像素变透明（源图是深色圆角方块 + 白底，直接缩放会带一圈白边）
#   2. 裁掉四周的透明留白
#   3. 128 / 256：高质量等比缩放原图
#      16~64    ：按目标尺寸重新绘制圆角底板 + 简化标记（矢量，边缘干净不糊）
#   4. 按 ICO 规范写出：<= 64 用 BMP(DIB) 帧，> 64 用 PNG 帧
#      （资源管理器对 PNG 帧的支持在个别系统/图标缓存下不靠谱，DIB 最稳）

param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Target,
    [ValidateSet('Art', 'A', 'T')][string]$Mark = 'Art'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Downscale-Bitmap([System.Drawing.Bitmap]$Bitmap, [int]$Target) {
    # 一次 1080 -> 32 的大倍率双三次会把细笔画糊平；按一半一半地缩，笔画保留得更好
    $current = $Bitmap
    $w = $current.Width
    while ($w / 2 -ge $Target) {
        $next = [int][Math]::Floor($w / 2)
        $step = New-Object System.Drawing.Bitmap $next, $next, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($step)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.DrawImage($current, (New-Object System.Drawing.Rectangle 0, 0, $next, $next))
        $g.Dispose()
        if ($current -ne $Bitmap) { $current.Dispose() }
        $current = $step
        $w = $next
    }
    return $current
}

function Sharpening-Bitmap([System.Drawing.Bitmap]$Bitmap, [double]$Amount) {
    # unsharp mask：out = src + Amount * (src - blur3x3)
    $w = $Bitmap.Width
    $h = $Bitmap.Height
    $src = New-Object 'System.Drawing.Color[,]' $w, $h
    for ($y = 0; $y -lt $h; $y++) { for ($x = 0; $x -lt $w; $x++) { $src[$x, $y] = $Bitmap.GetPixel($x, $y) } }

    $out = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            $c = $src[$x, $y]
            if ($c.A -eq 0) { continue }

            $sumR = 0; $sumG = 0; $sumB = 0; $n = 0
            for ($dy = -1; $dy -le 1; $dy++) {
                for ($dx = -1; $dx -le 1; $dx++) {
                    $nx = $x + $dx; $ny = $y + $dy
                    if ($nx -lt 0 -or $ny -lt 0 -or $nx -ge $w -or $ny -ge $h) { continue }
                    $p = $src[$nx, $ny]
                    # 透明像素按底板色参与平均，避免边缘出现黑边
                    $a = $p.A / 255.0
                    $sumR += $p.R * $a + 17 * (1 - $a)
                    $sumG += $p.G * $a + 17 * (1 - $a)
                    $sumB += $p.B * $a + 27 * (1 - $a)
                    $n++
                }
            }
            $blurR = $sumR / $n; $blurG = $sumG / $n; $blurB = $sumB / $n
            $r = [Math]::Min(255, [Math]::Max(0, [int]($c.R + $Amount * ($c.R - $blurR))))
            $g2 = [Math]::Min(255, [Math]::Max(0, [int]($c.G + $Amount * ($c.G - $blurG))))
            $b = [Math]::Min(255, [Math]::Max(0, [int]($c.B + $Amount * ($c.B - $blurB))))
            $out.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($c.A, $r, $g2, $b))
        }
    }
    return $out
}
#

$sizes = @(16, 24, 32, 48, 64, 128, 256)

# 取自源图：底板 #11111B、文字 #CCD5F2、细边 #2E3141
$colorBase = [System.Drawing.ColorTranslator]::FromHtml('#11111B')
$colorMark = [System.Drawing.ColorTranslator]::FromHtml('#CCD5F2')
$colorRim = [System.Drawing.ColorTranslator]::FromHtml('#2E3141')
$colorPiece = [System.Drawing.ColorTranslator]::FromHtml('#94E2D5')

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

# —— 3a. 小尺寸：重新绘制简化标记 ——
function New-RoundedPath([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-MarkFrame([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    if ($Mark -ne 'Art') {
        # 底板：圆角半径按 14% 走，和源图一致；18px 以下舍到 2px 免得糊
        $radius = [Math]::Max(2.0, $size * 0.14)
        $path = New-RoundedPath 0.5 0.5 ($size - 1) ($size - 1) $radius
        $brush = New-Object System.Drawing.SolidBrush $colorBase
        $g.FillPath($brush, $path)
        $brush.Dispose()

        # 细边：只在 >= 32 画，16/24 加了反而是噪点
        if ($size -ge 32) {
            $rim = New-Object System.Drawing.Pen $colorRim, 1
            $rim.Alignment = [System.Drawing.Drawing2D.PenAlignment]::Inset
            $g.DrawPath($rim, $path)
            $rim.Dispose()
        }
        $path.Dispose()
    }

    if ($Mark -eq 'A') {
        # 单字母 A：三条笔画直接用矢量画，任意尺寸都不会糊成一团
        $color = $colorMark
        $stroke = $size * 0.155
        $pen = New-Object System.Drawing.Pen $color, $stroke
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Flat
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Flat
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Miter
        # 两条斜边一次画成折线，顶点才会有干净的尖角（分开画会留一个平顶小缺口）
        $peak = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF ($size * 0.148), ($size * 0.855)),
            (New-Object System.Drawing.PointF ($size * 0.5), ($size * 0.165)),
            (New-Object System.Drawing.PointF ($size * 0.852), ($size * 0.855))
        )
        $g.DrawLines($pen, $peak)
        $pen.Dispose()

        $bar = New-Object System.Drawing.Pen $color, ($size * 0.135)
        $bar.StartCap = [System.Drawing.Drawing2D.LineCap]::Flat
        $bar.EndCap = [System.Drawing.Drawing2D.LineCap]::Flat
        $g.DrawLine($bar, $size * 0.295, $size * 0.655, $size * 0.705, $size * 0.655)
        $bar.Dispose()
    }
    elseif ($Mark -eq 'T') {
        # T 方块：主题色实心 4 格，16px 下也能一眼看出来
        $unit = $size * 0.185
        $x0 = ($size - $unit * 3) / 2
        $y0 = ($size - $unit * 2) / 2
        $brush = New-Object System.Drawing.SolidBrush $colorPiece
        $g.FillRectangle($brush, $x0, $y0, $unit * 3, $unit)
        $g.FillRectangle($brush, $x0 + $unit, $y0 + $unit, $unit, $unit)
        $brush.Dispose()
    }

    $g.Dispose()
    return $bitmap
}

# —— 3b. 逐尺寸出帧 ——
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
    if ($size -le 64 -and $Mark -ne 'Art') {
        $bitmap = New-MarkFrame $size
    }
    else {
        # 裁出方形原图，再分步缩到目标尺寸
        $square = New-Object System.Drawing.Bitmap $side, $side, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $sg = [System.Drawing.Graphics]::FromImage($square)
        $sg.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $sg.DrawImage($masked, (New-Object System.Drawing.Rectangle 0, 0, $side, $side),
            (New-Object System.Drawing.Rectangle $cropX, $cropY, $side, $side), [System.Drawing.GraphicsUnit]::Pixel)
        $sg.Dispose()

        $stepped = Downscale-Bitmap $square $size
        $bitmap = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.DrawImage($stepped, (New-Object System.Drawing.Rectangle 0, 0, $size, $size))
        $graphics.Dispose()

        if ($stepped -ne $square) { $stepped.Dispose() }
        $square.Dispose()

        # 小尺寸锐化一点，让字母笔画不至于糊成灰条
        if ($size -le 48) {
            # 越小越要狠一点，否则六个字母糊成一条灰
            $amount = if ($size -le 32) { 1.35 } else { 0.85 }
            $sharp = Sharpening-Bitmap $bitmap $amount
            $bitmap.Dispose()
            $bitmap = $sharp
        }
    }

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

Write-Host "已写出 $Target（$($frames.Count) 帧：$($sizes -join ' / ')，小尺寸标记 = $Mark）"

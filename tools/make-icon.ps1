<#
.SYNOPSIS
  Draws Binder's app icon and writes src/Binder/Assets/Binder.ico (16-256 px) and docs/images/icon.png + src/Binder/Assets/Binder.png (512 px).

.DESCRIPTION
  Every size is drawn as vectors in a 1024-unit design space, so small sizes stay crisp instead of being
  shrunk from a large bitmap; the finest details (ring highlights) are left out below 32 px.
  Variants:
    rings  - a white folder held by three binder rings, on a magenta-to-violet tile (default)
    dark   - the original dark tile with a magenta folder, refined, plus silver rings
    spine  - a magenta binder seen from the front: darker spine, three rings
  -Preview writes a side-by-side sheet of all variants instead of the icon files.

.EXAMPLE
  .\tools\make-icon.ps1                 # rings
  .\tools\make-icon.ps1 -Variant dark
  .\tools\make-icon.ps1 -Preview out.png
#>
param(
    [ValidateSet('rings', 'dark', 'spine')] [string]$Variant = 'rings',
    [string]$Preview
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function C([string]$hex, [int]$alpha = 255) {
    $v = [Convert]::ToInt32($hex.TrimStart('#'), 16)
    return [System.Drawing.Color]::FromArgb($alpha, ($v -shr 16) -band 255, ($v -shr 8) -band 255, $v -band 255)
}

function Fill-Gradient($g, $path, [string]$from, [string]$to, [float]$angle, [int]$a1 = 255, [int]$a2 = 255) {
    $b = $path.GetBounds()
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($b, (C $from $a1), (C $to $a2), $angle)
    $g.FillPath($brush, $path)
    $brush.Dispose()
}

# A folder: back panel with a tab, and a front panel. Coordinates in design units.
function Get-Folder([float]$x, [float]$y, [float]$w, [float]$h) {
    $tabW = $w * 0.38; $tabH = $h * 0.14; $r = $w * 0.06
    $back = New-Object System.Drawing.Drawing2D.GraphicsPath
    $back.AddPath((New-RoundRect $x $y $tabW ($tabH * 2) $r), $false)
    $back.AddPath((New-RoundRect $x ($y + $tabH) $w ($h - $tabH) $r), $false)
    $front = New-RoundRect $x ($y + $tabH * 1.9) $w ($h - $tabH * 1.9) $r
    return @{ Back = $back; Front = $front; FrontTop = $y + $tabH * 1.9 }
}

# A binder ring: an arch over the folder's top edge. Drawn before the front panel, which hides its lower
# half, so it reads as a ring going into the folder; Draw-Hole then punches where it enters.
function Draw-Ring($g, [float]$cx, [float]$edge, [float]$size, [string]$metal, [string]$shade, [bool]$detail) {
    $w = $size * 0.62; $h = $size * 1.1
    $top = $edge - $h * 0.58
    $loop = New-RoundRect ($cx - $w / 2) $top $w $h ($w / 2)
    $pen = New-Object System.Drawing.Pen((C $shade), ($size * 0.19))
    $g.DrawPath($pen, $loop)
    $pen.Color = (C $metal); $pen.Width = $size * 0.12
    $g.DrawPath($pen, $loop)
    if ($detail) {
        $hi = New-Object System.Drawing.Pen((C 'FFFFFF' 170), ($size * 0.04))
        $hi.StartCap = 'Round'; $hi.EndCap = 'Round'
        $g.DrawArc($hi, ($cx - $w / 2 + $size * 0.03), ($top + $size * 0.03), ($w - $size * 0.06), ($w - $size * 0.06), 205, 95)
        $hi.Dispose()
    }
    $pen.Dispose(); $loop.Dispose()
}

function Draw-Hole($g, [float]$cx, [float]$edge, [float]$size, [string]$color) {
    $w = $size * 0.62; $d = $size * 0.2
    foreach ($x in ($cx - $w / 2), ($cx + $w / 2)) {
        $g.FillEllipse((New-Object System.Drawing.SolidBrush((C $color 200))), ($x - $d / 2), ($edge + $size * 0.08), $d, $d)
    }
}

function Draw-Icon($g, [float]$px, [string]$variant) {
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.CompositingQuality = 'HighQuality'
    $s = $px / 1024
    $g.ScaleTransform($s, $s)
    $detail = $px -ge 32
    # Tile: Windows 11 style rounded square with a little margin so it sits well beside other icons.
    $m = if ($px -le 24) { 24 } else { 56 }
    $tile = New-RoundRect $m $m (1024 - 2 * $m) (1024 - 2 * $m) 210

    switch ($variant) {
        'rings' {
            Fill-Gradient $g $tile 'E0479A' '6B33D9' 60
            # faint top sheen
            if ($detail) {
                $sheen = New-RoundRect $m $m (1024 - 2 * $m) 360 210
                Fill-Gradient $g $sheen 'FFFFFF' 'FFFFFF' 90 30 0
                $sheen.Dispose()
            }
            $f = Get-Folder 222 280 580 500
            if ($detail) {
                $shadow = New-RoundRect 230 ($f.FrontTop + 36) 580 ((780 - $f.FrontTop) - 6) 36
                $g.FillPath((New-Object System.Drawing.SolidBrush((C '2A0A3A' 80))), $shadow)
                $shadow.Dispose()
            }
            $g.FillPath((New-Object System.Drawing.SolidBrush((C 'F6EEFF' 150))), $f.Back)
            $ring = if ($detail) { 140 } else { 180 }
            $rings = if ($detail) { 352, 512, 672 } else { 392, 632 }
            foreach ($cx in $rings) { Draw-Ring $g $cx $f.FrontTop $ring 'D4D4DC' '3A2357' $detail }
            Fill-Gradient $g $f.Front 'FFFFFF' 'EFE7FA' 90
            if ($detail) { foreach ($cx in $rings) { Draw-Hole $g $cx $f.FrontTop $ring '5A3C7A' } }
        }
        'dark' {
            Fill-Gradient $g $tile '2E2E33' '161619' 90
            if ($detail) { $g.DrawPath((New-Object System.Drawing.Pen((C 'FFFFFF' 28), 6)), $tile) }
            $f = Get-Folder 212 280 600 500
            Fill-Gradient $g $f.Back '9C2A68' '7A1E52' 90
            $ring = if ($detail) { 140 } else { 180 }
            $rings = if ($detail) { 352, 512, 672 } else { 392, 632 }
            foreach ($cx in $rings) { Draw-Ring $g $cx $f.FrontTop $ring 'DADAE2' '0E0E10' $detail }
            Fill-Gradient $g $f.Front 'E2559F' 'B8327A' 90
            if ($detail) {
                $lip = New-RoundRect 212 $f.FrontTop 600 20 10
                $g.FillPath((New-Object System.Drawing.SolidBrush((C 'FFFFFF' 55))), $lip)
                $lip.Dispose()
                foreach ($cx in $rings) { Draw-Hole $g $cx $f.FrontTop $ring '5A1238' }
            }
        }
        'spine' {
            Fill-Gradient $g $tile 'F4F4F7' 'D9D9E0' 90
            $cover = New-RoundRect 250 200 560 640 48
            Fill-Gradient $g $cover 'E2559F' 'A82A6E' 70
            $spine = New-RoundRect 250 200 130 640 48
            Fill-Gradient $g $spine '8E215C' '6E1747' 90
            if ($detail) {
                $label = New-RoundRect 470 320 250 120 22
                $g.FillPath((New-Object System.Drawing.SolidBrush((C 'FFFFFF' 225))), $label)
                $label.Dispose()
            }
            $ring = if ($detail) { 120 } else { 160 }
            foreach ($cy in 300, 460, 620) {
                $pen = New-Object System.Drawing.Pen((C 'DADAE2'), ($ring * 0.16))
                $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
                $g.DrawLine($pen, 300, ($cy + $ring / 2), 430, ($cy + $ring / 2))
                $pen.Dispose()
            }
        }
    }
    $tile.Dispose()
    $g.ResetTransform()
}

function New-IconBitmap([int]$px, [string]$variant) {
    $bmp = New-Object System.Drawing.Bitmap($px, $px, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    Draw-Icon $g $px $variant
    $g.Dispose()
    return $bmp
}

function Get-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()  # the comma stops PowerShell unrolling the byte[] into single bytes
}

if ($Preview) {
    $names = 'rings', 'dark', 'spine'
    $sheet = New-Object System.Drawing.Bitmap((3 * 300 + 40), 420)
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear((C '808086'))
    $font = New-Object System.Drawing.Font('Segoe UI', 14)
    for ($i = 0; $i -lt 3; $i++) {
        $big = New-IconBitmap 256 $names[$i]
        $g.DrawImage($big, (20 + $i * 300), 20)
        $x = 20 + $i * 300
        foreach ($size in 48, 32, 24, 16) {
            $small = New-IconBitmap $size $names[$i]
            $g.DrawImage($small, $x, 300)
            $x += $size + 14
            $small.Dispose()
        }
        $g.DrawString($names[$i], $font, [System.Drawing.Brushes]::White, (20 + $i * 300), 370)
        $big.Dispose()
    }
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $sheet.Dispose()
    "Preview: $Preview"
    return
}

# Classic 32-bit DIB entry (BITMAPINFOHEADER + bottom-up BGRA + an empty AND mask): every icon API reads it.
function Get-DibBytes($bmp) {
    $n = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($ms)
    $w.Write([uint32]40); $w.Write([int32]$n); $w.Write([int32]($n * 2)); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]0); $w.Write([uint32]0); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
    for ($y = $n - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $n; $x++) {
            $p = $bmp.GetPixel($x, $y)
            $w.Write([byte]$p.B); $w.Write([byte]$p.G); $w.Write([byte]$p.R); $w.Write([byte]$p.A)
        }
    }
    $maskRow = [int]([Math]::Ceiling($n / 32.0) * 4)
    $w.Write((New-Object byte[] ($maskRow * $n)))
    return , $ms.ToArray()
}

# PNG for 256 px (keeps the file small); classic DIBs below, which LoadImage (the tray icon) reads everywhere.
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($size in $sizes) {
    $b = New-IconBitmap $size $Variant
    $images.Add($(if ($size -ge 256) { Get-PngBytes $b } else { Get-DibBytes $b }))
    $b.Dispose()
}
$ico = Join-Path $root 'src\Binder\Assets\Binder.ico'
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
[System.IO.File]::WriteAllBytes($ico, $out.ToArray())

$png = New-IconBitmap 512 $Variant
$png.Save((Join-Path $root 'docs\images\icon.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$png.Save((Join-Path $root 'src\Binder\Assets\Binder.png'), [System.Drawing.Imaging.ImageFormat]::Png) # Settings and About show it
$png.Dispose()
"Wrote $ico ($($sizes -join ', ') px) and docs\images\icon.png ($Variant)"

Add-Type -AssemblyName System.Drawing

$ErrorActionPreference = 'Stop'
$outDir = Join-Path $PSScriptRoot '..\src\AstraTweak\Assets'
$logoPath = Join-Path $PSScriptRoot '..\assets\logo.png'
if (-not (Test-Path $logoPath)) { throw "logo not found: $logoPath" }
$icoPath = Join-Path $outDir 'astra.ico'
$source = [System.Drawing.Bitmap]::FromFile((Resolve-Path $logoPath))

# tight bounds of the opaque mark in the supplied logo
$minX = $source.Width; $minY = $source.Height; $maxX = -1; $maxY = -1
for ($y = 0; $y -lt $source.Height; $y++) {
    for ($x = 0; $x -lt $source.Width; $x++) {
        if ($source.GetPixel($x, $y).A -gt 12) {
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
}
$srcRect = New-Object System.Drawing.Rectangle $minX, $minY, ($maxX - $minX + 1), ($maxY - $minY + 1)

function New-MarkBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [double]$size
    $pad = $s * 0.03
    $r = $s * 0.23
    $rect = New-Object System.Drawing.RectangleF $pad, $pad, ($s - 2 * $pad), ($s - 2 * $pad)
    $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $gp.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $gp.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $gp.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $gp.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $gp.CloseFigure()

    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 26, 26, 33)), ([System.Drawing.Color]::FromArgb(255, 8, 8, 11)), 90
    $g.FillPath($bg, $gp)
    $gp.Dispose()

    # warm accent glow in the lower-right corner, clipped to the tile
    $clip = New-Object System.Drawing.Drawing2D.GraphicsPath
    $clip.AddEllipse($rect.X + $rect.Width * 0.35, $rect.Y + $rect.Height * 0.40, $rect.Width * 0.85, $rect.Height * 0.85)
    $oldClip = $g.Clip
    $g.SetClip($clip, [System.Drawing.Drawing2D.CombineMode]::Intersect)
    $glow = New-Object System.Drawing.Drawing2D.PathGradientBrush $clip
    $glow.CenterColor = [System.Drawing.Color]::FromArgb(120, 255, 82, 48)
    $glow.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 255, 82, 48))
    $g.FillRectangle($glow, $rect)
    $glow.Dispose(); $clip.Dispose(); $g.Clip = $oldClip

    # actual logo mark, tinted pure white for crisp small sizes
    $box = $s * 0.70
    $scale = [Math]::Min($box / $srcRect.Width, $box / $srcRect.Height)
    $dw = $srcRect.Width * $scale
    $dh = $srcRect.Height * $scale
    $dx = ($s - $dw) / 2
    $dy = ($s - $dh) / 2

    # crop the transparent margin away before scaling so the mark stays optically centred
    $crop = $source.Clone($srcRect, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g.DrawImage($crop, [single]$dx, [single]$dy, [single]$dw, [single]$dh)
    $crop.Dispose()

    $g.Dispose()
    $bg.Dispose()
    return $bmp
}

$sizes = @(256, 64, 48, 32, 16)
$pngs = @()
foreach ($sz in $sizes) {
    $bmp = New-MarkBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $bw.Write([byte]$(if ($sz -eq 256) { 0 } else { $sz }))
    $bw.Write([byte]$(if ($sz -eq 256) { 0 } else { $sz }))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $bw.Write($png) }
$bw.Dispose()
$fs.Dispose()

$preview = New-MarkBitmap 256
$preview.Save((Join-Path $outDir 'astra-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$preview.Dispose()
$source.Dispose()
Write-Output "icon written: $icoPath"
